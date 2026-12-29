from collections import Counter
from pathlib import Path
import unittest

from generate import fixture, Model, W


class StackOracleTests(unittest.TestCase):
    def test_fixture_and_rollback(self):
        rows = list(fixture())
        self.assertEqual(1440,len(rows))
        self.assertEqual(Counter({"Success":810,"StackBounds":470,
                                  "MemoryLimitExceeded":54,"InvalidHandle":53,"ObjectBusy":53}),
                         Counter(row[6] for row in rows))
        text = "".join("\t".join(map(str,row))+"\n" for row in rows)
        self.assertEqual(Path(__file__).with_name("vectors.tsv").read_text(),text)
        self.assertEqual(rows[3][-1],rows[5][-1])  # last rental denied, no payload/residency change
        self.assertEqual("MemoryLimitExceeded",rows[5][6])
        self.assertEqual("Success",rows[6][6])

    def test_shrink_requires_zero_on_regrowth(self):
        m = Model()
        self.assertEqual("Success",m.apply("resize",W+1,0,0)[0])
        m.apply("write",0,18,0)
        m.apply("write",1,19,0)
        m.apply("write",2,20,0)
        m.apply("resize",W-1,0,0)
        m.apply("resize",W+1,0,0)
        self.assertEqual([0,0,20],m.values[:3])
        self.assertEqual({1},m.resident)
