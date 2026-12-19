#!/usr/bin/env python3
"""Audit archived C4G-A–D logs; no VM execution or third-party packages."""
import argparse
from collections import Counter
import hashlib
import itertools
import json
import math
from pathlib import Path
import statistics
import zipfile

POLICIES = ("adaptive", "triple", "double", "three-halves", "direct")
LEGACY = POLICIES + tuple("legacy-" + p for p in POLICIES[1:4])
WORKLOADS = ("equal", "three", "asymmetric", "mixed", "phased")
LENGTHS = (243, 486, 726, 972)
FIELDS = ("workload", "n", "reclaim", "pages", "budget", "policy")
REVISIONS = (
    "96cb05a01802b7a427df4d7f11d226be1d158ee8",
    "4d8837524cdbd54d7b9586fc991f37df883f9228",
    "9540a3d015f62f7a28c784fb568e28d1d614bdae",
    "4944550d9e7526d7896e00df3071edecf7264403",
)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def key(row):
    return tuple(row[field] for field in FIELDS)


def index(rows):
    result = {}
    for row in rows:
        k = key(row)
        require(k not in result, f"Duplicate key: {k}")
        result[k] = row
    return result


def matrix(stage):
    lengths = (726,) if stage == 0 else LENGTHS
    workloads = WORKLOADS[:2] if stage == 0 else WORKLOADS
    policies = POLICIES if stage < 2 else LEGACY
    for w, n, reclaim in itertools.product(workloads, lengths, (False, True)):
        center = 4 if w == "three" else 3
        if stage != 0:
            center = max(2, (center * n + 725) // 726)
        for pages, budget, policy in itertools.product(
            range(center - 1, center + 2), range(center, center + 3), policies
        ):
            yield w, n, reclaim, pages, budget, policy


def checksum(w, n):
    a = n * (n + 1) // 2
    return {"equal": 3 * a, "three": 6 * a, "mixed": a, "phased": 3 * a,
            "asymmetric": a + sum(2 * (i + 1) for i in range(0, n, 3))}[w]


def audit_row(row):
    k = key(row)
    require(row["expected"] == checksum(row["workload"], row["n"]), f"Checksum expectation: {k}")
    if row["success"]:
        require(row["stop"] == "Halted" and row["trap"] is None and
                row["value"] == row["expected"], f"Incorrect success: {k}")
    else:
        require(row["stop"] == "Trapped" and row["trap"] == "MemoryLimitExceeded" and
                row["value"] is None, f"Unexpected failure: {k}")
    require(row["ImageFrames"] == 729 - row["budget"] and
            sum(row[f] for f in ("ImageFrames", "StackFrames", "HeapFrames", "FreeFrames")) == 729,
            f"Frame accounting: {k}")
    require(row["LiveWords"] <= row["pages"] * 729 and
            0 < row["MachineSteps"] <= 100_000_000, f"Budget accounting: {k}")
    if row["policy"].startswith("legacy-"):
        m = row["legacyMetrics"]
        require(row["metrics"] is None and m["Requests"] ==
                m["Relocations"] + m["NoOps"] + m["Failures"], f"Legacy counters: {k}")
    else:
        m = row["metrics"]
        require(m["Attempts"] == m["SpareSuccesses"] + m["GrowthSuccesses"] + m["Failures"]
                and m["Candidates"] == m["LogicalRejects"] + m["StagingRejects"] +
                m["AppendRejects"] + m["GrowthSuccesses"]
                and m["AppendStores"] == m["SpareSuccesses"] + m["GrowthSuccesses"]
                and m["GrowthSuccesses"] == sum(m[f] for f in ("Initial", "Triple", "Double", "ThreeHalves")),
                f"Adaptive counters: {k}")


def read_archive(path, stage):
    with zipfile.ZipFile(path) as z:
        def read(name):
            matches = [p for p in z.namelist() if p.rsplit("/", 1)[-1] == name]
            require(len(matches) == 1, f"{path}: expected one {name}")
            return z.read(matches[0]).decode("utf-8")
        manifest = json.loads(read("manifest.json"))
        require(manifest["revision"] == REVISIONS[stage] and manifest["schemaVersion"] == 1,
                f"Unexpected archive identity: {path}")
        rows = index(json.loads(line) for line in read("attempts.jsonl").splitlines())
        require(set(rows) == set(matrix(stage)), f"Matrix mismatch: {path}")
        require(json.loads(read("complete.json"))["runs"] == len(rows), f"Incomplete: {path}")
        for row in rows.values():
            audit_row(row)
        timing = {}
        if stage == 3:
            tm = json.loads(read("timing-manifest.json"))
            require(tm["trials"] == 7 and tm["warmups"] == 2, "Unexpected timing protocol")
            timing = index(json.loads(line) for line in read("timing.jsonl").splitlines())
            require(set(timing) == {k for k, r in rows.items() if r["success"]}, "Timing key mismatch")
            for k, t in timing.items():
                samples = t["samples"]
                require(len(samples) == 7 and all(math.isfinite(s) and s > 0 for s in samples)
                        and t["medianMs"] == statistics.median(samples)
                        and t["MachineSteps"] == rows[k]["MachineSteps"], f"Invalid timing row: {k}")
    return rows, timing


def compatible(old, new):
    return all(new.get(field) == value for field, value in old.items())


def analyze(paths):
    archives = [read_archive(path, i) for i, path in enumerate(paths)]
    a, b, c, d = (archive[0] for archive in archives)
    timing = archives[3][1]
    for old, new in ((a, b), (b, c), (c, d)):
        require(all(k in new and compatible(r, new[k]) for k, r in old.items()),
                "Repeated deterministic rows disagree")
    for workload, pages, frames, winner in (("equal", 3, 4, "adaptive"), ("three", 4, 5, "direct")):
        selected = {p for p in POLICIES if a[(workload, 726, True, pages, frames, p)]["success"]}
        # The equal-array prediction only excludes fixed factors; direct also fails.
        require(selected == {winner}, f"Pilot prediction mismatch: {workload}")
    successes = Counter(r["policy"] for r in b.values() if r["success"])
    code_reductions = []
    pairs = []
    by_factor = {}
    for factor in POLICIES[1:4]:
        group = []
        for k, fused in c.items():
            if k[-1] != factor:
                continue
            legacy_key = (*k[:-1], "legacy-" + factor)
            legacy = c[legacy_key]
            require(fused["success"] == legacy["success"], f"Paired outcome mismatch: {k}")
            code_reductions.append(100 * (1 - fused["codeWords"] / legacy["codeWords"]))
            if fused["success"]:
                require(fused["metrics"]["LiveElementsRelocated"] ==
                        legacy["legacyMetrics"]["LiveElementsRelocated"], f"Paired relocation mismatch: {k}")
                group.append((fused, legacy, timing[k]["medianMs"], timing[legacy_key]["medianMs"]))
        pairs.extend(group)
        by_factor[factor] = {
            "pairs": len(group),
            "median_step_reduction_percent": statistics.median(
                100 * (1 - f["MachineSteps"] / l["MachineSteps"]) for f, l, _, _ in group),
            "median_speedup": statistics.median(lt / ft for _, _, ft, lt in group),
            "fused_median_ms_sum": math.fsum(ft for _, _, ft, _ in group),
            "legacy_median_ms_sum": math.fsum(lt for _, _, _, lt in group),
        }
    legacy_steps = sum(l["MachineSteps"] for _, l, _, _ in pairs)
    fused_steps = sum(f["MachineSteps"] for f, _, _, _ in pairs)
    old_ms = math.fsum(lt for _, _, _, lt in pairs)
    new_ms = math.fsum(ft for _, _, ft, _ in pairs)
    agg = lambda policy, k: b[(*k, policy)]["success"]
    configs = {k[:-1] for k in b}
    adaptive_double = Counter((agg("adaptive", k), agg("double", k)) for k in configs)
    reclamation = Counter((r["success"], b[(k[0], k[1], True, *k[3:])]["success"])
                          for k, r in b.items() if not k[2])
    def transitions(counts):
        return {name: counts[pair] for name, pair in
                (("both_succeed", (True, True)), ("first_only", (True, False)),
                 ("second_only", (False, True)), ("neither", (False, False)))}
    m = [r["metrics"] for r in b.values()]
    return {
        "archives": [{"filename": p.name, "sha256": hashlib.sha256(p.read_bytes()).hexdigest(),
                      "recorded_revision": REVISIONS[i], "rows": len(rows),
                      "successes": sum(r["success"] for r in rows.values()),
                      "controlled_traps": sum(not r["success"] for r in rows.values())}
                     for i, (p, (rows, _)) in enumerate(zip(paths, archives))],
        "expanded_policy_successes": dict(successes),
        "expanded_configurations": len(configs),
        "expanded_adaptive_vs_double": transitions(adaptive_double),
        "expanded_reclamation_off_vs_on": transitions(reclamation),
        "expanded_oracle_successes": sum(any(agg(p, k) for p in POLICIES) for k in configs),
        "expanded_rejections": {f: sum(row[f] for row in m)
                                for f in ("LogicalRejects", "StagingRejects", "AppendRejects")},
        "matched_fixed_outcome_pairs": len(c) // len(LEGACY) * 3,
        "matched_successful_pairs": len(pairs),
        "fused_steps": fused_steps, "legacy_steps": legacy_steps,
        "step_reduction_percent": 100 * (1 - fused_steps / legacy_steps),
        "median_code_word_reduction_all_pairs_percent": statistics.median(code_reductions),
        "median_code_word_reduction_successful_pairs_percent": statistics.median(
            100 * (1 - f["codeWords"] / l["codeWords"]) for f, l, _, _ in pairs),
        "timing_rows": len(timing), "timing_samples": sum(len(t["samples"]) for t in timing.values()),
        "documented_warmup_runs": 2 * len(timing),
        "fused_faster_pairs": sum(ft < lt for _, _, ft, lt in pairs),
        "median_paired_speedup": statistics.median(lt / ft for _, _, ft, lt in pairs),
        "fused_median_ms_sum": new_ms, "legacy_median_ms_sum": old_ms,
        "aggregate_time_reduction_percent": 100 * (1 - new_ms / old_ms),
        "median_sample_range_over_median_percent": statistics.median(
            100 * (max(t["samples"]) - min(t["samples"])) / t["medianMs"] for t in timing.values()),
        "by_factor": by_factor,
    }


def write_figure(summary, path):
    """Generate a dependency-free, labeled figure from the verified summary."""
    lines = [
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 850 550" role="img" aria-labelledby="title desc">',
        '<title id="title">C4G integer-array experiments</title>',
        '<desc id="desc">Five policy completion counts and two matched fused versus original comparisons.</desc>',
        '<rect width="850" height="550" rx="12" fill="#ffffff"/>',
        '<g font-family="system-ui,sans-serif" fill="#172b42">',
        '<text x="30" y="39" font-size="23" font-weight="700">Integer-array pressure and instruction fusion</text>',
        '<text x="30" y="77" font-size="17" font-weight="600">C4G-B: completions out of 360 configurations per policy</text>',
    ]
    colors = ("#126b86", "#778ca0", "#778ca0", "#778ca0", "#778ca0")
    labels = ("Adaptive 3→2→1.5", "Fixed 3×", "Fixed 2×", "Fixed 1.5×", "Direct 3→1.5")
    for i, (p, label, color) in enumerate(zip(POLICIES, labels, colors)):
        n = summary["expanded_policy_successes"][p]
        y = 101 + 38 * i
        lines.extend([f'<text x="30" y="{y+17}" font-size="14">{label}</text>',
                      f'<rect x="225" y="{y}" width="510" height="23" rx="4" fill="#e8edf1"/>',
                      f'<rect x="225" y="{y}" width="{510*n/360:.2f}" height="23" rx="4" fill="{color}"/>',
                      f'<text x="747" y="{y+17}" font-size="14">{n}/360</text>'])
    lines.extend([
        '<text x="30" y="322" font-size="17" font-weight="600">C4G-C/D: aggregate work in 434 matched successful pairs</text>',
        '<text x="30" y="346" font-size="13" fill="#52667a">Original fixed policy = 100%; fused fixed policy uses the identical growth factor.</text>',
    ])
    for i, (name, reduction) in enumerate((
        ("Guest VM steps", summary["step_reduction_percent"]),
        ("Host run time", summary["aggregate_time_reduction_percent"]),
    )):
        y = 367 + i * 61
        lines.extend([
            f'<text x="30" y="{y+17}" font-size="14">{name}</text>',
            f'<rect x="225" y="{y}" width="510" height="23" rx="4" fill="#e8edf1"/>',
            f'<rect x="225" y="{y}" width="{510*(1-reduction/100):.2f}" height="23" rx="4" fill="#126b86"/>',
            f'<text x="747" y="{y+17}" font-size="14">{reduction:.1f}% less</text>',
            f'<text x="225" y="{y+39}" font-size="12" fill="#52667a">Fused (blue) versus original (full bar)</text>',
        ])
    lines.extend([
        '<text x="30" y="521" font-size="12" fill="#52667a">Host: .NET 10.0.15 on macOS Arm64; seven unprofiled samples per successful case.</text>',
        '</g></svg>',
    ])
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archives", type=Path, nargs=4, metavar="ZIP",
                        help="C4G-A pilot, B expanded, C comparison, D timing, in that order")
    parser.add_argument("--figure", type=Path, help="Optional SVG output path")
    args = parser.parse_args()
    # Stable decimal precision for cross-version Python report comparisons.
    def rounded(value):
        if isinstance(value, dict):
            return {k: rounded(v) for k, v in value.items()}
        if isinstance(value, list):
            return [rounded(v) for v in value]
        return round(value, 8) if isinstance(value, float) else value
    summary = rounded(analyze(args.archives))
    if args.figure:
        write_figure(summary, args.figure)
    print(json.dumps(summary, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
