#!/usr/bin/env python3
"""C4J-D7C-2B-2D private experiment wrapper and independent result audit."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import zipfile


# Reject a false condition with ValueError(message).
def require(condition, message):
    if not condition:
        raise ValueError(message)


# Read a path containing JSON Lines and return decoded records, ignoring blank lines.
def jsonl(path):
    return [json.loads(line) for line in path.read_text().splitlines() if line.strip()]


# Return the lowercase SHA-256 digest of the file at path.
def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


# Validate completed evidence in folder, reconcile profile/plain outcomes and counters, and
# return summary data; reject partial or discrepant results.
def audit(folder):
    """Audit completed runner output; never treat partial data as a result."""
    manifest = json.loads((folder / "manifest.json").read_text())
    status = json.loads((folder / "status.json").read_text())
    require(status["state"] == "complete", "runner did not complete")
    profiles = jsonl(folder / "profiles.jsonl")
    pairs = jsonl(folder / "pairs.jsonl")
    timing = jsonl(folder / "timing.jsonl")
    matrix = {(w, p, n, g) for n in manifest["sizes"] for w in manifest["workloads"]
              for p in manifest["patterns"] for g in manifest["policies"]}
    require(len(matrix) == len(pairs) == manifest["pairs"] == status["pairs"], "pair count")
    require(len(profiles) == manifest["profiles"] == status["profiles"] == 2 * len(matrix), "profile count")
    by_key = {}
    for r in profiles:
        key = (r["Workload"], r["Pattern"], r["Size"], r["Policy"])
        bulk = r["Bulk"]
        require(key in matrix and type(bulk) is bool and (key, bulk) not in by_key, "profile key")
        by_key[key, bulk] = r
        workload, pattern, size, policy = key
        require(r["Expected"] == (size if workload == "self-cycle" else 0), "expected length")
        require(r["Actual"] == r["UnprofiledActual"] == r["Expected"], "actual length/result")
        require(r["UnprofiledSteps"] == r["MachineSteps"], "profile/unprofiled steps")
        require(all(r[k] == 0 for k in ("FinalLiveCount", "FinalLiveWords", "FinalHeapPages", "FinalHeapFrames")),
                "heap teardown")
        require(r["Parents"] == r["ParentReleases"] > 0, "parent reconciliation")
        require(r["InitialParentWords"] >= 4 * r["Parents"], "initial extent words")
        require(r["GrossParentWords"] == r["InitialParentWords"] + r["BulkReplacementWords"], "gross words")
        rounds = manifest["rounds"]
        require(r["BulkPushes"] == (rounds if bulk else 0), "push successes")
        require(r["BulkPops"] == ((rounds if workload == "self-cycle" else 1) if bulk else 0), "pop successes")
        if bulk:
            require(1 <= r["BulkRelocations"] <= rounds and r["BulkReplacementWords"] > 0, "relocation")
            if workload == "self-cycle":
                require(r["BulkRelocations"] == 1, "self-cycle should grow once")
        else:
            require(r["BulkRelocations"] == r["BulkReplacementWords"] == 0, "control relocation")
        require(all(r[k] > 0 for k in ("MachineSteps", "PeakLogicalHeapWords", "PeakAllocatedFrames", "ImageWords")),
                "positive profiled counters")
        group = folder / f"{workload}-{pattern}-{size}"
        case = group / policy / ("atomic" if bulk else "copy")
        require(sha(group / "source.triad") == r["SourceHash"], "source hash")
        require(sha(case / "source.tir") == r["TirHash"], "TIR hash")
        require(sha(case / "program.tvm") == r["ImageHash"], "image hash")
    seen = set()
    metrics = {
        "parentAllocationsSaved": "Parents",
        "machineStepsSaved": "MachineSteps",
        "grossParentWordsSaved": "GrossParentWords",
        "peakLogicalWordsSaved": "PeakLogicalHeapWords",
        "peakAllocatedFramesSaved": "PeakAllocatedFrames",
    }
    for pair in pairs:
        key = (pair["workload"], pair["pattern"], pair["n"], pair["policy"])
        require(key in matrix and key not in seen, "pair key")
        seen.add(key)
        control, atomic = by_key[key, False], by_key[key, True]
        require(control["Expected"] == atomic["Expected"] == pair["expected"], "paired length")
        require(control["SourceHash"] == atomic["SourceHash"] == pair["sourceSha256"], "paired source")
        for saved, metric in metrics.items():
            require(pair[saved] == control[metric] - atomic[metric], f"delta: {saved}")
        predicted = 2 * manifest["rounds"] if key[0] == "self-cycle" else manifest["rounds"] + 1
        require(pair["parentAllocationsSaved"] == predicted, "parent savings prediction")
    require(seen == matrix, "missing pair")
    seen_samples = set()
    for sample in timing:
        key = (sample["workload"], sample["pattern"], sample["n"], sample["policy"])
        bulk = sample["Bulk"]
        sample_key = (key, bulk, sample["trial"])
        require((key, bulk) in by_key and sample_key not in seen_samples, "timing key")
        require(0 <= sample["trial"] < manifest["trials"] and sample["order"] in (0, 1), "timing trial")
        require(sample["steps"] == by_key[key, bulk]["MachineSteps"] and sample["ms"] > 0
                and sample["currentThreadManagedBytes"] >= 0, "timing value")
        seen_samples.add(sample_key)
    require(len(seen_samples) == len(timing) == status["samples"] == len(matrix) * 2 * manifest["trials"],
            "timing count")
    with (folder / "pairs.csv").open("x", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(pairs[0]))
        writer.writeheader()
        writer.writerows(pairs)
    summary = {"verifiedPairs": len(pairs), "verifiedProfiles": len(profiles), "timingSamples": len(timing)}
    for metric in metrics:
        vals = [row[metric] for row in pairs]
        summary[metric] = {"improved": sum(v > 0 for v in vals), "ties": sum(v == 0 for v in vals),
                           "regressed": sum(v < 0 for v in vals), "min": min(vals), "max": max(vals)}
    return summary


# Run cmd in root, combining subprocess output into a newly created log at path and raising on
# failure.
def run_logged(cmd, root, path):
    with path.open("x") as log:
        log.write(json.dumps([str(s) for s in cmd]) + "\n")
        log.flush()
        with subprocess.Popen(cmd, cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              text=True, errors="replace") as p:
            for line in p.stdout:
                print(line, end="", flush=True)
                log.write(line)
                log.flush()
            if p.wait():
                raise subprocess.CalledProcessError(p.returncode, cmd)


# Parse mode, fresh output and optional archive inputs; build and run the research tool, audit
# evidence, record completion/failure and return an exit status.
def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=["pilot", "standard", "timing", "pressure-pilot", "pressure-standard", "pressure-h1"], default="pilot")
    parser.add_argument("--out", type=Path, required=True, help="fresh directory, preferably outside repository")
    parser.add_argument("--pressure-baseline", type=Path, help="original D2E pressure-standard ZIP")
    parser.add_argument("--attribution-baseline", type=Path, help="original D2G attribution ZIP for H1")
    args = parser.parse_args()
    if (args.mode == "pressure-h1") != (args.attribution_baseline is not None):
        parser.error("pressure-h1 requires --attribution-baseline and vice versa")
    if args.pressure_baseline is not None and args.mode != "pressure-standard":
        parser.error("--pressure-baseline requires --mode pressure-standard")
    root = Path(__file__).resolve().parent.parent
    out = args.out.resolve()
    archive = Path(str(out) + ".zip")
    require(not out.exists() and not archive.exists(), "output directory or archive already exists")
    out.mkdir(parents=True)
    state = {"state": "running"}
    try:
        revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip()
        (out / "source.diff").write_bytes(subprocess.check_output(["git", "diff", "--binary", "HEAD"], cwd=root))
        (out / "git-status.txt").write_bytes(subprocess.check_output(["git", "status", "--porcelain=v1"], cwd=root))
        (out / "revision.txt").write_text(revision + "\n")
        run_logged(["dotnet", "--info"], root, out / "dotnet-info.log")
        run_logged(["dotnet", "build", "tools/ArrayGrowthResearch", "-c", "Release"], root, out / "build.log")
        tool = root / "tools/ArrayGrowthResearch/bin/Release/net10.0/ArrayGrowthResearch.dll"
        run_logged(["dotnet", str(tool), "string-bulk-" + args.mode, str(out / "experiment"), revision],
                   root, out / "run.log")
        if args.mode.startswith("pressure-"):
            from audit_string_bulk_pressure import audit_pressure
            summary = audit_pressure(out / "experiment")
            if args.mode == "pressure-h1":
                from audit_bulk_h1 import audit_h1
                summary["h1"] = audit_h1(out / "experiment", args.attribution_baseline)
            if args.pressure_baseline is not None:
                from audit_bulk_failures import compare
                summary["attribution"] = compare(out / "experiment", args.pressure_baseline)
        else:
            summary = audit(out / "experiment")
        (out / "summary.json").write_text(json.dumps(summary, indent=2) + "\n")
        state = {"state": "complete", **summary}
        print(json.dumps(summary, indent=2))
    except Exception as exc:
        state = {"state": "failed", "error": repr(exc)}
        print(f"Experiment failed: {exc}", file=sys.stderr)
    finally:
        (out / "wrapper-status.json").write_text(json.dumps(state, indent=2) + "\n")
        with zipfile.ZipFile(archive, "x", zipfile.ZIP_DEFLATED) as z:
            for path in sorted(out.rglob("*")):
                if path.is_file():
                    z.write(path, path.relative_to(out))
        print(f"Private evidence archive: {archive}")
    return 0 if state["state"] == "complete" else 1


if __name__ == "__main__":
    raise SystemExit(main())
