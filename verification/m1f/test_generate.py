from collections import Counter
from pathlib import Path
import unittest
from generate import rows


class PageModelTests(unittest.TestCase):
    def test_fixture_and_denial_prefix(self):
        records = list(rows())
        self.assertEqual(len(records),1600)
        self.assertEqual(Path(__file__).with_name('vectors.tsv').read_text(),
                         ''.join('\t'.join(map(str,row))+'\n' for row in records))
        counts = Counter(x[8] for x in records)
        for status in ('Success','MemoryBounds','MemoryLimitExceeded','AccessDenied',
                       'UnmappedAddress','ObjectBusy','InvalidHandle'):
            self.assertGreater(counts[status],0)
        for scenario in range(8):
            r = records[scenario*200:]
            self.assertEqual(r[7][8],'MemoryLimitExceeded')
            self.assertEqual(r[6][10],r[7][10])
            self.assertEqual(r[8][8],'Success')
            self.assertEqual(r[10][8],'AccessDenied')
            self.assertEqual(r[9][10],r[10][10])
            self.assertEqual(r[12][8],'InvalidHandle')
            self.assertEqual(r[14][9],0)


if __name__ == '__main__':
    unittest.main()
