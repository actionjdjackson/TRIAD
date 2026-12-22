"""Independent audit for the D7C-2B-2E pressure matrix, not a threshold model."""
import csv
import json
from collections import Counter
from run_string_bulk_research import require, jsonl, sha


def audit_pressure(folder):
    manifest = json.loads((folder / "manifest.json").read_text())
    status = json.loads((folder / "status.json").read_text())
    require(status["state"] == "complete", "pressure runner incomplete")
    page, frames, roomy, rounds = (manifest[k] for k in ("pageWords", "installedFrames", "roomyPages", "rounds"))
    expected_groups = {(w, p, n) for n in manifest["sizes"] for w in manifest["workloads"]
                       for p in manifest["patterns"]}
    policies = manifest["policies"]
    expected_cases = {g + (policy, bulk) for g in expected_groups for policy in policies for bulk in (False, True)}
    controls = {}
    for r in jsonl(folder / "profiles.jsonl"):
        key = (r["Workload"], r["Pattern"], r["Size"], r["Policy"], r["Bulk"])
        require(key in expected_cases and key not in controls, "control key")
        controls[key] = r
        w, p, n, policy, bulk = key
        require(r["Expected"] == r["Actual"] == r["UnprofiledActual"] == (n if w == "self-cycle" else 0),
                "control result")
        require(r["MachineSteps"] == r["UnprofiledSteps"] > 0, "control steps")
        require(all(r[k] == 0 for k in ("FinalLiveCount", "FinalLiveWords", "FinalHeapPages", "FinalHeapFrames")),
                "control heap teardown")
        require(r["Parents"] == r["ParentReleases"] > 0, "control parent reconciliation")
        require(r["GrossParentWords"] == r["InitialParentWords"] + r["BulkReplacementWords"], "control words")
        require(r["BulkPushes"] == (rounds if bulk else 0), "control bulk pushes")
        require(r["BulkPops"] == ((rounds if w == "self-cycle" else 1) if bulk else 0), "control bulk pops")
        group = folder / f"{w}-{p}-{n}"
        case = group / policy / ("atomic" if bulk else "copy")
        require(sha(group / "source.triad") == r["SourceHash"], "source hash")
        require(sha(case / "source.tir") == r["TirHash"], "TIR hash")
        require(sha(case / "program.tvm") == r["ImageHash"], "image hash")
    require(set(controls) == expected_cases and len(controls) == manifest["profiles"] == status["profiles"],
            "control count")
    for w, p, n in expected_groups:
        for policy in policies:
            c, a = (controls[w, p, n, policy, bulk] for bulk in (False, True))
            require(c["Parents"] - a["Parents"] == (2 * rounds if w == "self-cycle" else rounds + 1),
                    "unrestricted control parent prediction")
    grids = {}
    expected_attempts = set()
    rounded_pages = lambda words: (words + page - 1) // page
    for g in jsonl(folder / "groups.jsonl"):
        key = (g["workload"], g["pattern"], g["n"])
        require(key in expected_groups and key not in grids, "group key")
        group_controls = [r for k, r in controls.items() if k[:3] == key]
        logical_peaks = [rounded_pages(r["PeakLogicalHeapWords"]) for r in group_controls]
        working_peaks = [r["PeakAllocatedFrames"] - rounded_pages(r["ImageWords"]) for r in group_controls]
        logical = list(range(max(0, min(logical_peaks) - 1), max(logical_peaks) + 2))
        physical = list(range(max(0, min(working_peaks) - 1), max(working_peaks) + 2))
        require(g["logical"] == logical and g["physical"] == physical, "pressure grid derivation")
        require(g["combinedPages"] == min(logical_peaks) and g["combinedFrames"] == min(working_peaks),
                "combined budget")
        budgets = [("roomy", roomy, None), ("combined", g["combinedPages"], g["combinedFrames"])]
        budgets += [("logical", p, None) for p in logical]
        budgets += [("physical", roomy, f) for f in physical]
        require(g["configurations"] == 2 * len(policies) and
                g["expectedAttempts"] == g["configurations"] * len(budgets), "group attempt count")
        for policy in policies:
            for bulk in (False, True):
                expected_attempts.update(key + (policy, bulk) + b for b in budgets)
        grids[key] = budgets
    require(set(grids) == expected_groups and len(grids) == manifest["groups"] == status["groups"], "group count")

    attempts = {}
    counters = Counter()
    by_axis = {axis: Counter() for axis in ("roomy", "logical", "physical", "combined")}
    for r in jsonl(folder / "attempts.jsonl"):
        key = (r["workload"], r["pattern"], r["n"], r["policy"], r["bulk"],
               r["axis"], r["pages"], r["workingBudget"])
        require(key in expected_attempts and key not in attempts, "pressure attempt key")
        attempts[key] = r
        c = controls[key[:5]]
        axis, pages, budget = key[5:]
        require(r["expected"] == c["Expected"] and r["sourceHash"] == c["SourceHash"]
                and r["imageHash"] == c["ImageHash"], "pressure control identity")
        image_pages = rounded_pages(c["ImageWords"]) if budget is None else frames - budget
        require(r["imagePages"] == image_pages and r["initialFree"] == frames - image_pages,
                "initial frame accounting")
        require(r["paddingWords"] == (0 if budget is None else image_pages * page - c["ImageWords"]),
                "padding mismatch")
        o, m = r["profiled"], r["metrics"]
        require(o == r["unprofiled"], "profile/unprofiled pressure result mismatch")
        require(o["ImageFrames"] == image_pages and
                o["ImageFrames"] + o["HeapFrames"] + o["StackFrames"] + o["FreeFrames"] == frames,
                "terminal frame accounting")
        ok = o["Stop"] == "Halted"
        if ok:
            require(o["Trap"] is None and o["Actual"] == c["Expected"], "successful result")
            require(all(o[k] == 0 for k in ("LiveCount", "LiveWords", "HeapPages", "HeapFrames")),
                    "successful heap teardown")
            require(o["StackPointer"] == page ** 3, "successful stack restoration")
        else:
            require(o["Stop"] == "Trapped" and o["Trap"] == "MemoryLimitExceeded" and o["Actual"] is None,
                    "unexpected terminal trap")
        require(o["Steps"] > 0 and o["LiveCount"] >= 0 and o["LiveWords"] >= 0, "terminal values")
        def v(name):
            x = m["ManagedStringArray" + name]
            require(type(x) is int and x >= 0, "counter value")
            return x
        require(v("ParentAllocations") >= v("ParentReleases") and
                v("ParentInitialWords") >= 4 * v("ParentAllocations"), "parent allocation reconciliation")
        require(v("BulkCandidateAttempts") == v("BulkLogicalRejects") + v("BulkPhysicalRejects") +
                v("BulkRelocations"), "candidate reconciliation")
        require(v("BulkFallbackRelocations") <= v("BulkRelocations") <= v("BulkPushSuccesses"),
                "fallback reconciliation")
        if key[4]:
            pops = rounds if key[0] == "self-cycle" else 1
            require(v("BulkPushSuccesses") <= rounds and v("BulkPopSuccesses") <= pops, "bulk upper bounds")
            if ok:
                require(v("BulkPushSuccesses") == rounds and v("BulkPopSuccesses") == pops, "bulk completed counts")
            if key[3] != "adaptive":
                require(v("BulkFallbackRelocations") == 0, "fixed policy fallback")
        else:
            require(v("BulkCandidateAttempts") == v("BulkPushSuccesses") == v("BulkPopSuccesses") ==
                    v("BulkReplacementWords") == 0, "copy mutation counters")
        if ok:
            require(v("ParentAllocations") == v("ParentReleases"), "successful parent teardown")
        require(o["LiveWords"] <= m["PeakLogicalHeapWords"] <= pages * page, "logical bounds")
        require(image_pages <= m["PeakAllocatedFrames"] <= frames and
                r["peakWorkingFrames"] == m["PeakAllocatedFrames"] - image_pages, "physical bounds")
        if axis == "roomy":
            require(ok and o["Steps"] == c["MachineSteps"] and
                    v("ParentAllocations") == c["Parents"] and v("ParentInitialWords") == c["InitialParentWords"] and
                    v("BulkRelocations") == c["BulkRelocations"] and v("BulkReplacementWords") == c["BulkReplacementWords"] and
                    m["PeakLogicalHeapWords"] == c["PeakLogicalHeapWords"] and
                    m["PeakAllocatedFrames"] == c["PeakAllocatedFrames"], "roomy control mismatch")
        outcome = "halted" if ok else "memoryLimit"
        counters[outcome] += 1
        by_axis[axis][outcome] += 1
        if v("BulkFallbackRelocations"):
            counters["fallback" + ("Halted" if ok else "Trapped")] += 1
            by_axis[axis]["fallback" + ("Halted" if ok else "Trapped")] += 1
            counters["fallbackRelocations"] += v("BulkFallbackRelocations")
            by_axis[axis]["fallbackRelocations"] += v("BulkFallbackRelocations")
        if axis == "logical" and v("BulkPhysicalRejects"):
            counters["logicalAxisPhysicalCandidateRejects"] += 1
        if axis == "physical" and v("BulkLogicalRejects"):
            counters["physicalAxisLogicalCandidateRejects"] += 1
    require(set(attempts) == expected_attempts and len(attempts) == status["attempts"], "complete pressure grid")

    def halted(r):
        return r["profiled"]["Stop"] == "Halted"

    def compare(first, second):
        return ("bothHalt" if halted(second) else "firstOnly") if halted(first) else (
            "secondOnly" if halted(second) else "bothTrap")

    comparison = {axis: Counter() for axis in by_axis}
    adaptive = {policy: {axis: Counter() for axis in by_axis} for policy in policies if policy != "adaptive"}
    with (folder / "comparisons.csv").open("x", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(["workload", "pattern", "size", "policy", "axis", "pages", "workingBudget",
                         "atomicVsCopy", "atomicFallbackRelocations", "copySteps", "atomicSteps",
                         "copyPeakLogicalWords", "atomicPeakLogicalWords", "copyPeakWorkingFrames",
                         "atomicPeakWorkingFrames"])
        for g, budgets in grids.items():
            for b in budgets:
                axis = b[0]
                for policy in policies:
                    c, a = (attempts[g + (policy, bulk) + b] for bulk in (False, True))
                    cmp = compare(a, c)
                    comparison[axis][cmp] += 1
                    writer.writerow([*g, policy, *b, cmp, a["metrics"]["ManagedStringArrayBulkFallbackRelocations"],
                                     c["profiled"]["Steps"], a["profiled"]["Steps"],
                                     c["metrics"]["PeakLogicalHeapWords"], a["metrics"]["PeakLogicalHeapWords"],
                                     c["peakWorkingFrames"], a["peakWorkingFrames"]])
                    if policy != "adaptive":
                        adaptive[policy][axis][compare(attempts[g + ("adaptive", True) + b], a)] += 1

    # Detect holes only among the tested budgets, not extrapolated thresholds.
    holes = {axis: 0 for axis in ("logical", "physical")}
    with (folder / "sampled-minima.csv").open("x", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(["workload", "pattern", "size", "policy", "bulk", "axis",
                         "lowestTestedHalt", "testedSuccessThenFailure"])
        for k in controls:
            for axis in holes:
                ordered = [(b[1] if axis == "logical" else b[2], halted(attempts[k + b]))
                           for b in grids[k[:3]] if b[0] == axis]
                ordered.sort()
                passes = [b for b, ok in ordered if ok]
                minimum = min(passes) if passes else None
                hole = minimum is not None and any(b > minimum and not ok for b, ok in ordered)
                holes[axis] += int(hole)
                writer.writerow([*k, axis, minimum, hole])
    return {"verifiedControls": len(controls), "verifiedGroups": len(grids), "verifiedPressureProbes": len(attempts),
            "outcomes": dict(counters), "byAxis": {a: dict(c) for a, c in by_axis.items()},
            "atomicVsCopy": {a: dict(c) for a, c in comparison.items()},
            "adaptiveVsFixed": {p: {a: dict(c) for a, c in d.items()} for p, d in adaptive.items()},
            "testedSuccessThenFailure": holes}
