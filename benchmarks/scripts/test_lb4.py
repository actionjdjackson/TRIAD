import unittest

import lb4
from suite import cases, matches


class JuliaTests(unittest.TestCase):
    def test_inventory(self):
        items = lb4.items_for([c['id'] for c in cases()])
        self.assertEqual(len(items),47)
        self.assertEqual(len(set(i['sha256'] for i in items)),47)
        sources = list(lb4.sources(items))
        self.assertEqual(len(sources),94)
        self.assertEqual([a[0]['case_id'] for a,b in zip(sources[::2],sources[1::2]) if a[2]!=b[2]],
                         ['thirds/1','thirds/2','thirds/3'])

    def test_reject_mismatch(self):
        items = lb4.items_for(lb4.PILOT)
        with self.assertRaises(ValueError):
            lb4.validate(items,[])
        with self.assertRaises(ValueError):
            list(lb4.measurements(items,[]))
        with self.assertRaises(ValueError):
            lb4.validate(items,[dict(i,phase='run',exit=0,stdout='wrong',stderr='') for i in items])

    def test_overflow_and_unicode_contract(self):
        lookup = {c['id']:c for c in cases()}
        for key in ['width/3','lazy/3']:
            self.assertTrue(matches(lookup[key],'julia',1,'','Overflow\n'))
            self.assertFalse(matches(lookup[key],'julia',1,'','LoadError\n'))
        self.assertTrue(matches(lookup['strings/4'],'julia',0,'😀\n',''))
        self.assertFalse(matches(lookup['strings/4'],'julia',0,'B\n',''))
