import json
import tempfile
import unittest
from pathlib import Path
from compare import summarize
from measure import verify_values, python_tokens, strip
from suite import ROOT, RUST, cases, matches, read_csv, verified

BASE = ROOT/'results/lb2a'


class Regression(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.items = verified(BASE)
        cls.rows = read_csv(BASE/'source-metrics.csv')

    def test_complete(self):
        self.assertEqual(len(self.items),188)
        self.assertEqual(len(self.rows),376)
        verify_values(self.items,self.rows)
        summary = list(summarize(self.rows))
        self.assertEqual(len(summary),24)
        saved = read_csv(BASE/'summary.csv')
        self.assertEqual([{k:str(v) for k,v in r.items()} for r in summary], saved)
        for a,b in zip([r for r in summary if r['comparator']=='Rust'],read_csv(RUST/'summary.csv')):
            self.assertAlmostEqual(a['lesson_balanced_ratio'],float(b['lesson_balanced_ratio']))

    def test_tampered_metrics(self):
        for field,value in [('sha256','wrong'),('tokens',0),('case_id','missing'),('view','other')]:
            with self.subTest(field=field),self.assertRaises(ValueError):
                verify_values(self.items,[dict(self.rows[0],**{field:value}),*self.rows[1:]])

    def test_incomplete_or_duplicate(self):
        for rows in (self.rows[:-1],self.rows[1:]+[self.rows[1]]):
            with self.assertRaises(ValueError):
                verify_values(self.items,rows)

    def test_wrong_output_even_if_marked_pass(self):
        with tempfile.TemporaryDirectory() as tmp:
            report = json.loads((BASE/'verification.json').read_text())
            report['runs'][0]['stdout'] = 'wrong'
            (Path(tmp)/'verification.json').write_text(json.dumps(report))
            with self.assertRaises(ValueError):
                verified(Path(tmp))

    def test_overflow_not_arbitrary_failure(self):
        case = next(c for c in cases() if c['id']=='lazy/3')
        for lang in ('cpp','triad','rust','python'):
            self.assertFalse(matches(case,lang,1,'','other error'))
        self.assertTrue(matches(case,'rust',1,'','Overflow\n'))
        self.assertFalse(matches(case,'rust',0,'','Overflow\n'))

    def test_lexical_counts(self):
        self.assertEqual(python_tokens('print("😀")\n'),4)
        self.assertEqual(strip('from math import pi\nprint(pi)\n'),'print(pi)\n')
        self.assertEqual(strip('use std::cmp;\nfn main() {}'),'fn main() {}')

    def test_preserve_whitespace(self):
        case = next(c for c in cases() if c['id']=='strings/4')
        self.assertTrue(matches(case,'python',0,'😀\n',''))
        self.assertFalse(matches(case,'python',0,'😀 \n',''))
