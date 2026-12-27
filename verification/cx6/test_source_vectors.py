import json
import unittest
from collections import Counter
from pathlib import Path

from generate_source_vectors import generate


class SourceVectorsTests(unittest.TestCase):
    def test_reproducible_fixture_and_matrix(self):
        actual = generate()
        expected = json.loads(Path(__file__).with_name("source_vectors.json").read_text())
        self.assertEqual(expected, actual)
        cases = actual["cases"]
        self.assertEqual(40, len(cases))
        self.assertEqual(40, len({case["name"] for case in cases}))
        self.assertEqual(Counter({(t, p, ok): 6 if ok else 4
                                  for t in ("complex", "complexp")
                                  for p in (False, True) for ok in (False, True)}),
                         Counter((c["type"], c["identity"], c["trap"] is None) for c in cases))
        self.assertEqual(336, sum(len(c["actions"]) for c in cases))
        self.assertEqual(1277, sum(c["checks"] for c in cases))
        for case in cases:
            # Every successful return is distinct from the failure sentinel.
            if case["expected"] is not None:
                self.assertNotEqual(-9999, case["expected"][0])
                self.assertEqual(case["checks"], case["source"].count("return " + case["type"] + "(-9999,"))
                self.assertTrue({"store", "self_append", "pop_many", "concat_slice", "function_boundary"}
                                <= set(case["actions"]))
            else:
                self.assertEqual("IndexOutOfBounds", case["trap"])
