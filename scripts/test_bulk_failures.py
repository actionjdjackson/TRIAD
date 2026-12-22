import unittest
from audit_bulk_failures import check


class FailureAuditTests(unittest.TestCase):
    def setUp(self):
        self.row = dict(pages=1, bulk=True, workload='accumulate', n=1,
                        profiled=dict(Stop='Trapped', Trap='MemoryLimitExceeded',
                                      RegisterWords='0,0,0,0,0,3672', FreeFrames=1,
                                      LiveCount=3, LiveWords=689))
        self.f = dict(Phase='copySpan', Cause='fragmentation', RequestedWords=24,
                      FreeWords=40, LargestExtent=18, AvailableIdentifiers=100,
                      FreeFrames=1, ColdFrames=None, ReclaimedFrames=0)

    def test_resources(self):
        self.assertEqual(check(self.row, self.f), (3672, 'fragmentation'))
        self.assertEqual(check(self.row, dict(self.f, AvailableIdentifiers=0,
                                             Cause='identifiers'))[1], 'identifiers')
        self.assertEqual(check(self.row, dict(self.f, LargestExtent=24, ColdFrames=2,
                                             Cause='frames'))[1], 'frames')
        self.row['profiled']['LiveWords'] = 709
        self.assertEqual(check(self.row, dict(self.f, FreeWords=20, Cause='words'))[1], 'words')

    def test_invalid(self):
        for change in (dict(Cause='words'), dict(FreeFrames=0), dict(Phase='pop'),
                       dict(LargestExtent=24, ColdFrames=1, Cause='frames'), dict(RequestedWords=25)):
            with self.assertRaises(ValueError):
                check(self.row, dict(self.f, **change))
        with self.assertRaises(ValueError):
            check(self.row, None)
        self.row['profiled']['Stop'] = 'Halted'
        self.assertIsNone(check(self.row, None))
        with self.assertRaises(ValueError):
            check(self.row, self.f)

    def test_relocation_reuses_identifier(self):
        self.row['profiled']['RegisterWords'] = '0,0,0,0,0,3676'
        self.assertEqual(check(self.row, dict(self.f, Phase='relocate',
                                             AvailableIdentifiers=0))[1], 'fragmentation')
        f = dict(self.f, Phase='append', Cause='frames', ColdFrames=3,
                 LargestExtent=40, ReclaimedFrames=1)
        self.assertEqual(check(self.row, f)[1], 'frames')
        with self.assertRaises(ValueError):
            check(self.row, dict(f, ColdFrames=2))
