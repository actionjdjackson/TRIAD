import collections
import pathlib
import unittest
from generate import rows


class ModelTests(unittest.TestCase):
    def test_fixture_and_required_denials(self):
        expected = list(rows())
        lines = ["\t".join(map(str, row)) for row in expected]
        self.assertEqual(lines, pathlib.Path(__file__).with_name("vectors.tsv").read_text().splitlines())
        self.assertEqual(2400, len(lines))
        self.assertEqual(
            {"Success": 1061, "InvalidHandle": 521, "ObjectBounds": 349,
             "MemoryLimitExceeded": 141, "HandleLimitExceeded": 130,
             "ReferenceOverflow": 76, "ObjectBusy": 73, "OwnershipViolation": 49},
            dict(collections.Counter(row[10] for row in expected)))
        for row in expected:
            for state in row[12:]:
                ledger, data = state.split("|")
                slots, owners, retired, free, objects, words, pins, nonzero, reclaimed = map(int, ledger.split(","))
                self.assertEqual(4, slots + retired + free)
                self.assertLessEqual(slots, owners)
                self.assertLessEqual(words, 24)
                self.assertLessEqual(pins, 3)
                self.assertLessEqual(nonzero, words)
                self.assertEqual(objects, len(data.split(";")) if data else 0)
