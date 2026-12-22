import json
from pathlib import Path
import tempfile
import unittest

from audit_string_bulk_pressure import audit_pressure
from run_string_bulk_research import sha


def write_jsonl(path, rows):
    path.write_text("\n".join(json.dumps(r) for r in rows))


class BulkPressureAuditTests(unittest.TestCase):
    def fixture(self, root):
        # Synthetic small geometry and deliberately mixed halt/trap outcomes.
        page, frames, roomy, rounds = 10, 16, 8, 2
        policies = ["triple", "adaptive"]
        group = root / "accumulate-mixed-2"
        group.mkdir()
        (group / "source.triad").write_text("source")
        profiles = []
        for policy in policies:
            for bulk in (False, True):
                case = group / policy / ("atomic" if bulk else "copy")
                case.mkdir(parents=True)
                (case / "source.tir").write_text("TIR")
                (case / "program.tvm").write_text("image")
                parents = 2 if bulk else 5
                initial = 14 if bulk else 30
                replacement = 8 if bulk else 0
                profiles.append(dict(
                    Workload="accumulate", Pattern="mixed", Size=2, Policy=policy, Bulk=bulk,
                    Expected=0, Actual=0, UnprofiledActual=0, UnprofiledSteps=100, MachineSteps=100,
                    ImageWords=10, SourceHash=sha(group / "source.triad"),
                    TirHash=sha(case / "source.tir"), ImageHash=sha(case / "program.tvm"),
                    Parents=parents, ParentReleases=parents, InitialParentWords=initial,
                    BulkRelocations=int(bulk), BulkReplacementWords=replacement,
                    GrossParentWords=initial + replacement, BulkPushes=2 if bulk else 0, BulkPops=int(bulk),
                    PeakLogicalHeapWords=25 if bulk else 20, PeakAllocatedFrames=6 if bulk else 5,
                    FinalLiveCount=0, FinalLiveWords=0, FinalHeapPages=0, FinalHeapFrames=0))
        write_jsonl(root / "profiles.jsonl", profiles)
        logical = [1, 2, 3, 4]
        physical = [3, 4, 5, 6]
        budgets = [("roomy", roomy, None), ("combined", 2, 4)]
        budgets += [("logical", p, None) for p in logical]
        budgets += [("physical", roomy, f) for f in physical]
        write_jsonl(root / "groups.jsonl", [dict(
            workload="accumulate", pattern="mixed", n=2, logical=logical, physical=physical,
            combinedPages=2, combinedFrames=4, configurations=4, expectedAttempts=4 * len(budgets))])
        rows = []
        for p in profiles:
            for axis, pages, budget in budgets:
                bulk = p["Bulk"]
                image_pages = 1 if budget is None else frames - budget
                working = p["PeakAllocatedFrames"] - 1
                ok = pages * page >= p["PeakLogicalHeapWords"] and (budget is None or budget >= working)
                fallback = int(ok and bulk and axis == "logical" and p["Policy"] == "adaptive")
                outcome = dict(Stop="Halted" if ok else "Trapped", Trap=None if ok else "MemoryLimitExceeded",
                               Actual=0 if ok else None, Steps=100 if ok else 5, StackPointer=page**3,
                               ImageFrames=image_pages, HeapFrames=0, StackFrames=0, FreeFrames=frames-image_pages,
                               HeapPages=0, LiveCount=0, LiveWords=0)
                fields = dict(
                    ParentAllocations=p["Parents"] if ok else 0, ParentReleases=p["ParentReleases"] if ok else 0,
                    ParentInitialWords=p["InitialParentWords"] if ok else 0, BulkRelocations=int(ok and bulk),
                    BulkReplacementWords=p["BulkReplacementWords"] if ok else 0,
                    BulkPushSuccesses=2 if ok and bulk else 0, BulkPopSuccesses=int(ok and bulk),
                    BulkCandidateAttempts=int(ok and bulk) + fallback, BulkLogicalRejects=fallback,
                    BulkPhysicalRejects=0, BulkFallbackRelocations=fallback)
                m = {"ManagedStringArray" + k: val for k, val in fields.items()}
                m.update(PeakLogicalHeapWords=p["PeakLogicalHeapWords"] if ok else 0,
                         PeakAllocatedFrames=image_pages + working if ok else image_pages)
                rows.append(dict(workload="accumulate", pattern="mixed", n=2, policy=p["Policy"], bulk=bulk,
                                 axis=axis, pages=pages, workingBudget=budget, expected=0,
                                 sourceHash=p["SourceHash"], imageHash=p["ImageHash"], imagePages=image_pages,
                                 initialFree=frames-image_pages,
                                 paddingWords=0 if budget is None else image_pages*page-p["ImageWords"],
                                 peakWorkingFrames=m["PeakAllocatedFrames"]-image_pages,
                                 profiled=outcome, unprofiled=outcome.copy(), metrics=m))
        write_jsonl(root / "attempts.jsonl", rows)
        (root / "manifest.json").write_text(json.dumps(dict(
            pageWords=page, installedFrames=frames, roomyPages=roomy, rounds=rounds,
            sizes=[2], workloads=["accumulate"], patterns=["mixed"], policies=policies,
            groups=1, profiles=4)))
        (root / "status.json").write_text(json.dumps(dict(
            state="complete", groups=1, profiles=4, attempts=len(rows))))
        return rows

    def test_complete_matrix_and_comparisons(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.fixture(root)
            result = audit_pressure(root)
            self.assertEqual(result["verifiedPressureProbes"], 40)
            self.assertGreater(result["outcomes"]["memoryLimit"], 0)
            self.assertEqual(result["outcomes"]["fallbackHalted"], 2)
            self.assertEqual(result["atomicVsCopy"]["roomy"]["bothHalt"], 2)
            self.assertEqual(result["atomicVsCopy"]["combined"]["secondOnly"], 2)

    def test_invalid_counter_and_profile_state(self):
        for which in ("candidate", "profile", "grid", "missing"):
            with self.subTest(which=which), tempfile.TemporaryDirectory() as tmp:
                root = Path(tmp)
                rows = self.fixture(root)
                if which == "candidate":
                    rows[0]["metrics"]["ManagedStringArrayBulkCandidateAttempts"] += 1
                elif which == "profile":
                    rows[0]["unprofiled"]["Steps"] += 1
                elif which == "grid":
                    rows[0]["pages"] += 1
                else:
                    rows.pop()
                write_jsonl(root / "attempts.jsonl", rows)
                with self.assertRaises(ValueError):
                    audit_pressure(root)


if __name__ == "__main__":
    unittest.main()
