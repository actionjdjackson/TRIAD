"""C4C design vectors. Pure geometry model, no VM calls or guest writes."""
import unittest

PAGE = 729
MAX = 387420486


def candidates(c):
    raw = (1,) if not c else (3 * c, 2 * c, c + (c + 1) // 2)
    return tuple(dict.fromkeys(min(n, MAX) for n in raw if min(n, MAX) > c))


def pages(start, end):
    return set(range(start // PAGE, (end + PAGE - 1) // PAGE))


def choose(limit, source, c, neighbors, resident, free, nonzero, length=None, fixed=False):
    """Intervals are half open. Return outcome, capacity, base and rejection sequence."""
    length = c if length is None else length
    if length < c:
        stores = {source // PAGE, (source + 3 + length) // PAGE}
        status = 'spare' if len(stores - resident) <= free else 'MemoryLimitExceeded'
        return status, c, source, ()
    if fixed:
        return 'IndexOutOfBounds', c, source, ()
    live = sorted([*neighbors, (source, source + 3 + c)])
    others = set().union(*(pages(a, b) for a, b in neighbors))
    rejected = []
    for capacity in candidates(c):
        d = 0
        for a, b in live:
            if d + capacity + 3 <= a:
                break
            d = b
        if d + capacity + 3 > limit:
            rejected.append('logical')
            continue
        writes = pages(d, d + 3) | {(d + 3 + i) // PAGE for i in nonzero}
        if len(writes - resident) > free:
            rejected.append('staging')
            continue
        after = (resident | writes) & (others | pages(d, d + 3 + capacity))
        after.add((d + 3 + length) // PAGE)
        if len(after) > len(resident) + free:
            rejected.append('append')
            continue
        return 'grow', capacity, d, tuple(rejected)
    return 'MemoryLimitExceeded', c, source, tuple(rejected)


class AdaptivePushDesign(unittest.TestCase):
    def test_order_rounding_clamp_and_exhaustion(self):
        self.assertEqual((1,), candidates(0))
        self.assertEqual((3, 2), candidates(1))
        self.assertEqual((15, 10, 8), candidates(5))
        self.assertEqual((MAX, 300000000), candidates(200000000))
        self.assertEqual((MAX,), candidates(MAX - 1))
        self.assertEqual((), candidates(MAX))

    def test_logical_limits(self):
        for limit, capacity, rejected in [(26, 15, 0), (21, 10, 1), (19, 8, 2)]:
            self.assertEqual(('grow', capacity, 8, ('logical',) * rejected),
                             choose(limit, 0, 5, [], {0}, 0, range(5)))
        self.assertEqual(('MemoryLimitExceeded', 5, 0, ('logical',) * 3),
                         choose(18, 0, 5, [], {0}, 0, range(5)))

    def test_split_header_and_empty_start(self):
        self.assertEqual(('grow', 1, 727, ()),
                         choose(1458, 724, 0, [(0, 724)], {0}, 1, []))
        self.assertEqual(('staging',), choose(1458, 724, 0, [(0, 724)], {0}, 0, [])[3])

    def test_smaller_candidate_changes_first_fit(self):
        # The larger candidate skips a 727-word gap and needs two cold pages.
        # Doubling fits in that gap and shares the source's first page.
        self.assertEqual(('grow', 724, 365, ('staging',)),
                         choose(2187, 0, 362, [(1092, 1094)], {0}, 1, range(362)))

    def test_source_cannot_fund_staging_but_can_fund_append(self):
        self.assertEqual(('staging',) * 3,
                         choose(3645, 0, 726, [], {0}, 0, range(726))[3])
        self.assertEqual(('grow', 2178, 729, ()),
                         choose(3645, 0, 726, [], {0}, 1, range(726)))

    def test_shared_source_cannot_fund_append_even_for_zero(self):
        self.assertEqual(('MemoryLimitExceeded', 726, 1, ('append',) * 3),
                         choose(3645, 1, 726, [(0, 1), (730, 1458)], {0, 1}, 1, []))

    def test_fixed_policy_and_missing_length_page(self):
        self.assertEqual('IndexOutOfBounds', choose(729, 0, 0, [], {0}, 0, [], fixed=True)[0])
        # A raw guest can leave a zero length word on a nonresident page.
        for free, outcome in [(0, 'MemoryLimitExceeded'), (1, 'spare')]:
            self.assertEqual(outcome, choose(1458, 728, 1, [], {1}, free, [],
                                             length=0, fixed=True)[0])

    def test_sparse_source_skips_implicit_zero_pages(self):
        self.assertEqual(('grow', 4374, 1461, ()),
                         choose(6561, 0, 1458, [], {0}, 1, []))
        self.assertEqual(('staging',) * 3,
                         choose(6561, 0, 1458, [], {0, 1, 2}, 1, range(1458))[3])


if __name__ == '__main__':
    unittest.main()
