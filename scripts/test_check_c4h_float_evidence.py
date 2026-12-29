import unittest
import check_c4h_float_evidence as audit


class FloatEvidenceAuditTests(unittest.TestCase):
    def test_matrix_and_checksums(self):
        keys = list(audit.matrix())
        self.assertEqual(len(keys), 512)
        self.assertEqual(len(set(keys)), 512)
        self.assertEqual(audit.checksum("dense"), -263901)
        self.assertEqual(audit.checksum("mixed"), 263901)
        self.assertEqual(audit.checksum("zero"), 0)
        self.assertEqual(audit.checksum("sparse"), (1 + 244 + 487) - 2 * (122 + 365 + 608))

    def test_duplicate_key_rejected(self):
        row = dict(zip(audit.FIELDS, next(audit.matrix())))
        with self.assertRaises(ValueError):
            audit.index([row, row])

    def test_controlled_trap_and_counter_validation(self):
        row = dict(zip(audit.FIELDS, next(audit.matrix())))
        row.update(expected=audit.checksum(row["workload"]), success=False,
                   stop="Trapped", trap="MemoryLimitExceeded", value=None,
                   ImageFrames=726, StackFrames=1, HeapFrames=1, FreeFrames=1,
                   LiveWords=5, MachineSteps=4, codeWords=10, legacyMetrics=None,
                   metrics=dict(Attempts=1, SpareSuccesses=0, GrowthSuccesses=0, Failures=1,
                                Candidates=1, LogicalRejects=1, StagingRejects=0, AppendRejects=0,
                                AppendStores=0, Initial=0, Triple=0, Double=0, ThreeHalves=0))
        audit.audit_row(row)
        row["metrics"]["AppendStores"] = 1
        with self.assertRaises(ValueError):
            audit.audit_row(row)


if __name__ == "__main__":
    unittest.main()
