import unittest

from run_experiment import count_static_spill_accesses


class ResearchMetricTests(unittest.TestCase):
    def test_counts_only_word_accesses_in_the_scalar_spill_region(self):
        assembly = """\
    lw x5, 0(sp)
    sw x6, 2028(sp)
    lw x7, 2032(sp)
    sw x8, 2048(sp)
    lw x9, 3(sp)
    lw x10, 4(x11)
"""
        self.assertEqual(
            {"staticLoads": 1, "staticStores": 1, "staticSlotsTouched": 2},
            count_static_spill_accesses(assembly),
        )


if __name__ == "__main__":
    unittest.main()
