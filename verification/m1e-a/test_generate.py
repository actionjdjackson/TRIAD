import collections
import pathlib
import unittest
from generate import rows


class ModelTests(unittest.TestCase):
    def test_replay_fixture(self):
        generated = list(rows())
        self.assertEqual(2400, len(generated))
        fixture = ["\t".join(map(str, row)) for row in generated]
        self.assertEqual(fixture, pathlib.Path(__file__).with_name("vectors.tsv").read_text().splitlines())
        outcomes = collections.Counter(row[6] for row in generated)
        self.assertEqual({"Success", "InvalidHandle", "HandleLimitExceeded",
                          "ReferenceOverflow", "OwnershipViolation"}, set(outcomes))
        for row in generated:
            for start in (9, 13):
                live, owners, retired, available = row[start:start+4]
                self.assertEqual(5, live + retired + available)
                self.assertLessEqual(live, owners)
                self.assertLessEqual(owners, live * 3)
