import unittest
from collections import Counter
from generate import generate, Model, W, pack


class OwnershipOracleTests(unittest.TestCase):
    def test_trace_coverage_and_determinism(self):
        rows = list(generate())
        self.assertEqual(rows, list(generate()))
        counts = Counter(row[4] for row in rows)
        self.assertTrue({"Success", "InvalidHandle", "OwnershipViolation",
                         "AccessDenied", "ObjectTypeMismatch", "ObjectBounds",
                         "InvalidSystemCall", "MemoryLimitExceeded"} <= counts.keys())
        self.assertEqual(8, sum(row[1] == "HALT" for row in rows))
        self.assertGreater(len(rows), 3000)

    def test_generation_and_linear_receipt(self):
        m = Model()
        m.reg[0] = (1, None, False)
        m.reg[2] = (1, None, False)
        self.assertEqual("Success", m.service(4376))
        self.assertEqual(pack(1, 1), m.reg[0][0])
        self.assertEqual("OwnershipViolation", m.service(4379))
        m.exec("MOV", 6, 0)
        self.assertEqual("Success", m.service(4377))
        self.assertIsNone(m.ref(6))
        m.reg[0] = (27, None, False)
        m.reg[2] = (1, None, False)
        m.reg[3] = (W, None, False)
        self.assertEqual("Success", m.service(4378))
        self.assertEqual(pack(1, 2), m.reg[0][0])
        self.assertIsNone(m.ref(6))
