import itertools
import random
import unittest

from model import (
    BOOL,
    CHAR,
    FLOAT_18_9,
    FLOAT_21_6,
    INTEGER_TYPES,
    OPAQUE_2,
    OPAQUE_3,
    STRING,
    TRIT,
    FloatValue,
    HeapModel,
    Reject,
    WORD_MAX,
    _float_bounds,
    _pack_utf9t,
    _unpack_utf9t,
    pack_handle,
    unpack_handle,
    run_randomized_scenarios,
)
from growth_analysis import compare_default_workloads, simulate_growth


class ElementCodecTests(unittest.TestCase):
    def test_registered_integer_boundaries_round_trip(self):
        for element_type in INTEGER_TYPES:
            maximum = (3 ** int(element_type.parameter) - 1) // 2
            for value in (-maximum, -1, 0, 1, maximum):
                with self.subTest(type=element_type.name, value=value):
                    heap = HeapModel()
                    heap.create_array("a", element_type, [value])
                    self.assertEqual(value, heap.read("a", 0))
                    heap.check_invariants()

    def test_synthetic_multiword_values_survive_copy_and_cow(self):
        heap = HeapModel()
        values = [(1, -2, 3), (-4, 5, -6)]
        heap.create_array("a", OPAQUE_3, values, capacity=4)
        heap.snapshot("saved", "a")
        heap.write("a", 0, (7, 8, 9))
        heap.copy("saved", "copy")
        self.assertEqual(values, [heap.read("saved", i) for i in range(2)])
        self.assertEqual(values, [heap.read("copy", i) for i in range(2)])
        self.assertEqual((7, 8, 9), heap.read("a", 0))
        heap.concat("a", "saved", "joined")
        self.assertEqual(
                    [(7, 8, 9), (-4, 5, -6), (1, -2, 3), (-4, 5, -6)],
                    [heap.read("joined", i) for i in range(4)],
        )
        heap.check_invariants()

    def test_boolean_trit_and_ti1_domains_are_distinct(self):
        self.assertNotEqual(INTEGER_TYPES[0], TRIT)
        heap = HeapModel()
        heap.create_array("bools", BOOL, [False, True])
        heap.create_array("trits", TRIT, [-1, 0, 1])
        heap.create_array("ti1", INTEGER_TYPES[0], [-1, 0, 1])
        self.assertEqual([False, True], [heap.read("bools", i) for i in range(2)])
        self.assertEqual([-1, 0, 1], [heap.read("trits", i) for i in range(3)])
        self.assertEqual([-1, 0, 1], [heap.read("ti1", i) for i in range(3)])
        for element_type, value in ((BOOL, 1), (TRIT, True),
                                    (INTEGER_TYPES[0], 2)):
            with self.subTest(type=element_type.name, value=value):
                with self.assertRaises(ValueError):
                    element_type.validate(value)

    def test_character_scalar_validation_and_zero_sentinel(self):
        values = ("\0", "A", "世", "😀")
        heap = HeapModel()
        heap.create_array("chars", CHAR, values, capacity=6)
        self.assertEqual(list(values), [heap.read("chars", i) for i in range(4)])
        for value in ("\ud800", "\udfff", "ab", ""):
            with self.subTest(value=repr(value)):
                with self.assertRaises(ValueError):
                    CHAR.validate(value)
        _, backing, _, _ = heap._resolve_identity("chars")
        first_payload = heap._address(backing, 4)
        self.assertNotIn(first_payload, heap.cells)

    def test_float_extrema_subnormals_and_specials_round_trip_exactly(self):
        for element_type in (FLOAT_18_9, FLOAT_21_6):
            precision, exponent_width = element_type.parameter
            maximum, minimum_normal, emin, emax = _float_bounds(
                precision, exponent_width)
            values = (
                FloatValue.zero(precision, exponent_width),
                FloatValue.finite(precision, exponent_width, 1, emin),
                FloatValue.finite(precision, exponent_width, -1, emin),
                FloatValue.finite(precision, exponent_width, minimum_normal, emin),
                FloatValue.finite(precision, exponent_width, -minimum_normal, emin),
                FloatValue.finite(precision, exponent_width, maximum, emax),
                FloatValue.finite(precision, exponent_width, -maximum, emax),
                FloatValue.infinity(precision, exponent_width, 1),
                FloatValue.infinity(precision, exponent_width, -1),
                FloatValue.nan(precision, exponent_width),
            )
            with self.subTest(type=element_type.name):
                heap = HeapModel()
                heap.create_array("a", element_type, values)
                self.assertEqual(list(values),
                                 [heap.read("a", i) for i in range(len(values))])
                self.assertEqual(0, heap._read(
                    heap._address(heap.backing_handle("a"), 4)))

    def test_invalid_f27_fields_are_rejected(self):
        precision, exponent_width = (18, 9)
        maximum, minimum_normal, emin, emax = _float_bounds(precision, exponent_width)
        invalid = (
            FloatValue(precision, exponent_width, "finite", 0, emin + 1),
            FloatValue(precision, exponent_width, "finite", maximum + 1, emin),
            FloatValue(precision, exponent_width, "finite", 1, emin + 1),
            FloatValue(precision, exponent_width, "positive_infinity", maximum - 1, emax + 1),
            FloatValue(precision, exponent_width, "nan", 1, emax + 1),
        )
        self.assertGreater(minimum_normal, 1)
        for value in invalid:
            with self.subTest(value=value):
                with self.assertRaises(ValueError):
                    FLOAT_18_9.validate(value)

    def test_synthetic_multiword_types_are_opaque_and_unregistered(self):
        self.assertFalse(OPAQUE_2.registered)
        self.assertFalse(OPAQUE_3.registered)
        self.assertIsNone(OPAQUE_2.tag)
        self.assertIsNone(OPAQUE_3.tag)
        for element_type in (OPAQUE_2, OPAQUE_3):
            value = tuple(range(1, element_type.width_words + 1))
            heap = HeapModel()
            heap.create_array("a", element_type, [value], capacity=3)
            backing = heap.backing_handle("a")
            allocation = heap.allocations[backing]
            self.assertEqual(
                4 + 3 * element_type.width_words, allocation.size)
            self.assertEqual(value, heap.read("a", 0))
            heap.check_invariants()

    def test_utf9t_words_round_trip_from_exact_words(self):
        values = ("A", "世", "😀", "A😀世界", "\0")
        for value in values:
            units = sum(1 if ord(char) < 6561 else 2 for char in value)
            with self.subTest(value=value):
                self.assertEqual(
                    value,
                    _unpack_utf9t(_pack_utf9t(value), units, len(value)))

    def test_packed_handle_words_round_trip_and_are_architectural_integers(self):
        from model import Handle, HANDLE_IDENTIFIER_COUNT, HANDLE_MAX_GENERATION

        for handle in (
            Handle(0, 1),
            Handle(HANDLE_IDENTIFIER_COUNT - 1, 1),
            Handle(0, HANDLE_MAX_GENERATION),
            Handle(HANDLE_IDENTIFIER_COUNT - 1, HANDLE_MAX_GENERATION),
        ):
            with self.subTest(handle=handle):
                word = pack_handle(handle)
                self.assertIs(type(word), int)
                self.assertEqual(handle, unpack_handle(word))
        with self.assertRaises(ValueError):
            unpack_handle(0)

    def test_string_payload_and_padding_are_read_from_protected_words(self):
        heap = HeapModel()
        handle = heap.new_string("A")
        self.assertEqual("A", heap._string_text(handle))
        allocation = heap.allocations[handle]
        heap._write(allocation.start + 4, 19683 ** 2)
        with self.assertRaises(Reject) as rejected:
            heap._validate_string(handle)
        self.assertEqual("invalid_encoding", rejected.exception.reason)


class IdentityAndBulkOperationTests(unittest.TestCase):
    def test_identity_alias_and_snapshot_detachment(self):
        heap = HeapModel()
        heap.create_array("source", INTEGER_TYPES[3], [3, 5], capacity=4)
        heap.alias("alias", "source")
        heap.snapshot("snapshot", "source")
        original_identity = heap.array_identity("source")
        original_backing = heap.backing_handle("source")
        self.assertEqual(original_identity, heap.array_identity("alias"))
        self.assertNotEqual(original_identity, heap.array_identity("snapshot"))
        self.assertEqual(2, heap.identity_refcount("source"))
        self.assertEqual(2, heap.backing_owner_count("source"))
        heap.write("source", 0, 3)
        self.assertNotEqual(original_backing, heap.backing_handle("source"))
        self.assertEqual(1, heap.metrics.cow_detachments)
        self.assertEqual(3, heap.read("alias", 0))
        self.assertEqual(3, heap.read("snapshot", 0))
        heap.write("alias", 1, 7)
        self.assertEqual(7, heap.read("source", 1))
        self.assertEqual(5, heap.read("snapshot", 1))
        self.assertEqual(1, heap.metrics.cow_detachments)
        heap.check_invariants()

    def test_primitive_arrays_do_not_own_managed_string_children(self):
        heap = HeapModel()
        heap.create_array("a", INTEGER_TYPES[8], [5, -7])
        heap.alias("alias", "a")
        heap.snapshot("saved", "a")
        heap.write("a", 0, 9)
        self.assertFalse(any(allocation.kind == "string"
                             for allocation in heap.allocations.values()))
        self.assertEqual(0, sum(
            heap._string_refcount(handle)
            for handle, allocation in heap.allocations.items()
            if allocation.kind == "string"
        ))
        self.assertEqual(9, heap.read("alias", 0))
        self.assertEqual(5, heap.read("saved", 0))
        heap.check_invariants()

    def test_exclusive_write_and_repeated_shared_writes(self):
        heap = HeapModel()
        heap.create_array("a", INTEGER_TYPES[2], [1, 2], capacity=3)
        backing = heap.backing_handle("a")
        heap.write("a", 0, 4)
        self.assertEqual(backing, heap.backing_handle("a"))
        self.assertEqual(1, heap.metrics.inplace_mutations)
        heap.snapshot("snap", "a")
        heap.write("a", 0, 4)
        detached = heap.backing_handle("a")
        heap.write("a", 1, 8)
        self.assertEqual(detached, heap.backing_handle("a"))
        self.assertEqual(1, heap.metrics.cow_detachments)
        self.assertEqual(4, heap.read("snap", 0))
        self.assertEqual(2, heap.read("snap", 1))

    def test_fixed_dynamic_and_zero_capacity_arrays(self):
        heap = HeapModel()
        heap.create_array("fixed", INTEGER_TYPES[1], [0, 1], capacity=2, fixed=True)
        heap.create_array("dynamic", INTEGER_TYPES[1], [], capacity=0)
        heap.create_array("incoming", INTEGER_TYPES[1], [1])
        heap.push_many("fixed", "dynamic", policy=2)
        self.assertEqual((2, 2), heap.length_capacity("fixed"))
        heap.pop_many("dynamic", "empty-tail", 0)
        self.assertEqual((0, 0), heap.length_capacity("empty-tail"))
        self.assertNotEqual(heap.array_identity("dynamic"),
                            heap.array_identity("empty-tail"))
        with self.assertRaises(Reject) as fixed:
            heap.push_many("fixed", "incoming", policy=2)
        self.assertEqual("bounds", fixed.exception.reason)
        self.assertEqual((0, 0), heap.length_capacity("dynamic"))
        heap.create_array("empty", INTEGER_TYPES[1], [], capacity=3)
        self.assertEqual((0, 3), heap.length_capacity("empty"))
        heap.write("fixed", 0, -1)
        self.assertEqual(-1, heap.read("fixed", 0))

    def test_bulk_push_pop_slice_concat_and_self_append(self):
        heap = HeapModel()
        heap.create_array("a", INTEGER_TYPES[2], [1, -2, 0], capacity=5)
        heap.create_array("b", INTEGER_TYPES[2], [2, 1], capacity=2)
        heap.push_many("a", "b", policy=2)
        self.assertEqual([1, -2, 0, 2, 1],
                         [heap.read("a", i) for i in range(5)])
        heap.push_many("a", "a", policy=2)
        self.assertEqual([1, -2, 0, 2, 1, 1, -2, 0, 2, 1],
                         [heap.read("a", i) for i in range(10)])
        heap.pop_many("a", "tail", 3)
        self.assertEqual([0, 2, 1],
                         [heap.read("tail", i) for i in range(3)])
        heap.slice("a", "middle", 1, 3)
        self.assertEqual([-2, 0, 2],
                         [heap.read("middle", i) for i in range(3)])
        self.assertEqual((3, 3), heap.length_capacity("middle"))
        heap.concat("middle", "tail", "joined")
        self.assertEqual([-2, 0, 2, 0, 2, 1],
                         [heap.read("joined", i) for i in range(6)])
        self.assertEqual((6, 6), heap.length_capacity("joined"))
        self.assertNotEqual(heap.array_identity("middle"),
                            heap.array_identity("joined"))
        heap.concat("tail", "tail", "self-concat")
        self.assertEqual([0, 2, 1, 0, 2, 1],
                         [heap.read("self-concat", i) for i in range(6)])
        heap.snapshot("shared", "tail")
        heap.push_many("tail", "shared", policy=2)
        self.assertEqual([0, 2, 1, 0, 2, 1],
                         [heap.read("tail", i) for i in range(6)])
        self.assertEqual([0, 2, 1],
                         [heap.read("shared", i) for i in range(3)])
        heap.check_invariants()

    def test_string_slice_and_concat_share_children_in_fresh_exact_capacity(self):
        heap = HeapModel()
        first = heap.new_string("first")
        second = heap.new_string("second")
        heap.create_array("a", STRING, [first, second], capacity=5)
        heap.create_array("b", STRING, [second], capacity=3)
        heap.slice("a", "part", 0, 2)
        heap.concat("a", "b", "joined")
        self.assertEqual((2, 2), heap.length_capacity("part"))
        self.assertEqual((3, 3), heap.length_capacity("joined"))
        self.assertEqual(first, heap.read("part", 0))
        self.assertEqual(second, heap.read("joined", 2))
        self.assertEqual(4, heap._string_refcount(first))
        self.assertEqual(6, heap._string_refcount(second))
        heap.check_invariants()

    def test_snapshot_mutation_and_pop_preserve_other_snapshot(self):
        heap = HeapModel()
        heap.create_array("a", TRIT, [-1, 0, 1], capacity=4)
        heap.snapshot("saved", "a")
        heap.pop_many("a", "tail", 2)
        self.assertEqual([-1], [heap.read("a", 0)])
        self.assertEqual([0, 1], [heap.read("tail", i) for i in range(2)])
        self.assertEqual([-1, 0, 1], [heap.read("saved", i) for i in range(3)])
        self.assertNotEqual(heap.array_identity("tail"), heap.array_identity("a"))

    def test_invalid_handles_ranges_and_type_mismatch_are_rejected(self):
        heap = HeapModel()
        heap.create_array("ints", INTEGER_TYPES[2], [1])
        heap.create_array("bools", BOOL, [True])
        for call, reason in (
            (lambda: heap.read("ints", -1), "bounds"),
            (lambda: heap.read("ints", 1), "bounds"),
            (lambda: heap.slice("ints", "bad", 1, 1), "invalid_range"),
            (lambda: heap.slice("ints", "negative", -1, 0), "invalid_range"),
            (lambda: heap.slice("ints", "too-wide", WORD_MAX + 1, 0),
             "invalid_range"),
            (lambda: heap.concat("ints", "bools", "mixed"), "type_mismatch"),
            (lambda: heap.alias("alias", "missing"), "invalid_handle"),
            (lambda: heap.push_many("ints", "ints", policy=True), "invalid_policy"),
        ):
            with self.subTest(reason=reason):
                before = heap.fingerprint()
                with self.assertRaises(Reject) as rejected:
                    call()
                self.assertEqual(reason, rejected.exception.reason)
                self.assertEqual(before, heap.fingerprint())

    def test_typed_descriptor_tag_is_authoritative(self):
        heap = HeapModel()
        heap.create_array("bools", BOOL, [True])
        backing = heap.backing_handle("bools")
        heap._write(heap._address(backing, 3), FLOAT_18_9.tag)
        with self.assertRaises(Reject) as rejected:
            heap.read("bools", 0)
        self.assertEqual("type_mismatch", rejected.exception.reason)

    def test_reused_identifiers_require_current_generation(self):
        heap = HeapModel()
        heap.create_array("old", INTEGER_TYPES[2], [1])
        old_identity = heap.array_identity("old")
        old_backing = heap.backing_handle("old")
        heap.release("old")
        heap.create_array("new", INTEGER_TYPES[2], [2])
        new_identity = heap.array_identity("new")
        self.assertEqual(old_identity.identifier, new_identity.identifier)
        self.assertEqual(old_identity.generation + 1, new_identity.generation)
        identity = new_identity
        heap._write(heap._address(identity, 1), pack_handle(old_backing))
        with self.assertRaises(Reject) as rejected:
            heap.read("new", 0)
        self.assertEqual("invalid_handle", rejected.exception.reason)

    def test_managed_string_child_multiplicity_and_deep_copy(self):
        heap = HeapModel()
        child = heap.new_string("🙂")
        self.assertIsNotNone(child)
        heap.create_array("a", STRING, [child, child, child])
        self.assertEqual(4, heap._string_refcount(child))
        heap.alias("alias", "a")
        heap.snapshot("snap", "a")
        self.assertEqual(4, heap._string_refcount(child))
        heap.write("a", 1, None)
        self.assertEqual(6, heap._string_refcount(child))
        self.assertEqual(["🙂", "", "🙂"],
                         heap.semantic_visible()["a"])
        self.assertEqual(["🙂", "🙂", "🙂"],
                         heap.semantic_visible()["snap"])
        heap.copy("a", "deep", deep=True)
        deep_child = heap.read("deep", 0)
        self.assertNotEqual(child, deep_child)
        self.assertEqual(2, heap._string_refcount(deep_child))
        heap.copy("a", "shallow")
        shallow_child = heap.read("shallow", 0)
        self.assertEqual(child, shallow_child)
        self.assertNotEqual(heap.backing_handle("a"), heap.backing_handle("shallow"))
        self.assertEqual(8, heap._string_refcount(child))
        heap.release("a")
        heap.release("alias")
        heap.release("snap")
        heap.release("deep")
        heap.release("shallow")
        heap.release_string_root(child)
        self.assertNotIn(child, heap.allocations)
        heap.check_invariants()

    def test_arbitrary_release_order_reclaims_all_storage(self):
        heap = HeapModel()
        root = heap.new_string("x")
        heap.create_array("a", STRING, [root, root])
        heap.alias("a1", "a")
        heap.snapshot("s1", "a")
        heap.snapshot("s2", "a")
        heap.write("a1", 0, None)
        for name in ("s2", "a", "s1", "a1"):
            heap.release(name)
            heap.check_invariants()
        heap.release_string_root(root)
        self.assertEqual({}, heap.allocations)
        self.assertEqual(heap.metrics.allocated_words, heap.metrics.reclaimed_words)
        self.assertEqual([], heap.identity_groups())
        self.assertEqual([], heap.backing_groups())

    def test_snapshot_after_cow_detach_counts_all_identity_links(self):
        heap = HeapModel()
        heap.create_array("a", BOOL, [False])
        heap.snapshot("first", "a")
        heap.write("a", 0, True)
        heap.snapshot("second", "a")
        self.assertEqual(heap.backing_owner_count("a"), 2)
        self.assertEqual(heap.read("first", 0), False)
        self.assertEqual(heap.read("second", 0), True)
        heap.check_invariants()

    def test_same_value_shared_writes_detach(self):
        heap = HeapModel()
        heap.create_array("a", BOOL, [False])
        heap.snapshot("s", "a")
        before = heap.backing_handle("a")
        heap.write("a", 0, False)
        self.assertNotEqual(before, heap.backing_handle("a"))
        self.assertEqual(1, heap.metrics.cow_detachments)

    def test_string_growth_transfers_prefix_and_retains_new_child_edge(self):
        heap = HeapModel()
        prefix = heap.new_string("prefix")
        appended = heap.new_string("appended")
        heap.create_array("a", STRING, [prefix], capacity=1)
        heap.create_array("batch", STRING, [appended], capacity=1)
        self.assertEqual(2, heap._string_refcount(prefix))
        self.assertEqual(2, heap._string_refcount(appended))
        heap.push_many("a", "batch", policy=2)
        self.assertEqual(2, heap._string_refcount(prefix))
        self.assertEqual(3, heap._string_refcount(appended))
        self.assertEqual(["prefix", "appended"], heap.semantic_visible()["a"])
        for name in ("batch", "a"):
            heap.release(name)
        heap.release_string_root(prefix)
        heap.release_string_root(appended)
        self.assertEqual({}, heap.allocations)
        self.assertEqual(heap.metrics.allocated_words, heap.metrics.reclaimed_words)

    def test_exhaustive_small_boolean_sequences_match_eager_oracle(self):
        for length in range(4):
            for values in itertools.product((False, True), repeat=length):
                with self.subTest(values=values):
                    heap = HeapModel()
                    heap.create_array("a", BOOL, values, capacity=length + 1)
                    heap.alias("alias", "a")
                    heap.snapshot("snap", "a")
                    oracle = list(values)
                    for index in range(length):
                        value = not values[index]
                        heap.write("alias", index, value)
                        oracle[index] = value
                        self.assertEqual(oracle[index], heap.read("a", index))
                        self.assertEqual(values[index], heap.read("snap", index))
                    heap.check_invariants()


class TransactionAndAllocatorTests(unittest.TestCase):
    def test_logical_exhaustion_preserves_state_and_retry_succeeds(self):
        heap = HeapModel(logical_words=16, page_words=8, physical_frames=4,
                         identifier_count=16)
        heap.create_array("a", INTEGER_TYPES[1], [1, 0], capacity=2)
        heap.create_array("b", INTEGER_TYPES[1], [1, 1], capacity=2)
        before = heap.fingerprint()
        with self.assertRaises(Reject) as rejected:
            heap.push_many("a", "b", policy=-1)
        self.assertEqual("logical_exhaustion", rejected.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        heap.release("b")
        heap.push_many("a", "a", policy=2)
        self.assertEqual([1, 0, 1, 0],
                         [heap.read("a", i) for i in range(4)])
        heap.check_invariants()

    def test_adaptive_growth_falls_back_to_feasible_candidate(self):
        heap = HeapModel(logical_words=24, page_words=8, physical_frames=8,
                         identifier_count=12)
        heap.create_array("a", INTEGER_TYPES[1], [1, 1], capacity=2)
        heap.create_array("batch", INTEGER_TYPES[1], [0, 1], capacity=2)
        heap.push_many("a", "batch", policy=-1)
        self.assertEqual((4, 4), heap.length_capacity("a"))
        self.assertEqual(1, heap.metrics.logical_growth_fallbacks)
        self.assertEqual(1, heap.metrics.physical_growth_operations)
        heap.check_invariants()

    def test_identifier_exhaustion_preserves_state_then_retries(self):
        heap = HeapModel(logical_words=128, page_words=8, physical_frames=16,
                         identifier_count=4)
        heap.create_array("a", INTEGER_TYPES[1], [1])
        heap.create_array("b", INTEGER_TYPES[1], [0])
        before = heap.fingerprint()
        with self.assertRaises(Reject) as rejected:
            heap.snapshot("saved", "a")
        self.assertEqual("identifier_exhaustion", rejected.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        heap.release("b")
        heap.snapshot("saved", "a")
        self.assertEqual(heap.read("a", 0), heap.read("saved", 0))
        heap.check_invariants()

    def test_frame_exhaustion_preserves_snapshot_and_retry_succeeds(self):
        heap = HeapModel(logical_words=128, page_words=4, physical_frames=4,
                         identifier_count=16)
        heap.create_array("a", INTEGER_TYPES[2], [1], capacity=1)
        heap.create_array("b", INTEGER_TYPES[2], [2], capacity=1)
        heap.snapshot("saved", "a")
        before = heap.fingerprint()
        with self.assertRaises(Reject) as rejected:
            heap.write("a", 0, 2)
        self.assertEqual("physical_frame_exhaustion", rejected.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        heap.release("b")
        heap.write("a", 0, 2)
        self.assertEqual(2, heap.read("a", 0))
        self.assertEqual(1, heap.read("saved", 0))
        heap.check_invariants()

    def test_bulk_growth_preflights_append_page_after_old_prefix(self):
        heap = HeapModel(logical_words=90, page_words=15, physical_frames=2,
                         identifier_count=11)
        heap.create_array("a", CHAR, ["世", "\0"], capacity=2)
        heap.create_array("b", CHAR, ["A", "世", "\0", "😀"], capacity=7)
        before = heap.fingerprint()
        with self.assertRaises(Reject) as rejected:
            heap.push_many("a", "b", policy=-1)
        self.assertEqual("physical_frame_exhaustion", rejected.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        heap.check_invariants()

    def test_fragmentation_failure_preserves_state_and_coalescing_retries(self):
        heap = HeapModel(logical_words=40, page_words=8, physical_frames=8,
                         identifier_count=12)
        blockers = [heap.external_extent(f"block-{index}", 8)
                    for index in range(5)]
        heap.release_external(blockers[1])
        heap.release_external(blockers[3])
        before = heap.fingerprint()
        with self.assertRaises(Reject) as rejected:
            heap.create_array("a", INTEGER_TYPES[1], [], capacity=6)
        self.assertEqual("fragmentation", rejected.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        heap.release_external(blockers[0])
        heap.create_array("a", INTEGER_TYPES[1], [], capacity=6)
        heap.check_invariants()

    def test_invalid_values_and_allocation_bounds_do_not_publish_arrays(self):
        heap = HeapModel(logical_words=32)
        before = heap.fingerprint()
        with self.assertRaises(ValueError):
            heap.create_array("bad-bool", BOOL, [1])
        self.assertEqual(before, heap.fingerprint())
        with self.assertRaises(Reject) as rejected:
            heap.create_array("too-large", INTEGER_TYPES[1], [], capacity=WORD_MAX)
        self.assertIn(rejected.exception.reason,
                      ("logical_exhaustion", "fragmentation"))
        self.assertNotIn("too-large", heap.names)
        heap.check_invariants()

    def test_demand_zero_capacity_and_reclamation_accounting(self):
        heap = HeapModel(logical_words=64, page_words=8, physical_frames=8)
        heap.create_array("a", INTEGER_TYPES[4], [], capacity=5)
        backing = heap.backing_handle("a")
        start = heap._address(backing, 4)
        self.assertTrue(all(heap._read(start + i) == 0 for i in range(5)))
        self.assertTrue(all(start + i not in heap.cells for i in range(5)))
        heap.release("a")
        self.assertEqual(heap.metrics.allocated_words, heap.metrics.reclaimed_words)
        self.assertEqual(0, heap.live_words)

    def test_seeded_randomized_operation_matrix_is_repeatable(self):
        first = run_randomized_scenarios(80, 190443)
        second = run_randomized_scenarios(80, 190443)
        self.assertEqual(first, second)
        self.assertEqual(80, first["scenarios"])
        self.assertEqual(80, sum(first["type_mix"].values()))
        self.assertGreaterEqual(
            first["failed_operation_state_preservation_checks"], 0)

    def test_growth_policy_comparison_is_reproducible_and_balanced(self):
        results = compare_default_workloads()
        self.assertEqual(27, len(results))
        self.assertTrue(all(result.words_allocated == result.words_reclaimed
                            for result in results))
        exact = simulate_growth(
            "exact-fit-research", 1, [1] * 9,
            initial_length=2, initial_capacity=2,
            logical_budget_words=128,
        )
        double = simulate_growth(
            "double", 1, [1] * 9,
            initial_length=2, initial_capacity=2,
            logical_budget_words=128,
        )
        adaptive = simulate_growth(
            "adaptive-3x-2x-1.5x", 1, [1] * 9,
            initial_length=2, initial_capacity=2,
            logical_budget_words=128,
        )
        self.assertLess(exact.final_unused_capacity_words,
                        double.final_unused_capacity_words)
        self.assertGreater(adaptive.final_capacity, double.final_capacity)


if __name__ == "__main__":
    unittest.main()
