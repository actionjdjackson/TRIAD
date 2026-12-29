from collections import Counter
from pathlib import Path
import unittest
from generate import rows


class PagedGraphTests(unittest.TestCase):
    def test_fixture_and_mandatory_transactions(self):
        records=list(rows())
        self.assertEqual(len(records),1760)
        self.assertEqual(Path(__file__).with_name('vectors.tsv').read_text(),
                         ''.join('\t'.join(map(str,r))+'\n' for r in records))
        counts=Counter(r[6] for r in records)
        for status in ('Success','InvalidHandle','OwnershipViolation','ObjectBusy','MemoryLimitExceeded','ObjectBounds'):
            self.assertGreater(counts[status],0)
        for scenario in range(8):
            r=records[scenario*220:]
            self.assertEqual(r[6][6],'MemoryLimitExceeded')
            self.assertEqual(r[5][8],r[6][8])
            self.assertEqual(r[7][6],'Success')
            self.assertEqual(r[11][6],'Success')
            self.assertEqual(r[12][8],'0,0,0,0,0,0,0,0,2,0,0||')
            self.assertEqual(r[13][6],'InvalidHandle')


if __name__=='__main__':
    unittest.main()
