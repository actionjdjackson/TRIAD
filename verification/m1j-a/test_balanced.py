import unittest

from balanced import digits, word


class BalancedFieldTests(unittest.TestCase):
    def test_all_short_residues(self):
        for width in range(1, 10):
            for raw in range(3**width):
                trits = digits(raw, width)
                self.assertTrue(set(trits) <= {-1, 0, 1})
                self.assertEqual(raw, sum(d * 3**i for i, d in enumerate(trits)) % 3**width)

    def test_boundaries_and_independent_carry(self):
        self.assertEqual(-1, word((3**27 - 1, 27)))
        self.assertEqual(3**12 - 1, word((3**12 - 1, 12), (1, 15)))
        self.assertEqual(3**27 // 2, word((3**27 // 2, 27)))
        self.assertEqual(-(3**27 // 2), word((3**27 // 2 + 1, 27)))
        for invalid in (-1, 3**27):
            with self.assertRaises(ValueError):
                word((invalid, 27))
        with self.assertRaises(ValueError):
            word((0, 26))

    def test_replay_matches_frozen_rows(self):
        from pathlib import Path
        from generate import vectors
        rows = list(vectors())
        self.assertEqual(len(rows), len({(r[0], *r[-(2 if r[0] == 'P' else 3):]) for r in rows}))
        self.assertEqual(Path(__file__).with_name('vectors.tsv').read_text(),
                         ''.join('\t'.join(map(str, row)) + '\n' for row in rows))
