from __future__ import annotations

import itertools
import json
import random
import unittest
from pathlib import Path

from generate_workloads import generate_document
from model import (
    ALL_TYPES,
    BACKING_HEADER_WORDS,
    BOOL_TYPE,
    CHAR_TYPE,
    EagerOracle,
    FailureReason,
    IDENTITY_WORDS,
    INTEGER_TYPES,
    PrimitiveArrayHeapModel,
    ResourceFailure,
    TRIT_TYPE,
)


def apply_oracle(oracle, operation, value_type):
    op = operation["op"]
    if op == "create":
        oracle.create(operation["name"], value_type, operation["values"])
        return None
    if op == "alias":
        oracle.alias(operation["destination"], operation["source"])
        return None
    if op == "snapshot":
        oracle.snapshot(operation["destination"], operation["source"])
        return None
    if op == "read":
        return oracle.read(operation["name"], operation["index"])
    if op == "write":
        oracle.write(operation["name"], operation["index"], operation["value"])
        return None
    if op == "release":
        oracle.release(operation["name"])
        return None
    raise AssertionError(op)


def apply_heap(heap, operation, value_type):
    op = operation["op"]
    if op == "create":
        heap.create(operation["name"], value_type, operation["values"],
                    operation["capacity"], operation["fixed"])
        return None
    if op == "alias":
        heap.alias(operation["destination"], operation["source"])
        return None
    if op == "snapshot":
        heap.snapshot(operation["destination"], operation["source"])
        return None
    if op == "read":
        return heap.read(operation["name"], operation["index"])
    if op == "write":
        heap.write(operation["name"], operation["index"], operation["value"])
        return None
    if op == "release":
        heap.release(operation["name"])
        return None
    raise AssertionError(op)


class PrimitiveArrayCowModelTests(unittest.TestCase):
    def test_frozen_semantic_workload_baseline_matches_current_oracle(self):
        baseline_path = Path(__file__).with_name("workloads_output.json")
        baseline = json.loads(baseline_path.read_text(encoding="utf-8"))
        generated = generate_document()

        def semantic_projection(document):
            return {
                key: value for key, value in document.items() if key != "cases"
            } | {
                "cases": [
                    {
                        key: value for key, value in case.items()
                        if key not in {"protected_tag", "protected_model_supported"}
                    }
                    for case in document["cases"]
                ]
            }

        self.assertEqual(semantic_projection(baseline), semantic_projection(generated))

    def test_all_types_have_deterministic_eager_oracle_workloads(self):
        first = generate_document()
        second = generate_document()
        self.assertEqual(first, second)
        encoded = json.dumps(first, ensure_ascii=True, separators=(",", ":"))
        self.assertEqual(first, json.loads(encoded))
        self.assertEqual(30, first["case_count"])
        self.assertEqual(510, first["operation_count"])
        self.assertEqual([value_type.name for value_type in ALL_TYPES], first["types"])
        self.assertEqual(30, sum(case["protected_model_supported"] for case in first["cases"]))
        for case in first["cases"]:
            value_type = next(item for item in ALL_TYPES if item.name == case["type"])
            oracle = EagerOracle()
            heap = (PrimitiveArrayHeapModel(
                logical_words=256, page_words=9, physical_frames=32, identifier_count=32
            ) if case["protected_model_supported"] else None)
            for operation in case["operations"]:
                oracle_result = apply_oracle(oracle, operation, value_type)
                self.assertEqual(operation["expected"]["result"], oracle_result, case["name"])
                self.assertEqual(operation["expected"]["visible"], oracle.visible(), case["name"])
                if heap is not None:
                    heap_result = apply_heap(heap, operation, value_type)
                    self.assertEqual(oracle_result, heap_result, case["name"])
                    self.assertEqual(oracle.visible(), heap.visible(), case["name"])
                    heap.check_invariants()
            if heap is not None:
                self.assertEqual(0, heap.live_count, case["name"])
                self.assertEqual(0, heap.live_words, case["name"])
                self.assertEqual(set(), heap.resident_pages, case["name"])

    def test_supported_type_value_boundaries(self):
        for value_type in INTEGER_TYPES:
            maximum = (3**value_type.width - 1) // 2
            value_type.validate(-maximum)
            value_type.validate(maximum)
            with self.assertRaises(ValueError, msg=value_type.name):
                value_type.validate(-maximum - 1)
            with self.assertRaises(ValueError, msg=value_type.name):
                value_type.validate(maximum + 1)
        self.assertEqual(-1, TRIT_TYPE.to_word(-1))
        self.assertEqual(1, TRIT_TYPE.to_word(1))
        self.assertEqual(0, BOOL_TYPE.to_word(False))
        self.assertEqual(1, BOOL_TYPE.to_word(True))
        with self.assertRaises(ValueError):
            TRIT_TYPE.from_word(2)
        with self.assertRaises(AssertionError):
            BOOL_TYPE.from_word(2)
        for char in ("\0", "A", "😀", "\U0010ffff"):
            CHAR_TYPE.validate(char)

    def test_bool_trit_and_character_restrictions_and_type_identity(self):
        for invalid in (-1, 0, 1, 2, "true"):
            if type(invalid) is not bool:
                with self.assertRaises(ValueError):
                    BOOL_TYPE.validate(invalid)
        for invalid in (-2, 2, True, 1.0):
            with self.assertRaises(ValueError):
                TRIT_TYPE.validate(invalid)
        for invalid in ("", "ab", "\ud800", "\udfff", 0x110000):
            with self.assertRaises((ValueError, TypeError)):
                CHAR_TYPE.validate(invalid)
        self.assertNotEqual(INTEGER_TYPES[0], TRIT_TYPE)
        self.assertNotEqual(TRIT_TYPE, BOOL_TYPE)
        self.assertNotEqual(INTEGER_TYPES[0].name, TRIT_TYPE.name)

    def test_bool_and_trit_protected_tags_and_demand_zero(self):
        self.assertEqual(28, TRIT_TYPE.protected_tag)
        self.assertEqual(29, BOOL_TYPE.protected_tag)
        for value_type, values, fixed, signed_tag in (
            (TRIT_TYPE, [0, -1, 1], False, 28),
            (BOOL_TYPE, [False, True], True, -29),
        ):
            heap = PrimitiveArrayHeapModel()
            heap.create("a", value_type, values, capacity=4, fixed=fixed)
            backing = heap.backing_handle("a")
            start = heap.allocations[backing].start
            self.assertEqual(signed_tag, heap.words[start + 3])
            self.assertNotIn(start + BACKING_HEADER_WORDS + len(values), heap.words)
            self.assertEqual(values, [heap.read("a", index) for index in range(len(values))])
            self.assertEqual(0, heap.read("a", 0))
            heap.check_invariants()

    def test_alias_snapshot_sharing_detachment_and_child_free_values(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=256, page_words=9, physical_frames=32, identifier_count=32
        )
        heap.create("a", INTEGER_TYPES[4], [1, 2], capacity=4)
        original_backing = heap.backing_handle("a")
        heap.alias("b", "a")
        self.assertEqual(2, heap.identity_reference_count("a"))
        self.assertEqual(1, heap.backing_owner_count("a"))
        heap.snapshot("saved", "a")
        heap.snapshot("second", "saved")
        self.assertEqual(heap.identity_handle("a"), heap.identity_handle("b"))
        self.assertNotEqual(heap.identity_handle("a"), heap.identity_handle("saved"))
        self.assertNotEqual(heap.identity_handle("saved"), heap.identity_handle("second"))
        self.assertEqual(original_backing, heap.backing_handle("saved"))
        self.assertEqual(original_backing, heap.backing_handle("second"))
        self.assertEqual(3, heap.backing_owner_count("a"))
        self.assertEqual(4 + 4 + 2 + 2 + 2, heap.live_words)
        self.assertEqual(BACKING_HEADER_WORDS + 4, heap.allocations[original_backing].size)
        self.assertEqual(IDENTITY_WORDS, heap.allocations[heap.identity_handle("a")].size)

        before_allocations = heap.live_count
        heap.write("b", 0, 9)
        self.assertEqual(before_allocations + 1, heap.live_count)
        self.assertNotEqual(original_backing, heap.backing_handle("a"))
        self.assertEqual(heap.backing_handle("a"), heap.backing_handle("b"))
        self.assertEqual([9, 2], heap.visible()["a"])
        self.assertEqual([9, 2], heap.visible()["b"])
        self.assertEqual([1, 2], heap.visible()["saved"])
        self.assertEqual([1, 2], heap.visible()["second"])
        self.assertEqual(2, heap.backing_owner_count("saved"))
        self.assertEqual(1, heap.backing_owner_count("a"))

        heap.write("a", 1, 10)
        self.assertEqual(before_allocations + 1, heap.live_count)
        self.assertEqual(1, heap.detachment_count)
        heap.write("saved", 0, 11)
        self.assertEqual(before_allocations + 2, heap.live_count)
        self.assertEqual(2, heap.detachment_count)
        heap.write("saved", 1, 12)
        self.assertEqual(before_allocations + 2, heap.live_count)
        self.assertEqual(2, heap.detachment_count)

        allocation_kinds = {item.kind for item in heap.allocations.values()}
        self.assertEqual({"identity", "primitive_backing"}, allocation_kinds)
        self.assertEqual(3, sum(item.kind == "primitive_backing" for item in heap.allocations.values()))
        heap.check_invariants()

    def test_exclusive_backing_mutation_keeps_identity_and_backing(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=64, page_words=8, physical_frames=8, identifier_count=8
        )
        heap.create("a", INTEGER_TYPES[2], [1], capacity=2)
        heap.alias("b", "a")
        identity = heap.identity_handle("a")
        backing = heap.backing_handle("a")
        allocations = heap.live_count
        heap.write("b", 0, -2)
        self.assertEqual(identity, heap.identity_handle("a"))
        self.assertEqual(backing, heap.backing_handle("a"))
        self.assertEqual(allocations, heap.live_count)
        self.assertEqual(0, heap.detachment_count)
        self.assertEqual(-2, heap.read("a", 0))
        self.assertEqual(-2, heap.read("b", 0))

    def test_arbitrary_alias_and_snapshot_release_order_reclaims_everything(self):
        names = ("a", "alias1", "alias2", "snapshot1", "snapshot2", "snapshot_alias")
        for order in itertools.permutations(names):
            heap = PrimitiveArrayHeapModel(
                logical_words=128, page_words=9, physical_frames=16, identifier_count=16
            )
            heap.create("a", INTEGER_TYPES[3], [3, -4], capacity=3)
            heap.alias("alias1", "a")
            heap.alias("alias2", "alias1")
            heap.snapshot("snapshot1", "a")
            heap.snapshot("snapshot2", "snapshot1")
            heap.alias("snapshot_alias", "snapshot2")
            for name in order:
                heap.release(name)
                heap.check_invariants()
            self.assertEqual(0, heap.live_count, order)
            self.assertEqual(0, heap.live_words, order)
            self.assertEqual(set(), heap.resident_pages, order)
            self.assertEqual([(0, 128)], heap.free_extents, order)
            self.assertEqual(0, len(heap.names), order)

    def test_logical_exhaustion_is_atomic_and_retry_succeeds(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=16, page_words=8, physical_frames=4, identifier_count=16
        )
        heap.create("a", INTEGER_TYPES[2], [1], capacity=2)
        heap.snapshot("snapshot", "a")
        heap.reserve_external("filler", 6)
        before = heap.fingerprint()
        with self.assertRaises(ResourceFailure) as failure:
            heap.write("a", 0, 2)
        self.assertEqual(FailureReason.LOGICAL_EXHAUSTION, failure.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        self.assertEqual({"a": [1], "snapshot": [1]}, heap.visible())
        heap.release_external("filler")
        heap.write("a", 0, 2)
        self.assertEqual({"a": [2], "snapshot": [1]}, heap.visible())
        self.assertEqual(1, heap.detachment_count)

    def test_identifier_exhaustion_is_atomic_and_retry_succeeds(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=64, page_words=8, physical_frames=8, identifier_count=4
        )
        heap.reserve_external("scratch", 1)
        heap.create("a", INTEGER_TYPES[2], [1], capacity=2)
        heap.snapshot("snapshot", "a")
        before = heap.fingerprint()
        with self.assertRaises(ResourceFailure) as failure:
            heap.write("a", 0, 3)
        self.assertEqual(FailureReason.IDENTIFIER_EXHAUSTION, failure.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        heap.release_external("scratch")
        heap.write("a", 0, 3)
        self.assertEqual({"a": [3], "snapshot": [1]}, heap.visible())
        self.assertEqual(1, heap.detachment_count)

    def test_physical_frame_exhaustion_is_atomic_and_retry_succeeds(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=64, page_words=8, physical_frames=3, identifier_count=16
        )
        heap.create("a", INTEGER_TYPES[3], [1, 2, 3, 4, 5], capacity=5)
        heap.snapshot("snapshot", "a")
        heap.reserve_external("separator", 3)
        heap.reserve_external("frame", 1)
        heap.write_external("frame", 0, 1)
        self.assertEqual(3, len(heap.resident_pages))
        before = heap.fingerprint()
        with self.assertRaises(ResourceFailure) as failure:
            heap.write("a", 0, 9)
        self.assertEqual(FailureReason.PHYSICAL_FRAME_EXHAUSTION, failure.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        self.assertEqual({"a": [1, 2, 3, 4, 5], "snapshot": [1, 2, 3, 4, 5]}, heap.visible())
        heap.release_external("separator")
        heap.release_external("frame")
        heap.write("a", 0, 9)
        self.assertEqual([9, 2, 3, 4, 5], heap.visible()["a"])
        self.assertEqual([1, 2, 3, 4, 5], heap.visible()["snapshot"])
        self.assertEqual(1, heap.detachment_count)

    def test_fragmentation_failure_is_atomic_and_retry_succeeds(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=32, page_words=8, physical_frames=8, identifier_count=32
        )
        for name, size in (
            ("left", 5), ("joiner", 1), ("middle", 5), ("right", 1),
        ):
            heap.reserve_external(name, size)
        heap.create("a", INTEGER_TYPES[2], [1], capacity=2)
        heap.snapshot("snapshot", "a")
        heap.reserve_external("guard1", 4)
        heap.reserve_external("guard2", 6)
        heap.release_external("left")
        heap.release_external("middle")
        self.assertEqual(10, sum(size for _, size in heap.free_extents))
        self.assertTrue(all(size < BACKING_HEADER_WORDS + 2 for _, size in heap.free_extents))
        before = heap.fingerprint()
        with self.assertRaises(ResourceFailure) as failure:
            heap.write("a", 0, 5)
        self.assertEqual(FailureReason.FRAGMENTATION, failure.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        heap.release_external("joiner")
        heap.write("a", 0, 5)
        self.assertEqual({"a": [5], "snapshot": [1]}, heap.visible())
        self.assertEqual(1, heap.detachment_count)

    def test_invalid_bounds_and_values_do_not_detach_or_change_memory(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=64, page_words=8, physical_frames=8, identifier_count=8
        )
        heap.create("a", INTEGER_TYPES[0], [-1, 1], capacity=2)
        heap.snapshot("saved", "a")
        before = heap.fingerprint()
        for index in (-1, 2):
            with self.assertRaises(IndexError):
                heap.write("a", index, 0)
        with self.assertRaises(ValueError):
            heap.write("a", 0, 2)
        with self.assertRaises(IndexError):
            heap.read("saved", 2)
        self.assertEqual(before, heap.fingerprint())
        self.assertEqual(0, heap.detachment_count)

    def test_demand_zero_char_and_fixed_tag_sign_are_preserved(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=64, page_words=8, physical_frames=8, identifier_count=8
        )
        heap.create("chars", CHAR_TYPE, ["\0"], capacity=3, fixed=True)
        backing = heap.backing_handle("chars")
        start = heap.allocations[backing].start
        self.assertEqual(-81, heap.words[start + 3])
        self.assertEqual("\0", heap.read("chars", 0))
        self.assertNotIn(start + BACKING_HEADER_WORDS, heap.words)
        before_pages = set(heap.resident_pages)
        heap.write("chars", 0, "😀")
        self.assertEqual("😀", heap.read("chars", 0))
        self.assertEqual(before_pages, heap.resident_pages)
        heap.release("chars")
        self.assertEqual(0, heap.live_count)
        self.assertEqual(set(), heap.resident_pages)

    def test_snapshot_identity_exhaustion_is_atomic(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=32, page_words=8, physical_frames=4, identifier_count=2
        )
        heap.create("a", INTEGER_TYPES[1], [1])
        before = heap.fingerprint()
        with self.assertRaises(ResourceFailure) as failure:
            heap.snapshot("saved", "a")
        self.assertEqual(FailureReason.IDENTIFIER_EXHAUSTION, failure.exception.reason)
        self.assertEqual(before, heap.fingerprint())
        self.assertEqual({"a": [1]}, heap.visible())

    def test_stale_identity_handle_generation_does_not_reappear(self):
        heap = PrimitiveArrayHeapModel(
            logical_words=64, page_words=8, physical_frames=8, identifier_count=4
        )
        heap.create("a", INTEGER_TYPES[1], [1])
        stale = heap.identity_handle("a")
        heap.release("a")
        heap.create("b", INTEGER_TYPES[1], [1])
        current = heap.identity_handle("b")
        self.assertEqual(stale.identifier, current.identifier)
        self.assertNotEqual(stale.generation, current.generation)
        self.assertEqual(1, heap.read("b", 0))


if __name__ == "__main__":
    unittest.main()
