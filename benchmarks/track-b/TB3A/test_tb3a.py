import collections
import itertools
import json
import sys
import unittest
import run_tb3a as tb


def raw(payload, **updates):
    r=dict(exit=0,stdout=json.dumps(payload)+'\n',stderr='');r.update(updates);return r


def expected(p):
    return dict(p['expected'],diagnostic=p['triad_diagnostic'])


class RuntimeProtocolTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.probes=tb.verify_inputs()
        cls.byid={p['id']:p for p in cls.probes}

    def test_inventory(self):
        self.assertEqual(collections.Counter((p['contract'],p['expected']['status']=='reject-input') for p in self.probes),
                         {('B01',False):81,('B01',True):4,('B02',False):54,('B02',True):4,('B03',False):27,('B03',True):8})
        self.assertEqual(collections.Counter(p['expected']['status'] for p in self.probes),{'ok':138,'overflow':24,'reject-input':16})

    def test_complete_admissible_domains(self):
        for mode,domain in [('add',(range(-4,5),range(-4,5))),('select',(range(-1,2),range(-4,5))),('trace',(range(-1,2),range(-4,5))),('std',(range(-1,2),range(-1,2))),('Consensus',(range(-1,2),range(-1,2))),('scope',(range(-1,2),range(-1,2)))]:
            actual=[tuple(p['arguments']) for p in self.probes if p['mode']==mode and p['expected']['status']!='reject-input']
            self.assertCountEqual(actual,list(itertools.product(*domain)))

    def test_exact_dynamic_boundary_mapping(self):
        invalid=[p for p in self.probes if p['expected']['status']=='reject-input']
        self.assertEqual([p['reference'] for p in invalid],[f'boundary-{i:02}' for i in range(1,17)])
        self.assertEqual([p['arguments'] for p in invalid if p['contract']=='B02'],[[2,0],[-2,0],[0,5],[0,-5]])
        self.assertTrue(all(p['expected']=={'status':'reject-input','stage':'construction','value':None,'trace':[]} for p in invalid))

    def test_all_expected_wire_records_accepted(self):
        # Synthetic transport fixtures only: not evidence of compiler execution.
        for p in self.probes:
            self.assertTrue(tb.evaluate(p,raw(expected(p)),'triad')[1],p['id'])

    def test_wrapping_arithmetic_not_accepted(self):
        p=next(p for p in self.probes if p['contract']=='B01' and p['expected']['status']=='overflow')
        self.assertFalse(tb.evaluate(p,raw(dict(status='ok',stage='execution',value=1,trace=[],diagnostic=None)),'triad')[1])

    def test_eager_trace_not_accepted(self):
        p=self.byid['trace-1-8']; data=expected(p);data['trace']=['negative','zero','positive']
        self.assertFalse(tb.evaluate(p,raw(data),'triad')[1])

    def test_missing_trace_on_selected_overflow_not_accepted(self):
        p=self.byid['trace-2-8'];data=expected(p);data['trace']=[]
        self.assertFalse(tb.evaluate(p,raw(data),'triad')[1])

    def test_algebra_not_restored(self):
        p=self.byid['scope-0-1'];data=expected(p);data['trace']=['-1','0','-1','0','0']
        self.assertFalse(tb.evaluate(p,raw(data),'triad')[1])

    def test_wrong_rejection_stage_or_executed_trace(self):
        p=self.byid['dynamic-07'];data=expected(p);data['stage']='execution'
        self.assertFalse(tb.evaluate(p,raw(data),'triad')[1]);data=expected(p);data['trace']=['zero']
        self.assertFalse(tb.evaluate(p,raw(data),'triad')[1])

    def test_crash_compile_failure_or_timeout_not_trap(self):
        p=self.byid['core-001']
        for exit in (1,2,-9,None):self.assertFalse(tb.evaluate(p,raw(expected(p),exit=exit),'triad')[1])
        self.assertFalse(tb.evaluate(p,raw(expected(p),stderr='unexpected failure'),'triad')[1])

    def test_strict_json_schema(self):
        p=self.byid['trace-1-8'];good=expected(p)
        for bad in (dict(good,value=False),dict(good,value=0.0),dict(good,trace='zero'),dict(good,extra=1),dict(good,diagnostic='unexpected')):
            self.assertFalse(tb.evaluate(p,raw(bad),'triad')[1])
        for text in ('',json.dumps(good),json.dumps(good)+'\nextra\n',json.dumps(good).replace('"value": 0','"value": 0, "value": 0')+'\n',json.dumps(good).replace('"value": 0','"value": NaN')+'\n'):
            self.assertFalse(tb.evaluate(p,raw(good,stdout=text),'triad')[1])

    def test_typed_failure_diagnostic(self):
        p=self.byid['dynamic-01'];data=expected(p);data['diagnostic']='unrelated failure'
        self.assertFalse(tb.evaluate(p,raw(data),'triad')[1]);data['diagnostic']=''
        self.assertFalse(tb.evaluate(p,raw(data),'python')[1])

    def test_real_subprocess_transport(self):
        # A tiny transport fixture for one known case, not a comparator.
        p=self.byid['trace-1-8']
        payload=expected(p)
        script='import json,sys; assert sys.argv[1:]==["B02","trace","0","4"]; print(json.dumps('+repr(payload)+'))'
        observed=tb.run_case(p,[sys.executable,'-c',script],'triad')
        self.assertTrue(observed['passed'],observed)


if __name__=='__main__':unittest.main()
