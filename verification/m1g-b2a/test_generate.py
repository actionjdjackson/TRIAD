import unittest
from collections import Counter
from generate import *

class OracleTests(unittest.TestCase):
    def test_encoding_and_boundaries(self):
        for f in FORMATS:
            self.assertEqual((0,f.emin),f.decode(f.pack(0,f.emin)))
            self.assertIsNone(f.decode(0))
            self.assertIsNone(f.decode(f.pack(1,0)))
            self.assertEqual(POS,f.decode(f.round(POS,0)))
            self.assertEqual((f.h,f.emax),f.decode(f.pack(f.h,f.emax)))
            half=f.value(1)/2
            self.assertEqual(f.pack(0,f.emin),f.round(half,0))
            self.assertEqual(f.pack(0,f.emin),f.round(half,1))
            top=(f.value(f.last)+f.value(f.last+1))/2
            self.assertEqual(f.pack(f.h,f.emax),f.round(top,1))
            self.assertEqual(POS if f.last%2 else (f.h,f.emax),f.decode(f.round(top,0)))

    def test_operation_edge_rules(self):
        for i,f in enumerate(FORMATS):
            zero,tiny,one,negative,pos,minus,nan=values(f)
            self.assertEqual(("Success",nan),evaluate(i,4,0,zero,zero))
            self.assertEqual(("Success",pos),evaluate(i,4,0,one,zero))
            self.assertEqual(("Success",nan),evaluate(i,3,0,zero,pos))
            self.assertEqual(("Success",1),evaluate(i,6,7,nan,negative))
            self.assertEqual(("Success",1),evaluate(i,6,1,nan,nan))
            self.assertEqual(("InvalidFloatConversion",37),evaluate(i,9,0,pos,0))
            self.assertEqual(("InvalidFloatEncoding",37),evaluate(i,1,0,one,0))

    def test_distribution(self):
        cases=list(rows())
        self.assertEqual({0,1},{r[0] for r in cases})
        self.assertEqual(set(range(1,12)),{r[1] for r in cases})
        counts=Counter(r[5] for r in cases)
        self.assertEqual({"Success","ArithmeticOverflow","InvalidFloatEncoding","InvalidFloatConversion"},set(counts))
        self.assertTrue(all(abs(r[6])<=MAX for r in cases))
