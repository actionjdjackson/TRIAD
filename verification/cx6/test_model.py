"""Test candidate format, width-aware transactions and eager value oracle."""
import random
import unittest

from model import COMPLEX, COMPLEXP, FloatValue, HeapModel, Reject, base

TYPES = COMPLEX, COMPLEXP


def corpus(t):
    p, e = t.parameter
    z = FloatValue.zero(p, e)
    emin = z.exponent
    normal = FloatValue.finite(p, e, 3**(p - 1), 0)
    subnormal = FloatValue.finite(p, e, 1, emin)
    negative = FloatValue.finite(p, e, -(3**(p - 1)), 0)
    inf = FloatValue.infinity(p, e, 1)
    ninf = FloatValue.infinity(p, e, -1)
    nan = FloatValue.nan(p, e)
    return [(z, z), (normal, z), (z, negative), (normal, negative),
            (subnormal, ninf), (inf, nan), (nan, subnormal)]


class CandidateTests(unittest.TestCase):
    def reject_unchanged(self, heap, reason, action):
        before = heap.fingerprint()
        with self.assertRaises(Reject) as error:
            action()
        self.assertEqual(error.exception.reason, reason)
        self.assertEqual(heap.fingerprint(), before)
        heap.check_invariants()

    def reclaim(self, heap):
        for name in list(heap.names):
            heap.release(name)
        self.assertEqual(heap.live_words, 0)
        self.assertFalse(heap.resident_pages)
        self.assertEqual(heap.free_extents, [(0, heap.logical_words)])
        self.assertEqual(heap.metrics.allocated_words, heap.metrics.reclaimed_words)

    def test_registry_isolated(self):
        self.assertEqual(len(base.REGISTERED_SCALAR_TYPES), 32)
        for t in TYPES:
            self.assertNotIn(t.tag, base.TYPE_BY_PROTECTED_TAG)
            self.assertFalse(t.registered)

    def test_codec_and_storage_sentinel(self):
        for t in TYPES:
            for value in corpus(t):
                raw = t.encode(value)
                scalar = t.to_scalar_words(value)
                self.assertEqual(len(raw), 2)
                self.assertTrue(all(w != 0 for w in scalar))
                self.assertEqual(t.decode(raw), value)
                self.assertEqual(t.from_scalar_words(scalar), value)
                self.assertEqual(raw, tuple(0 if v.is_zero else w
                                           for v, w in zip(value, scalar)))
            with self.assertRaises(ValueError):
                t.from_scalar_words((0, t.to_scalar_words(t.zero())[1]))
            with self.assertRaises(ValueError):
                t.from_scalar_words((t.to_scalar_words(t.zero())[0], 0))

    def test_invalid_component_format_and_length(self):
        for t, other in ((COMPLEX, COMPLEXP), (COMPLEXP, COMPLEX)):
            for value in ((t.zero()[0], other.zero()[1]), (t.zero()[0],), (0, 0)):
                with self.assertRaises(ValueError):
                    t.encode(value)

    def test_layout_and_demand_zero(self):
        for t in TYPES:
            h = HeapModel(logical_words=256, page_words=9, physical_frames=5)
            h.create_array("a", t, [t.zero()] * 32, capacity=64, fixed=True)
            backing = h.allocations[h.backing_handle("a")]
            self.assertEqual(backing.size, 4 + 2 * 64)
            self.assertEqual(h.live_words, 6 + 2 * 64)
            self.assertEqual(h.cells[backing.start + 3], -t.tag)
            self.assertEqual(h.length_capacity("a"), (32, 64))
            self.assertFalse(any(backing.start + 4 <= a < backing.start + backing.size
                                 for a in h.cells))
            self.assertEqual(h.load_pair("a", 31, t.tag), t.to_scalar_words(t.zero()))
            self.assertEqual(len(h.resident_pages), 2)
            self.reclaim(h)

    def test_pair_validation_before_commit(self):
        for t in TYPES:
            h = HeapModel()
            h.create_array("a", t, [t.zero()])
            h.snapshot("s", "a")
            r, i = t.to_scalar_words(corpus(t)[3])
            for words in ((r, 0), (0, i), (r, base.WORD_MAX + 1)):
                self.reject_unchanged(h, "invalid_float_encoding",
                                      lambda: h.store_pair("a", 0, t.tag, words))
            self.reject_unchanged(h, "type_mismatch",
                                  lambda: h.store_pair("a", 0, 31, (r, i)))
            self.reject_unchanged(h, "bounds",
                                  lambda: h.store_pair("a", 1, t.tag, (r, 0)))
            h.store_pair("a", 0, t.tag, (r, i))
            self.assertEqual(h.load_pair("a", 0, t.tag), (r, i))
            self.assertEqual(h.read("s", 0), t.zero())
            self.reclaim(h)

    def test_two_cold_pages_atomic_even_for_explicit_zero(self):
        for t in TYPES:
            for value in (t.zero(), corpus(t)[3]):
                for page, index, capacity in ((9, 11, 21), (729, 1091, 1500)):
                    # Index 11 -> 26,27; index 1091 -> 2186,2187.
                    h = HeapModel(logical_words=4 + capacity * 2 + 20,
                                  page_words=page, physical_frames=3)
                    h.create_array("a", t, [t.zero()] * capacity)
                    start = h.allocations[h.backing_handle("a")].start + 4 + 2 * index
                    self.assertEqual(start % page, page - 1)
                    self.assertNotIn(start // page, h.resident_pages)
                    self.assertNotIn((start + 1) // page, h.resident_pages)
                    self.assertEqual(h.free_frames, 1)
                    words = t.to_scalar_words(value)
                    self.reject_unchanged(h, "physical_frame_exhaustion",
                                          lambda: h.store_pair("a", index, t.tag, words))
                    h.physical_frames += 1  # Test-only change to available resource.
                    h.store_pair("a", index, t.tag, words)
                    self.assertEqual(h.read("a", index), value)
                    self.assertEqual(h.free_frames, 0)
                    self.reclaim(h)

    def test_alias_snapshot_same_value_detach(self):
        for t in TYPES:
            h = HeapModel()
            v = corpus(t)[3]
            h.create_array("a", t, [v], capacity=3)
            h.alias("b", "a")
            h.snapshot("s", "a")
            self.assertEqual(h.backing_owner_count("a"), 2)
            old = h.backing_handle("s")
            h.store_pair("b", 0, t.tag, t.to_scalar_words(v))
            self.assertNotEqual(h.backing_handle("a"), old)
            self.assertEqual(h.backing_handle("a"), h.backing_handle("b"))
            self.assertEqual(h.backing_handle("s"), old)
            h.write("b", 0, t.zero())
            self.assertEqual(h.read("a", 0), t.zero())
            self.assertEqual(h.read("s", 0), v)
            self.reclaim(h)

    def test_cow_identifier_exhaustion(self):
        for t in TYPES:
            h = HeapModel(identifier_count=3)
            h.create_array("a", t, [t.zero()])
            h.snapshot("s", "a")
            words = t.to_scalar_words(corpus(t)[3])
            self.reject_unchanged(h, "identifier_exhaustion",
                                  lambda: h.store_pair("a", 0, t.tag, words))
            h.release("s")
            h.store_pair("a", 0, t.tag, words)
            self.reclaim(h)

    def test_bulk_self_append_pop_copy_slice_concat(self):
        for t in TYPES:
            h = HeapModel(logical_words=512, page_words=9, physical_frames=64)
            v = corpus(t)
            h.create_array("a", t, v[:3], capacity=4)
            h.snapshot("s", "a")
            h.push_many("a", "a", policy=-1)
            h.pop_many("a", "p", 2)
            h.slice("a", "q", 1, 3)
            h.concat("p", "q", "cat")
            h.copy("cat", "copy", deep=True)
            expected = v[:3] + v[:3]
            self.assertEqual(h.semantic_visible(), {
                "a": expected[:-2], "s": v[:3], "p": expected[-2:],
                "q": expected[1:4], "cat": expected[-2:] + expected[1:4],
                "copy": expected[-2:] + expected[1:4],
            })
            h.write("copy", 0, v[-1])
            self.assertNotEqual(h.read("copy", 0), h.read("cat", 0))
            self.reclaim(h)

    def test_fixed_and_mixed_type_rejections(self):
        h = HeapModel()
        h.create_array("a", COMPLEX, [COMPLEX.zero()], fixed=True)
        h.create_array("b", COMPLEXP, [COMPLEXP.zero()])
        self.reject_unchanged(h, "bounds", lambda: h.push_many("a", "a"))
        self.reject_unchanged(h, "type_mismatch", lambda: h.push_many("a", "b"))
        self.reject_unchanged(h, "type_mismatch", lambda: h.concat("a", "b", "c"))
        self.reclaim(h)

    def test_seeded_against_eager_oracle(self):
        rng = random.Random(20261227)
        accepted = rejected = initial_rejections = 0
        for run in range(500):
            t = TYPES[run % 2]
            v = corpus(t)
            h = HeapModel(logical_words=rng.randrange(35, 180),
                          page_words=rng.choice((3, 5, 9, 15)),
                          physical_frames=rng.randrange(4, 16),
                          identifier_count=rng.randrange(5, 22))
            original = [rng.choice(v) for _ in range(rng.randrange(1, 5))]
            before = h.fingerprint()
            try:
                h.create_array("a", t, original, capacity=len(original)+rng.randrange(4))
            except Reject:
                initial_rejections += 1
                self.assertEqual(h.fingerprint(), before)
                continue
            oracle = {"a": original.copy()}
            for step in range(12):
                name = rng.choice(list(oracle))
                values = oracle[name]
                dest = f"n{step}"
                op = rng.randrange(7)
                before = h.fingerprint()
                try:
                    if op == 0 and values:
                        index, value = rng.randrange(len(values)), rng.choice(v)
                        h.store_pair(name, index, t.tag, t.to_scalar_words(value))
                        values[index] = value
                    elif op == 1:
                        h.alias(dest, name)
                        oracle[dest] = values
                    elif op == 2:
                        h.snapshot(dest, name)
                        oracle[dest] = values.copy()
                    elif op == 3:
                        h.push_many(name, name, policy=-1)
                        values.extend(values.copy())
                    elif op == 4:
                        count = rng.randrange(len(values) + 1)
                        h.pop_many(name, dest, count)
                        oracle[dest] = values[-count:] if count else []
                        if count:
                            del values[-count:]
                    elif op == 5:
                        h.copy(name, dest)
                        oracle[dest] = values.copy()
                    else:
                        count = rng.randrange(len(values) + 1)
                        h.slice(name, dest, 0, count)
                        oracle[dest] = values[:count]
                    accepted += 1
                except Reject:
                    rejected += 1
                    self.assertEqual(h.fingerprint(), before)
                self.assertEqual(h.semantic_visible(), oracle)
                h.check_invariants()
            self.reclaim(h)
        self.assertGreater(accepted, 1000)
        self.assertGreater(rejected, 100)
        print(f"Seeded CX6A: {accepted} accepted, {rejected} rejected operations; "
              f"{initial_rejections} initial allocation rejections")


if __name__ == "__main__":
    unittest.main()
