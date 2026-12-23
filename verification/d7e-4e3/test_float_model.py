from __future__ import annotations

import json
import unittest
from fractions import Fraction
from pathlib import Path
from typing import Any

from float_model import (
    BACKING_HEADER_WORDS,
    IDENTITY_HEADER_WORDS,
    FloatArrayArchitectureModel,
    FloatArraySemanticOracle,
    FloatEncoding,
    FloatFormat,
    InvalidFloatEncoding,
    balanced_digits,
    decode_f27_word,
    decode_fields,
    protected_payload,
)
from generate_workloads import (
    FORMATS,
    generate_architecture_workloads,
    generate_semantic_workloads,
    samples,
)


def _contains_host_float(value: Any) -> bool:
    if isinstance(value, float):
        return True
    if isinstance(value, dict):
        return any(_contains_host_float(item) for item in value.values())
    if isinstance(value, (list, tuple)):
        return any(_contains_host_float(item) for item in value)
    return False


class FloatFieldEncodingTests(unittest.TestCase):
    def test_exact_field_round_trips_for_all_workload_formats(self) -> None:
        for fmt in FORMATS:
            with self.subTest(format=fmt.name):
                for value in samples(fmt).values():
                    self.assertEqual(decode_fields(fmt, value.field_trits), value)
                    self.assertEqual(len(value.field_trits), fmt.field_trit_count)

    def test_f27_zero_is_nonzero_scalar_but_array_sentinel_is_zero(self) -> None:
        for fmt in (FloatFormat(18, 9), FloatFormat(21, 6)):
            with self.subTest(format=fmt.name):
                zero = FloatEncoding.zero(fmt)
                self.assertEqual(zero.field_trits,
                                 (-1,) * fmt.exponent_width + (0,) * fmt.precision)
                self.assertNotEqual(zero.packed_f27_integer, 0)
                self.assertIsNone(protected_payload(zero))
                self.assertEqual(decode_f27_word(fmt, zero.packed_f27_integer), zero)
                with self.assertRaises(InvalidFloatEncoding):
                    decode_f27_word(fmt, 0)

    def test_gradual_underflow_and_extrema_are_exact_rationals(self) -> None:
        fmt = FloatFormat(5, 3)
        emin = fmt.minimum_exponent
        step = Fraction(1, 3 ** (fmt.precision - 1 - emin))
        subnormals = [
            FloatEncoding.finite(fmt, significand, emin)
            for significand in range(1, fmt.minimum_normal_significand)
        ]
        self.assertGreater(len(subnormals), 1)
        self.assertEqual(subnormals[0].exact_rational, step)
        for left, right in zip(subnormals, subnormals[1:]):
            self.assertEqual(right.exact_rational - left.exact_rational, step)
        minimum_normal = FloatEncoding.finite(
            fmt, fmt.minimum_normal_significand, emin)
        maximum_subnormal = subnormals[-1]
        self.assertEqual(maximum_subnormal.exact_rational + step,
                         minimum_normal.exact_rational)
        self.assertEqual(FloatEncoding.finite(fmt, -1, emin).exact_rational, -step)
        maximum = FloatEncoding.finite(
            fmt, fmt.maximum_significand, fmt.maximum_exponent)
        self.assertEqual(maximum.exact_rational,
                         Fraction(fmt.maximum_significand
                                  * 3 ** (fmt.maximum_exponent - fmt.precision + 1), 1))
        self.assertIs(type(maximum.exact_rational), Fraction)

    def test_packed_f27_word_matches_concatenated_fields(self) -> None:
        for fmt in (FloatFormat(18, 9), FloatFormat(21, 6)):
            for value in samples(fmt).values():
                with self.subTest(format=fmt.name, kind=value.kind):
                    self.assertEqual(
                        value.packed_f27_integer,
                        value.exponent * 3**fmt.precision + value.significand,
                    )
                    self.assertEqual(
                        decode_f27_word(fmt, value.packed_f27_integer), value)

    def test_noncanonical_finite_and_special_fields_are_rejected(self) -> None:
        fmt = FloatFormat(5, 3)
        bad_normal = (
            *balanced_digits(fmt.minimum_exponent + 1, fmt.exponent_width),
            *balanced_digits(1, fmt.precision),
        )
        with self.assertRaises(InvalidFloatEncoding):
            decode_fields(fmt, bad_normal)
        bad_zero = (
            *balanced_digits(0, fmt.exponent_width),
            *balanced_digits(0, fmt.precision),
        )
        with self.assertRaises(InvalidFloatEncoding):
            decode_fields(fmt, bad_zero)
        bad_special = (
            *balanced_digits(fmt.maximum_exponent + 1, fmt.exponent_width),
            *balanced_digits(2, fmt.precision),
        )
        with self.assertRaises(InvalidFloatEncoding):
            decode_fields(fmt, bad_special)
        with self.assertRaises(InvalidFloatEncoding):
            decode_fields(fmt, (0,) * (fmt.field_trit_count - 1))
        with self.assertRaises(InvalidFloatEncoding):
            decode_fields(fmt, (2,) * fmt.field_trit_count)

    def test_candidate_word_counts_and_existing_registry_entries(self) -> None:
        expected = {
            (2, 2): (1, None),
            (18, 9): (1, 30),
            (21, 6): (1, 31),
            (20, 9): (2, None),
            (28, 9): (2, None),
            (256, 9): (10, None),
        }
        for (precision, exponent_width), (words, tag) in expected.items():
            fmt = FloatFormat(precision, exponent_width)
            with self.subTest(format=fmt.name):
                self.assertEqual(fmt.minimum_packed_words, words)
                self.assertEqual(fmt.protected_tag, tag)

    def test_parameter_bounds_match_the_verified_tir_range(self) -> None:
        for precision, exponent_width in ((1, 2), (257, 2), (2, 1), (2, 10)):
            with self.subTest(precision=precision, exponent_width=exponent_width):
                with self.assertRaises(ValueError):
                    FloatFormat(precision, exponent_width)


class SemanticOracleTests(unittest.TestCase):
    def test_aliases_share_values_while_snapshots_preserve_independent_values(self) -> None:
        fmt = FloatFormat(18, 9)
        zero = FloatEncoding.zero(fmt)
        minimum = FloatEncoding.finite(fmt, 1, fmt.minimum_exponent)
        replacement = FloatEncoding.finite(
            fmt, fmt.minimum_normal_significand - 1, fmt.minimum_exponent)
        oracle = FloatArraySemanticOracle()
        oracle.create("a", fmt, [zero, minimum], 3, False)
        oracle.alias("b", "a")
        oracle.snapshot("frozen", "a")
        oracle.write("b", 1, replacement)
        self.assertEqual(oracle.read("a", 1), replacement)
        self.assertEqual(oracle.read("frozen", 1), minimum)
        self.assertEqual(oracle.read("frozen", 1).field_trits, minimum.field_trits)

    def test_mismatched_format_and_bounds_are_rejected_without_mutation(self) -> None:
        fmt = FloatFormat(18, 9)
        oracle = FloatArraySemanticOracle()
        oracle.create("a", fmt, [FloatEncoding.zero(fmt)], 1, True)
        before = oracle.visible()
        with self.assertRaises(ValueError):
            oracle.write("a", 0, FloatEncoding.zero(FloatFormat(21, 6)))
        with self.assertRaises(IndexError):
            oracle.write("a", 1, FloatEncoding.zero(fmt))
        self.assertEqual(oracle.visible(), before)


class ArchitectureModelTests(unittest.TestCase):
    def test_alias_snapshot_and_same_value_shared_write_detach_once(self) -> None:
        fmt = FloatFormat(18, 9)
        zero = FloatEncoding.zero(fmt)
        minimum = FloatEncoding.finite(fmt, 1, fmt.minimum_exponent)
        changed = FloatEncoding.finite(
            fmt, fmt.minimum_normal_significand - 1, fmt.minimum_exponent)
        heap = FloatArrayArchitectureModel(
            logical_words=128, page_words=8, physical_frames=8, identifier_count=16)
        heap.create("a", fmt, [zero, minimum], 2)
        heap.alias("b", "a")
        heap.snapshot("frozen", "a")
        before = heap.architecture_state()
        self.assertEqual(before["identity_equivalence_groups"], [["a", "b"], ["frozen"]])
        self.assertEqual(before["backing_sharing_groups"], [["a", "b", "frozen"]])
        self.assertEqual(before["identity_reference_counts"]["a"], 2)
        self.assertEqual(before["backing_reference_counts"]["a"], 2)

        heap.write("b", 0, zero)
        self.assertEqual(heap.detachment_count, 1)
        after_same_value = heap.architecture_state()
        self.assertEqual(after_same_value["identity_equivalence_groups"],
                         [["a", "b"], ["frozen"]])
        self.assertEqual(after_same_value["backing_sharing_groups"],
                         [["a", "b"], ["frozen"]])
        heap.write("a", 1, changed)
        self.assertEqual(heap.detachment_count, 1)
        self.assertEqual(heap.read("b", 1), changed)
        self.assertEqual(heap.read("frozen", 1), minimum)

    def test_multword_candidate_cow_preserves_exact_fields_and_zero_sentinel(self) -> None:
        fmt = FloatFormat(28, 9)
        zero = FloatEncoding.zero(fmt)
        subnormal = FloatEncoding.finite(fmt, 1, fmt.minimum_exponent)
        maximum = FloatEncoding.finite(
            fmt, fmt.maximum_significand, fmt.maximum_exponent)
        heap = FloatArrayArchitectureModel(
            logical_words=256, page_words=8, physical_frames=16, identifier_count=16)
        heap.create("a", fmt, [zero, subnormal, maximum], 3, fixed=True)
        heap.snapshot("saved", "a")
        original_fields = [subnormal.field_trits, maximum.field_trits]
        heap.write("a", 0, zero)
        state = heap.architecture_state()
        self.assertEqual(state["array_metadata"]["a"]["element_words"], 2)
        self.assertIsNone(state["array_metadata"]["a"]["existing_protected_tag"])
        self.assertEqual(state["array_metadata"]["a"]["signed_tag_if_registered"], None)
        self.assertEqual(state["array_metadata"]["a"]["fixed"], True)
        old_contents = state["backing_payload_encodings"]["saved"]
        new_contents = state["backing_payload_encodings"]["a"]
        self.assertIsNone(old_contents[0])
        self.assertEqual(old_contents[1]["field_trits"], "".join(
            "+" if digit == 1 else "-" if digit == -1 else "0" for digit in original_fields[0]))
        self.assertEqual(old_contents[2]["field_trits"], "".join(
            "+" if digit == 1 else "-" if digit == -1 else "0" for digit in original_fields[1]))
        self.assertEqual(new_contents, old_contents)
        self.assertEqual(heap.read("saved", 1).field_trits, subnormal.field_trits)

    def test_invalid_type_and_indices_do_not_detach_or_mutate(self) -> None:
        fmt = FloatFormat(18, 9)
        zero = FloatEncoding.zero(fmt)
        heap = FloatArrayArchitectureModel(
            logical_words=128, page_words=8, physical_frames=8, identifier_count=16)
        heap.create("a", fmt, [zero], 1)
        heap.snapshot("saved", "a")
        before = heap.fingerprint()
        with self.assertRaises(ValueError):
            heap.write("a", 0, FloatEncoding.zero(FloatFormat(21, 6)))
        with self.assertRaises(IndexError):
            heap.write("a", -1, zero)
        with self.assertRaises(IndexError):
            heap.write("a", 1, zero)
        self.assertEqual(heap.fingerprint(), before)
        self.assertEqual(heap.detachment_count, 0)

    def test_fixed_dynamic_zero_length_and_capacity_reclamation(self) -> None:
        fmt = FloatFormat(18, 9)
        for capacity, fixed in ((0, True), (1, False), (4, True), (4, False)):
            with self.subTest(capacity=capacity, fixed=fixed):
                heap = FloatArrayArchitectureModel(
                    logical_words=64, page_words=8, physical_frames=8, identifier_count=16)
                heap.create("empty", fmt, [], capacity, fixed)
                heap.alias("alias", "empty")
                heap.snapshot("copy", "empty")
                state = heap.architecture_state()
                self.assertEqual(state["array_metadata"]["empty"]["length"], 0)
                self.assertEqual(state["array_metadata"]["empty"]["capacity"], capacity)
                self.assertEqual(state["array_metadata"]["empty"]["fixed"], fixed)
                self.assertEqual(state["identity_reference_counts"]["alias"], 2)
                self.assertEqual(state["backing_reference_counts"]["alias"], 2)
                heap.release("alias")
                heap.release("empty")
                heap.release("copy")
                self.assertEqual(heap.live_allocations, 0)
                self.assertEqual(heap.live_words, 0)
                self.assertEqual(heap.resident_pages, set())
                self.assertEqual(heap.free_extents, [(0, 64)])

    def test_child_object_reference_counting_is_absent(self) -> None:
        fmt = FloatFormat(18, 9)
        heap = FloatArrayArchitectureModel()
        heap.create("a", fmt, [FloatEncoding.zero(fmt)], 1)
        heap.snapshot("copy", "a")
        state = heap.architecture_state()
        self.assertEqual(set(state["allocation_counts"]), {"backing", "identity"})
        self.assertNotIn("child", state["allocation_counts"])
        self.assertEqual(state["backing_reference_counts"]["a"], 2)

    def test_resource_failures_preserve_state_and_retry_then_reclaim(self) -> None:
        document = generate_architecture_workloads()
        resource_cases = [
            case for case in document["cases"]
            if case["case"].startswith("transaction-")
        ]
        self.assertEqual(len(resource_cases), 3)
        observed_failures = set()
        for case in resource_cases:
            with self.subTest(case=case["case"]):
                failed = [step for step in case["steps"]
                          if not step["expected_outcome"]["success"]]
                self.assertEqual(len(failed), 1)
                failure = failed[0]["expected_outcome"]
                self.assertTrue(failure["state_preserved"])
                observed_failures.add(failure["failure"])
                self.assertEqual(case["final_reclamation"]["live_allocations"], 0)
                self.assertEqual(case["final_reclamation"]["live_words"], 0)
                self.assertEqual(case["final_reclamation"]["resident_frame_count"], 0)
                retry_steps = [
                    step for step in case["steps"]
                    if step["operation"]["op"] == "write"
                    and step["expected_outcome"]["success"]
                ]
                self.assertEqual(len(retry_steps), 1)
                self.assertEqual(retry_steps[0]["expected_architecture"]["detachment_count"], 1)
        self.assertEqual(observed_failures, {
            "logical_exhaustion", "identifier_exhaustion", "physical_frame_exhaustion",
        })

    def test_header_layout_and_final_release_balance(self) -> None:
        self.assertEqual(IDENTITY_HEADER_WORDS, 2)
        self.assertEqual(BACKING_HEADER_WORDS, 4)
        fmt = FloatFormat(18, 9)
        heap = FloatArrayArchitectureModel(
            logical_words=64, page_words=8, physical_frames=8, identifier_count=8)
        heap.create("a", fmt, [FloatEncoding.zero(fmt)], 1)
        heap.alias("b", "a")
        heap.snapshot("copy", "a")
        heap.release("copy")
        heap.release("b")
        heap.release("a")
        heap.check_invariants()
        self.assertEqual(heap.architecture_state()["allocation_counts"], {})
        self.assertEqual(heap.live_words, 0)
        self.assertEqual(len(heap.resident_pages), 0)


class WorkloadTests(unittest.TestCase):
    def test_semantic_and_architecture_oracles_are_distinct(self) -> None:
        semantic = generate_semantic_workloads()
        architecture = generate_architecture_workloads()
        self.assertEqual(semantic["schema"], "triad.float-array.semantic.v1")
        self.assertEqual(architecture["schema"], "triad.float-array.architecture.v1")
        self.assertNotIn("same_value_shared_write_policy", semantic)
        self.assertNotIn("existing_protected_tag", semantic["formats"][0])
        self.assertNotIn("expected_architecture", semantic["cases"][0]["steps"][0])
        self.assertNotIn("expected_observable",
                         architecture["cases"][0]["steps"][0])
        self.assertEqual(len(semantic["cases"]), 10)
        self.assertEqual(len(architecture["cases"]), 13)

    def test_workload_generation_is_stable_and_uses_no_host_floats(self) -> None:
        semantic_first = generate_semantic_workloads()
        semantic_second = generate_semantic_workloads()
        architecture_first = generate_architecture_workloads()
        architecture_second = generate_architecture_workloads()
        self.assertEqual(
            json.dumps(semantic_first, sort_keys=True),
            json.dumps(semantic_second, sort_keys=True),
        )
        self.assertEqual(
            json.dumps(architecture_first, sort_keys=True),
            json.dumps(architecture_second, sort_keys=True),
        )
        self.assertFalse(_contains_host_float(semantic_first))
        self.assertFalse(_contains_host_float(architecture_first))

    def test_persisted_workloads_match_the_deterministic_generator(self) -> None:
        directory = Path(__file__).resolve().parent
        self.assertEqual(
            json.loads((directory / "semantic_workloads.json").read_text(encoding="utf-8")),
            generate_semantic_workloads(),
        )
        self.assertEqual(
            json.loads((directory / "architecture_workloads.json").read_text(encoding="utf-8")),
            generate_architecture_workloads(),
        )


if __name__ == "__main__":
    unittest.main()
