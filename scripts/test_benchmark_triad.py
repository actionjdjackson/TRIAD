"""Standard-library tests of the Phase 3E.7D report contract."""
import importlib.util
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import json
import csv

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


# Recorded Phase 4D.3 buffer-copy totals and operation ALU rows.
METADATA = """ALLOCATOR kind=packed
METADATA globalReads=43040 globalWrites=13033 descriptorReads=72030 descriptorWrites=23796 totalReads=115070 totalWrites=36829 shiftReads=0 shiftWrites=0 clearedWords=3003 initializationWrites=11804 activeWords=19 peakActiveWords=25 reservedWords=11797
METADATA algorithm firstFitIterations=2001 handleLookupIterations=10003 liveWordIterations=0 liveSpanIterations=0 diagnosticIterations=4002 snapshotIterations=0 validationIterations=0 generationComparisons=6003 splits=1001 mergeLeft=0 mergeRight=1001 referenceUpdates=0 shiftedDescriptors=0
METADATA alu descriptorEncodes=3004 descriptorDecodes=24010 descriptorValidations=27014 wordValidations=72030 fieldExtractions=192080 extractedTrits=1944810 fieldInsertions=18024 insertedTrits=150200 limbEncodes=31041 encodedTrits=523707 limbDecodes=187100 decodedTrits=2818672 referenceArithmetic=0 generationArithmetic=1001 counterArithmetic=3003
"""
for name, calls, reads, writes, enc, dec in [
    ('initialize',1,0,11804,1,0), ('allocate',1001,13010,13013,2002,2001),
    ('size',5002,44014,0,0,13004), ('retain',0,0,0,0,0),
    ('release',1001,22016,12012,1001,5003), ('liveword',0,0,0,0,0),
    ('livespan',0,0,0,0,0), ('diagnostics',2002,36030,0,0,4002),
    ('snapshot',0,0,0,0,0), ('validate',0,0,0,0,0)]:
    METADATA += f'METADATA operation {name} calls={calls} reads={reads} writes={writes}\n'
    measured = {
        'initialize': [1,0,1,0,0,0,6,50,10,184,0,0,0,0,0],
        'allocate': [2002,2001,4003,6003,16008,162081,12012,100100,19019,313313,19013,313237,0,1001,1001],
        'size': [0,13004,13004,39012,104032,1053324,0,0,0,0,83026,1123358,0,0,0],
        'release': [1001,5003,6004,15009,40024,405243,6006,50050,12012,210210,37025,541389,0,0,2002],
        'diagnostics': [0,4002,4002,12006,32016,324162,0,0,0,0,48036,840688,0,0,0],
    }
    work = dict(zip(suite.ALU_KEYS, measured.get(name,[0]*15)))
    METADATA += f'METADATA aluOperation {name} ' + ' '.join(f'{k}={v}' for k,v in work.items()) + '\n'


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

    def test_metadata_capture(self):
        p = suite.profile_report(PROFILE+METADATA,OUTPUT,1000,'packed')
        m = p['metadata']
        self.assertEqual(m['memory']['totalReads'],115070)
        self.assertEqual(m['algorithm']['handleLookupIterations'],10003)
        self.assertEqual(m['alu']['extractedTrits'],1944810)
        self.assertEqual(m['operations']['size']['reads'],44014)
        self.assertEqual(m['aluOperations']['size']['descriptorDecodes'],13004)
        self.assertIsNone(self.p['metadata'])
        suite.host_report(HOST+'ALLOCATOR kind=packed\n',p,2,2,False,'packed')

    def test_metadata_contract_rejections(self):
        for bad in [METADATA.replace('ALLOCATOR kind=packed',''),
                    METADATA.replace('descriptorDecodes=24010','descriptorDecodes=-1'),
                    METADATA.replace('METADATA operation size ','METADATA operation bogus '),
                    METADATA+'METADATA operation size calls=0 reads=0 writes=0\n',
                    METADATA.replace('fieldExtractions=192080','fieldExtractions=192080 extra=0')]:
            with self.subTest(bad=bad[:80]), self.assertRaises(ValueError):
                suite.profile_report(PROFILE+bad,OUTPUT,1000,'packed')
        with self.assertRaises(ValueError):
            suite.profile_report(PROFILE+METADATA,OUTPUT,1000)
        with self.assertRaises(ValueError):
            suite.host_report(HOST,self.p,2,2,False,'packed')

    def test_reconciliation(self):
        p = suite.profile_report(PROFILE+METADATA,OUTPUT,1000,'packed')
        self.assertEqual(suite.verify_metadata(p),'passed')
        self.assertEqual(suite.verify_metadata(self.p),'unmeasured')
        suite.verify_pair(self.p,p)
        for old,new in [('totalReads=115070','totalReads=115071'),
                        ('reads=44014','reads=44015'), ('shiftedDescriptors=0','shiftedDescriptors=1'),
                        ('clearedWords=3003','clearedWords=3000'), ('peakActiveWords=25','peakActiveWords=24'),
                        ('calls=5002','calls=5003'), ('splits=1001','splits=1002'),
                        ('extractedTrits=1053324','extractedTrits=1053325')]:
            with self.subTest(old=old), self.assertRaises(ValueError):
                suite.verify_metadata(suite.profile_report(PROFILE+METADATA.replace(old,new),OUTPUT,1000,'packed'))
        for key in ('counters','memory','subsets','routing','allocator','heap','groups','result','outputSha256','steps'):
            with self.subTest(key=key), self.assertRaisesRegex(ValueError,key):
                suite.verify_pair(self.p,dict(p,**{key:None}))

    def test_matrix_and_artifacts(self):
        calls = []
        def fake_command(args, root, logbase, env=None):
            args = list(map(str,args)); calls.append((args,logbase.name))
            if 'compile' in args:
                Path(args[args.index('-o')+1]).write_bytes(b'image')
                return b'', 'Compiled 266 words; 14 stack words.'
            if 'run' in args:
                return OUTPUT, PROFILE+(METADATA if '--packed-allocator' in args else '')
            if 'benchmark' in args:
                return b'', HOST+('ALLOCATOR kind=packed\n' if '--packed-allocator' in args else '')
            return b'SDK', ''
        with tempfile.TemporaryDirectory() as d, patch.object(suite,'command',side_effect=fake_command):
            out = Path(d)/'experiment'
            self.assertEqual(suite.main(['--workload','buffer-copy-stress','--mode','compact-buffer','--tiered','both','--warmup','2','--trials','2','--output',str(out)]),0)
            self.assertEqual(sum('compile' in a for a,_ in calls),1)
            self.assertEqual(sum('run' in a for a,_ in calls),2)
            self.assertEqual(sum('benchmark' in a for a,_ in calls),4)
            self.assertEqual(len({n for _,n in calls}),len(calls))
            results = json.loads((out/'results.json').read_text())
            self.assertEqual(len(results),4)
            self.assertEqual(len({r['imageSha256'] for r in results}),1)
            with (out/'summary.csv').open() as f: rows=list(csv.DictReader(f))
            self.assertEqual([r['metadataTransfers'] for r in rows],['','','151899','151899'])
            self.assertEqual([r['combinedTransfers'] for r in rows],['','','517115','517115'])
            with (out/'metadata-operations.csv').open() as f: ops=list(csv.DictReader(f))
            self.assertEqual(len(ops),20)
            self.assertEqual({r['allocator'] for r in ops},{'packed'})
            self.assertTrue(json.loads((out/'status.json').read_text())['complete'])
            v=json.loads((out/'verification.json').read_text())
            self.assertTrue(v['complete'])
            self.assertEqual([r['status'] for r in v['metadata']],['unmeasured','passed'])
            self.assertEqual([r['status'] for r in v['pairs']],['passed'])
            bad=Path(d)/'bad'
            def corrupt(args, root, logbase, env=None):
                output, log=fake_command(args,root,logbase,env)
                if 'run' in args and '--packed-allocator' in args:
                    log=log.replace('reads=44014','reads=44015')
                return output,log
            with patch.object(suite,'command',side_effect=corrupt):
                self.assertEqual(suite.main(['--workload','buffer-copy-stress','--mode','compact-buffer','--warmup','2','--trials','2','--output',str(bad)]),1)
            v=json.loads((bad/'verification.json').read_text())
            self.assertFalse(v['complete'])
            self.assertEqual(v['metadata'][-1]['status'],'failed')
            self.assertFalse(json.loads((bad/'status.json').read_text())['complete'])


if __name__ == '__main__':
    unittest.main()
