#!/usr/bin/env python3
"""Independent audit of C4H-D float pilot/timing artifacts, not VM execution."""
import argparse
from collections import Counter
import itertools
import json
import math
from pathlib import Path
import statistics
import zipfile

FORMATS = ("float", "floatp")
WORKLOADS = ("dense", "mixed", "zero", "sparse")
POLICIES = ("adaptive", "triple", "double", "three-halves", "direct",
            "legacy-triple", "legacy-double", "legacy-three-halves")
BUDGETS = ((2, 3), (3, 4), (4, 5), (16, 16))
FACTORS = ("triple", "double", "three-halves")
N = 726
STRIDE = 243
FIELDS = ("format", "workload", "n", "reclaim", "pages", "budget", "policy")


def require(ok, detail):
    if not ok:
        raise ValueError(detail)


def key(row):
    return tuple(row[f] for f in FIELDS)


def matrix():
    for fmt, workload, reclaim, (pages, budget), policy in itertools.product(
            FORMATS, WORKLOADS, (False, True), BUDGETS, POLICIES):
        yield fmt, workload, N, reclaim, pages, budget, policy


def checksum(workload):
    a = N * (N + 1) // 2
    return {
        "dense": -a,
        "mixed": a,
        "zero": 0,
        "sparse": sum(i + 1 for i in range(0, N, STRIDE)) -
                  2 * sum(i + 1 for i in range(121, N, STRIDE)),
    }[workload]


def index(rows):
    result = {}
    for row in rows:
        k = key(row)
        require(k not in result, f"duplicate key {k}")
        result[k] = row
    return result


def audit_row(row):
    k = key(row)
    require(row["expected"] == checksum(row["workload"]), f"checksum: {k}")
    require(type(row["success"]) is bool, f"success flag: {k}")
    if row["success"]:
        require(row["stop"] == "Halted" and row["trap"] is None and
                row["value"] == row["expected"], f"incorrect halt: {k}")
    else:
        require(row["stop"] == "Trapped" and row["trap"] == "MemoryLimitExceeded" and
                row["value"] is None and row["budget"] != 16, f"unexpected trap: {k}")
    require(row["ImageFrames"] == 729 - row["budget"] and
            sum(row[f] for f in ("ImageFrames", "StackFrames", "HeapFrames", "FreeFrames")) == 729 and
            all(row[f] >= 0 for f in ("StackFrames", "HeapFrames", "FreeFrames")),
            f"frame accounting: {k}")
    require(0 <= row["LiveWords"] <= row["pages"] * 729 and
            0 < row["MachineSteps"] <= 100_000_000 and row["codeWords"] > 0,
            f"logical/step accounting: {k}")
    if row["policy"].startswith("legacy-"):
        m = row["legacyMetrics"]
        require(row["metrics"] is None and m["Requests"] ==
                m["Relocations"] + m["NoOps"] + m["Failures"], f"legacy accounting: {k}")
        if row["success"]:
            require(m["Failures"] == m["NoOps"] == 0, f"legacy success counters: {k}")
    else:
        m = row["metrics"]
        require(row["legacyMetrics"] is None and
                m["Attempts"] == m["SpareSuccesses"] + m["GrowthSuccesses"] + m["Failures"] and
                m["Candidates"] == m["LogicalRejects"] + m["StagingRejects"] +
                m["AppendRejects"] + m["GrowthSuccesses"] and
                m["AppendStores"] == m["SpareSuccesses"] + m["GrowthSuccesses"] and
                m["GrowthSuccesses"] == sum(m[f] for f in ("Initial", "Triple", "Double", "ThreeHalves")),
                f"adaptive accounting: {k}")
        if row["success"]:
            require(m["Failures"] == 0 and m["AppendStores"] == 2 * N,
                    f"append accounting: {k}")


def read_run(path):
    path = Path(path)
    archive = None if path.is_dir() else zipfile.ZipFile(path)
    try:
        def read(name):
            if archive is None:
                return (path / name).read_text(encoding="utf-8")
            matches = [p for p in archive.namelist() if p.rsplit("/", 1)[-1] == name]
            require(len(matches) == 1, f"expected exactly one {name}")
            return archive.read(matches[0]).decode("utf-8")

        manifest = json.loads(read("manifest.json"))
        mode = manifest["mode"]
        require(manifest["schemaVersion"] == 1 and mode in ("float-adaptive-pilot", "float-adaptive-timing")
                and manifest["rounds"] == N and manifest["stride"] == STRIDE and
                tuple(manifest["formats"]) == FORMATS and tuple(manifest["workloads"]) == WORKLOADS and
                tuple(manifest["policies"]) == POLICIES and
                tuple((b["pages"], b["budget"]) for b in manifest["budgets"]) == BUDGETS and
                manifest["page"] == manifest["frames"] == 729 and
                manifest["tirBudget"] == 10_000_000 and manifest["vmBudget"] == 100_000_000 and
                isinstance(manifest["revision"], str) and len(manifest["revision"]) == 40 and
                all(c in "0123456789abcdef" for c in manifest["revision"]),
                "manifest mismatch")
        rows = index(json.loads(line) for line in read("attempts.jsonl").splitlines())
        require(set(rows) == set(matrix()), "matrix incomplete or unexpected")
        for row in rows.values():
            audit_row(row)
        complete = json.loads(read("complete.json"))
        halts = sum(r["success"] for r in rows.values())
        require(complete["runs"] == len(rows) and complete["halts"] == halts, "complete marker mismatch")
        source = {(fmt, w): read(f"{fmt}-{w}.triad") for fmt, w in itertools.product(FORMATS, WORKLOADS)}
        timings = {}
        if mode == "float-adaptive-timing":
            require(manifest["trials"] == 7 and manifest["warmups"] == 2, "timing protocol")
            timings = index(json.loads(line) for line in read("timing.jsonl").splitlines())
            require(set(timings) == {k for k, r in rows.items() if r["success"]}, "timing key mismatch")
            for k, t in timings.items():
                samples = t["samples"]
                require(len(samples) == 7 and all(math.isfinite(s) and s > 0 for s in samples) and
                        t["medianMs"] == statistics.median(samples) and
                        t["MachineSteps"] == rows[k]["MachineSteps"], f"bad timing: {k}")
        else:
            require(manifest["trials"] == manifest["warmups"] == 0, "pilot protocol")
        require(complete["timingSamples"] == len(timings) * 7, "timing sample count")
        return manifest, rows, timings, source
    finally:
        if archive is not None:
            archive.close()


def compare_formats(rows, times):
    results = {}
    for fmt in FORMATS:
        subset = {k: r for k, r in rows.items() if k[0] == fmt}
        policy_halts = Counter(r["policy"] for r in subset.values() if r["success"])
        factors = {}
        for factor in FACTORS:
            outcome = Counter()
            successful = []
            for k, fused in subset.items():
                if k[-1] != factor:
                    continue
                original_key = (*k[:-1], "legacy-" + factor)
                original = subset[original_key]
                state = ("both" if fused["success"] and original["success"] else
                         "fused_only" if fused["success"] else "original_only" if original["success"] else "neither")
                outcome[state] += 1
                if state == "both":
                    fm, gm = fused["metrics"], original["legacyMetrics"]
                    require(fm["LiveElementsRelocated"] == gm["LiveElementsRelocated"] and
                            fm["NonzeroCopies"] == gm["NonzeroPayloadWordsWritten"],
                            f"matched growth work diverged: {k}")
                    successful.append((k, original_key))
            before = sum(subset[o]["MachineSteps"] for _, o in successful)
            after = sum(subset[f]["MachineSteps"] for f, _ in successful)
            result = {"outcomes": dict(outcome), "matched_successes": len(successful),
                      "original_steps": before, "fused_steps": after,
                      "step_reduction_percent": 100 * (before - after) / before if before else None}
            if times and successful:
                ratios = [times[o]["medianMs"] / times[f]["medianMs"] for f, o in successful]
                original_ms = sum(times[o]["medianMs"] for _, o in successful)
                fused_ms = sum(times[f]["medianMs"] for f, _ in successful)
                result.update(original_median_sum_ms=original_ms, fused_median_sum_ms=fused_ms,
                              aggregate_time_reduction_percent=100 * (original_ms - fused_ms) / original_ms,
                              median_paired_speedup=statistics.median(ratios),
                              fused_faster_pairs=sum(r > 1 for r in ratios))
            factors[factor] = result
        results[fmt] = {"profiles": len(subset), "halts_by_policy": {p: policy_halts[p] for p in POLICIES},
                        "fixed_factor_comparison": factors}
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", help="fresh output directory or ZIP archive")
    parser.add_argument("--pilot", help="compare a timing run with its prior pilot (directory or ZIP)")
    args = parser.parse_args()
    manifest, rows, timing, source = read_run(args.run)
    if args.pilot:
        pilot, previous, prior_times, prior_source = read_run(args.pilot)
        require(pilot["mode"] == "float-adaptive-pilot" and not prior_times, "expected pilot archive")
        require(previous == rows and prior_source == source, "timing profile/source diverged from pilot")
    print(json.dumps({"revision": manifest["revision"], "mode": manifest["mode"],
                      "profiles": len(rows), "halts": sum(r["success"] for r in rows.values()),
                      "controlled_traps": sum(not r["success"] for r in rows.values()),
                      "timing_samples": len(timing) * 7, "formats": compare_formats(rows, timing)},
                     indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
