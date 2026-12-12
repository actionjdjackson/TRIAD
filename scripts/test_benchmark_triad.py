"""Standard-library tests of the Phase 3E.7D report contract."""
import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('suite', Path(__file__).with_name('benchmark-triad.py'))
suite = importlib.util.module_from_spec(spec)
spec.loader.exec_module(suite)
OUTPUT = b'1000\n'
PROFILE = '''PROFILE steps=65062 fetchFaults=0 decodeFaults=0 taken=10012 notTaken=1 packs=1001 unpacks=6003
PROFILE opcode Halt=1
PROFILE opcode LoadImmediate=12016
PROFILE opcode Move=1
PROFILE opcode Add=2000
PROFILE opcode AddImmediate=8009
PROFILE opcode Compare=1000
PROFILE opcode Branch=1003
PROFILE opcode BranchZero=1
PROFILE opcode BranchNegative=1000
PROFILE opcode BranchPositive=8009
PROFILE opcode CheckWidth=2000
PROFILE opcode AdjustStack=2
PROFILE opcode LoadStack=17007
PROFILE opcode StoreStack=8008
PROFILE opcode SystemCall=5005
PROFILE sys 2=1
PROFILE sys 13=5004
PROFILE selector 1459=1
PROFILE selector 1460=1000
PROFILE selector 1462=2000
PROFILE selector 1463=1001
PROFILE selector 2199=1001
PROFILE selector 2202=1
PROFILE memory fetch=65062 guestRead=0 guestWrite=0 stackRead=17007 stackWrite=8008 monitorRead=75003 monitorWrite=200136 totalRead=157072 totalWrite=208144
PROFILE memorySubset initialized=66066 copied=64000 reclaimed=66066
PROFILE routing extractTrits=0 insertTrits=0 packTrits=27027 unpackTrits=162081
PROFILE allocator init=1 allocate=1001 size=5002 retain=0 release=1001 diagnostics=2002 snapshot=0 validate=0
HEAP live=0 pinned=0 peak=132 allocations=1001 reclaimed=1001 largestFree=3927
HALT result=1000 steps=65062
'''
HOST = f'''BENCHMARK runtime=.NET 10.0.15 arch=Arm64 os=macOS 26.4.1 serverGC=False stopwatchHz=1000000000
BENCHMARK warmups=2 trials=2 steps=65062 stop=Halted result=1000 exit= outputChars=5 outputSha256={suite.digest(OUTPUT)}
BENCHMARK trial=1 profile=False ticks=10000000 ms=10 allocatedBytes=100 gen0=0 gen1=0 gen2=0
BENCHMARK trial=2 profile=False ticks=12000000 ms=12 allocatedBytes=102 gen0=1 gen1=0 gen2=0
BENCHMARK summary profile=False medianMs=11 p95Ms=12 medianAllocatedBytes=101 stepsPerSecond={65062*1000/11}
HEAP live=0 pinned=0 peak=132 allocations=1001 reclaimed=1001 largestFree=3927
BENCHMARK equivalence=PASSED
'''


class SuiteTests(unittest.TestCase):
    def setUp(self):
        self.p = suite.profile_report(PROFILE, OUTPUT, 1000)

    def test_real_profile(self):
        self.assertEqual(self.p['memory']['totalRead'], 157072)
        self.assertEqual(self.p['subsets']['copied'], 64000)
        self.assertEqual(self.p['groups']['selector']['1460'], 1000)

    def test_invalid_profile(self):
        for old, new in [('totalRead=157072','totalRead=157073'), ('live=0','live=1'), ('steps=65062','steps=65063'), ('packTrits=27027','packTrits=0')]:
            with self.subTest(old=old), self.assertRaises(ValueError):
                suite.profile_report(PROFILE.replace(old,new),OUTPUT,1000)

    def test_host_and_drift(self):
        h = suite.host_report(HOST,self.p,2,2,False)
        self.assertEqual(h['summaries']['false']['medianMs'],11)
        self.assertTrue(h['summaries']['false']['driftWarning'])

    def test_invalid_host(self):
        for old,new in [('equivalence=PASSED','equivalence=FAILED'),('trial=2','trial=1'),('result=1000','result=99'),('medianMs=11','medianMs=10'),(suite.digest(OUTPUT),'BAD')]:
            with self.subTest(old=old), self.assertRaises(ValueError):
                suite.host_report(HOST.replace(old,new),self.p,2,2,False)

    def test_reports(self):
        h = suite.host_report(HOST,self.p,2,2,False)
        row = dict(workload='buffer-copy-stress',mode='paired',tiered='enabled',codeWords=266,stackWords=14,imageSha256='test',profile=self.p,host=h)
        with tempfile.TemporaryDirectory() as d:
            out=Path(d)
            suite.reports(out,[row,dict(row,mode='compact-buffer')])
            self.assertIn('365216',(out/'summary.csv').read_text())
            self.assertIn('1.000x',(out/'report.md').read_text())
            self.assertEqual(len((out/'trials.csv').read_text().splitlines()),5)


if __name__ == '__main__':
    unittest.main()
