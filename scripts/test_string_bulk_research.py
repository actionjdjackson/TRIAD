import json
from pathlib import Path
import tempfile
import unittest
from run_string_bulk_research import audit, sha


class BulkAuditTests(unittest.TestCase):
    def fixture(self, root):
        group = root / "self-cycle-mixed-8"
        group.mkdir()
        (group / "source.triad").write_text("source fixture")
        rows = []
        for bulk in (False, True):
            folder = group / "double" / ("atomic" if bulk else "copy")
            folder.mkdir(parents=True)
            (folder / "source.tir").write_text("synthetic TIR")
            (folder / "program.tvm").write_text("synthetic image")
            parents = 5 if bulk else 9
            initial = 30 if bulk else 60
            replacement = 20 if bulk else 0
            rows.append(dict(
                Workload="self-cycle", Pattern="mixed", Size=8, Policy="double", Bulk=bulk, Expected=8,
                Actual=8, UnprofiledActual=8, UnprofiledSteps=80 if bulk else 100,
                SourceHash=sha(group / "source.triad"), TirHash=sha(folder / "source.tir"),
                ImageHash=sha(folder / "program.tvm"), ImageWords=10, MachineSteps=80 if bulk else 100,
                Parents=parents, ParentReleases=parents, InitialParentWords=initial,
                BulkRelocations=int(bulk), BulkReplacementWords=replacement, GrossParentWords=initial + replacement,
                BulkPushes=2 if bulk else 0, BulkPops=2 if bulk else 0, PeakLogicalHeapWords=30 if bulk else 40,
                PeakAllocatedFrames=4, FinalLiveCount=0, FinalLiveWords=0, FinalHeapPages=0, FinalHeapFrames=0
            ))
        pair = dict(workload="self-cycle", pattern="mixed", n=8, policy="double", expected=8,
                    sourceSha256=rows[0]["SourceHash"], parentAllocationsSaved=4, machineStepsSaved=20,
                    grossParentWordsSaved=10, peakLogicalWordsSaved=10, peakAllocatedFramesSaved=0)
        (root / "manifest.json").write_text(json.dumps(dict(
            sizes=[8], workloads=["self-cycle"], patterns=["mixed"], policies=["double"],
            profiles=2, pairs=1, rounds=2, trials=0)))
        (root / "status.json").write_text(json.dumps(dict(state="complete", profiles=2, pairs=1, samples=0)))
        (root / "profiles.jsonl").write_text("\n".join(map(json.dumps, rows)))
        (root / "pairs.jsonl").write_text(json.dumps(pair))
        (root / "timing.jsonl").write_text("")
        return rows, pair

    def test_valid_fixture(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            self.fixture(folder)
            summary = audit(folder)
            self.assertEqual(summary["verifiedPairs"], 1)
            self.assertEqual(summary["machineStepsSaved"]["min"], 20)
            self.assertEqual(summary["peakAllocatedFramesSaved"]["ties"], 1)

    def test_corrupt_profile_and_delta(self):
        for field in ("ParentReleases", "GrossParentWords", "UnprofiledSteps", "Actual"):
            with self.subTest(field=field), tempfile.TemporaryDirectory() as tmp:
                folder = Path(tmp)
                rows, _ = self.fixture(folder)
                rows[1][field] += 1
                (folder / "profiles.jsonl").write_text("\n".join(map(json.dumps, rows)))
                with self.assertRaises(ValueError):
                    audit(folder)
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            _, pair = self.fixture(folder)
            pair["machineStepsSaved"] -= 1
            (folder / "pairs.jsonl").write_text(json.dumps(pair))
            with self.assertRaises(ValueError):
                audit(folder)

    def test_partial_and_changed_image(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            self.fixture(folder)
            (folder / "status.json").write_text(json.dumps(dict(state="running")))
            with self.assertRaises(ValueError):
                audit(folder)
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            self.fixture(folder)
            (folder / "self-cycle-mixed-8/double/atomic/program.tvm").write_text("changed")
            with self.assertRaises(ValueError):
                audit(folder)


if __name__ == "__main__":
    unittest.main()
