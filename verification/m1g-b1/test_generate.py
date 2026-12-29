import unittest
from collections import Counter
from generate import *

class OracleTests(unittest.TestCase):
    def test_balanced_roundtrip(self):
        for i in range(-1000,1001):
            self.assertEqual(i,number(balanced(i,27)))
        self.assertEqual(MAX,number("+"*27))
        self.assertEqual(-MAX,number("-"*27))

    def test_reference_edges(self):
        self.assertEqual(-2,trunc_div(-7,3))
        self.assertEqual(-2,trunc_div(7,-3))
        r = [MAX,1,0,0,0,0,0,0,0]
        self.assertEqual("ArithmeticOverflow",evaluate(r,4,0,0,1,0,0,1,-1))
        self.assertEqual(MAX,r[0])
        self.assertEqual("DivideByZero",evaluate(r,9,0,0,2,0,0,1,-1))
        self.assertEqual("Success",evaluate(r,13,2,0,0,0,26,1,-1))
        self.assertEqual(1,r[2])

    def test_distribution(self):
        cases = list(rows())
        self.assertEqual(1608,len(cases))
        counts = Counter(r[3] for r in cases)
        for status in ["Success","ArithmeticOverflow","DivideByZero","InvalidEncoding"]:
            self.assertGreater(counts[status],0)
        self.assertTrue(all(len(r[2])==27 for r in cases))
