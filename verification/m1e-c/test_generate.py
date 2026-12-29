from collections import Counter
from pathlib import Path
import unittest

from generate import rows


class GraphModelTests(unittest.TestCase):
    def test_fixture_and_required_cases(self):
        records = list(rows())
        text = ''.join('\t'.join(map(str, row)) + '\n' for row in records)
        self.assertEqual(Path(__file__).with_name('vectors.tsv').read_text(), text)
        self.assertEqual(len(records), 3600)
        counts = Counter(r[8] for r in records)
        for status in ('Success','OwnershipViolation','ReferenceOverflow',
                       'MemoryLimitExceeded','ObjectBounds','ObjectBusy',
                       'HandleLimitExceeded','InvalidHandle'):
            self.assertGreater(counts[status], 0)
        for scenario in range(12):
            r = records[300*scenario:]
            self.assertEqual(r[5][8], 'OwnershipViolation') # cycle
            self.assertEqual(r[7][8], 'Success') # self replacement at limit
            self.assertEqual(r[8][8], 'OwnershipViolation') # late denial
            self.assertEqual(r[17][8], 'Success') # orphan pin load
            self.assertEqual(r[19][10], '0,0,0,5,0,0,0,0,3,0,0|')
            self.assertEqual(r[20][8], 'InvalidHandle') # stale child


if __name__ == '__main__':
    unittest.main()
