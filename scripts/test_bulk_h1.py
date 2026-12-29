import copy
import unittest
from audit_bulk_h1 import validate


class H1Tests(unittest.TestCase):
    def setUp(self):
        o = dict(Stop='Halted', Trap=None, Actual=0, Steps=200, StackPointer=729**3,
                 ImageFrames=4, StackFrames=1, HeapFrames=0, FreeFrames=724,
                 LiveWords=0, LiveCount=0, HeapPages=0)
        m = dict(PeakLogicalHeapWords=4000, PeakAllocatedFrames=12,
                 ManagedStringArrayParentAllocations=6, ManagedStringArrayParentReleases=6)
        m.update({'ManagedStringArrayBulk'+k:v for k,v in dict(CandidateAttempts=1,
            LogicalRejects=0, PhysicalRejects=0, Relocations=1, FallbackRelocations=0,
            PushSuccesses=20, PopSuccesses=1, ReplacementWords=1284).items()})
        self.base = dict(workload='accumulate', pattern='mixed', n=64, policy='adaptive',
                         bulk=True, axis='logical', pages=8, workingBudget=None, expected=0,
                         sourceHash='s', imageHash='i', initialFree=725, imagePages=4, paddingWords=0,
                         peakWorkingFrames=8, profiled=o, unprofiled=copy.deepcopy(o), metrics=m, failure=None)
        self.r = dict(copy.deepcopy(self.base), target=1280, attempted=True, accepted=True, rejection=None)

    def test_exact_and_invalid(self):
        validate(self.base, self.r, 200)
        for field, bad in [('target', 64), ('attempted', False), ('pages', 7), ('accepted', False),
                           ('imageHash', 'changed'), ('rejection', 'extent')]:
            with self.assertRaises(ValueError):
                validate(self.base, dict(self.r, **{field:bad}), 200)
        self.r['profiled']['Steps'] += 1
        with self.assertRaises(ValueError):
            validate(self.base, self.r, 200)

    def test_fallback_must_match(self):
        self.r.update(accepted=False, rejection='extent')
        self.r['metrics'].update(ManagedStringArrayBulkCandidateAttempts=2,
                                 ManagedStringArrayBulkLogicalRejects=1,
                                 ManagedStringArrayBulkFallbackRelocations=1)
        validate(self.base, self.r, 200)
        self.base['profiled']['Steps'] += 1
        with self.assertRaises(ValueError):
            validate(self.base, self.r, 200)
