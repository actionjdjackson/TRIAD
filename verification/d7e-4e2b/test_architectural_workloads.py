from __future__ import annotations

import json
import unittest
from pathlib import Path

from generate_architectural_workloads import generate_document
from model import ALL_TYPES


class PrimitiveArrayArchitectureWorkloadTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.document = generate_document()

    def test_architecture_workload_artifact_is_deterministic(self):
        path = Path(__file__).with_name("architectural_workloads_output.json")
        artifact = json.loads(path.read_text(encoding="utf-8"))
        self.assertEqual(self.document, artifact)
        self.assertEqual(self.document, generate_document())
        self.assertEqual("triad.primitive-array-cow.architecture-workload.v1",
                         self.document["schema"])
        self.assertEqual("workloads_output.json", self.document["semantic_baseline"])
        self.assertEqual(
            "detach_on_every_successful_write",
            self.document["same_value_shared_write_policy"],
        )

    def test_all_types_capture_identity_backing_counts_and_repeated_detachment(self):
        cases = {
            case["element_type"]: case
            for case in self.document["scenarios"]
            if case["name"].startswith("type-cow-")
        }
        self.assertEqual({value_type.name for value_type in ALL_TYPES}, set(cases))

        for value_type, case in cases.items():
            steps = {op.get("label"): op["expected_architecture"]["architecture"]
                     for op in case["operations"]}
            shared = steps["independent_snapshot"]
            self.assertEqual([["a", "b"], ["saved"]],
                             shared["identity_equivalence_groups"], value_type)
            self.assertEqual([["a", "b", "saved"]],
                             shared["backing_sharing_groups"], value_type)
            self.assertEqual({"a": 2, "saved": 1},
                             shared["identity_reference_counts"], value_type)
            self.assertEqual({"a": 2},
                             shared["backing_owner_counts"], value_type)
            self.assertEqual(0, shared["detachment_count"], value_type)

            first_write = steps["first_shared_write"]
            self.assertEqual(1, first_write["detachment_count"], value_type)
            self.assertEqual([["a", "b"], ["saved"]],
                             first_write["backing_sharing_groups"], value_type)
            for label in ("repeated_value_change_1", "repeated_value_change_2"):
                self.assertEqual(1, steps[label]["detachment_count"], (value_type, label))
            self.assertEqual(0, steps["release_final_alias"]["live_allocations"], value_type)

    def test_fixed_dynamic_zero_length_and_capacity_matrix(self):
        cases = [case for case in self.document["scenarios"]
                 if case["name"].startswith("zero-length-")]
        self.assertEqual(6, len(cases))
        observed_policies = set()
        observed_capacities = set()
        for case in cases:
            policy = case["array_policy"]
            observed_policies.add(policy["fixed"])
            observed_capacities.add(policy["capacity"])
            create = case["operations"][0]["expected_architecture"]["architecture"]
            self.assertEqual(0, create["array_metadata"]["a"]["length"])
            self.assertEqual(policy["capacity"], create["array_metadata"]["a"]["capacity"])
            self.assertEqual(policy["fixed"], create["array_metadata"]["a"]["fixed"])
            self.assertEqual(2, create["live_allocations"])
            self.assertEqual(1, create["backing_owner_counts"]["a"])
            final = case["operations"][-1]["expected_architecture"]["architecture"]
            self.assertEqual(0, final["live_allocations"])
            self.assertEqual(0, final["live_words"])
        self.assertEqual({False, True}, observed_policies)
        self.assertEqual({0, 1, 3}, observed_capacities)

    def test_same_value_writes_are_separate_and_detach_by_recorded_policy(self):
        cases = [case for case in self.document["scenarios"]
                 if case["name"].startswith("same-value-write-")]
        self.assertEqual({False, True}, {case["array_policy"]["fixed"] for case in cases})
        for case in cases:
            operation = next(op for op in case["operations"] if op.get("label") == "same_value_write")
            state = operation["expected_architecture"]["architecture"]
            self.assertEqual(1, state["detachment_count"])
            self.assertEqual([["a"], ["saved"]], state["backing_sharing_groups"])
            self.assertEqual({"a": 1, "saved": 1}, state["backing_owner_counts"])
            self.assertEqual(2, state["allocation_counts"]["primitive_backing"])

    def test_invalid_values_and_bounds_preserve_architectural_state(self):
        cases = [case for case in self.document["scenarios"]
                 if case["name"].startswith(("invalid-value-", "out-of-bounds-"))]
        self.assertEqual(4, len(cases))
        failures = []
        for case in cases:
            for index, operation in enumerate(case["operations"]):
                expected = operation["expected_architecture"]
                if expected["status"] != "rejected":
                    continue
                failures.append(expected["failure_class"])
                self.assertTrue(expected["state_preserved"], case["name"])
                self.assertEqual(
                    case["operations"][index - 1]["expected_architecture"]["architecture"],
                    expected["architecture"],
                    (case["name"], operation.get("label")),
                )
                self.assertEqual(0, expected["architecture"]["detachment_count"])
        self.assertEqual(3, failures.count("invalid_value"))
        self.assertEqual(4, failures.count("out_of_bounds"))

    def test_resource_failures_are_transactional_and_retry_succeeds(self):
        expected_failures = {
            "logical-exhaustion-retry": "logical_exhaustion",
            "physical-frame-exhaustion-retry": "physical_frame_exhaustion",
            "identifier-exhaustion-retry": "identifier_exhaustion",
            "fragmentation-retry": "fragmentation",
        }
        cases = {case["name"]: case for case in self.document["scenarios"]
                 if case["name"] in expected_failures}
        self.assertEqual(set(expected_failures), set(cases))
        for name, failure_class in expected_failures.items():
            operations = cases[name]["operations"]
            failed_index = next(
                index for index, operation in enumerate(operations)
                if operation.get("label", "").endswith("_failure")
                or operation.get("label", "").endswith("_exhaustion")
            )
            failed = operations[failed_index]["expected_architecture"]
            self.assertEqual("rejected", failed["status"], name)
            self.assertEqual(failure_class, failed["failure_class"], name)
            self.assertTrue(failed["state_preserved"], name)
            self.assertEqual(
                operations[failed_index - 1]["expected_architecture"]["architecture"],
                failed["architecture"],
                name,
            )
            retry = next(operation for operation in operations
                         if operation.get("label") == "retry")
            self.assertEqual("committed", retry["expected_architecture"]["status"], name)
            self.assertEqual(1, retry["expected_architecture"]["architecture"]["detachment_count"],
                             name)

    def test_every_workload_reclaims_all_allocations(self):
        for case in self.document["scenarios"]:
            final = case["operations"][-1]["expected_architecture"]["architecture"]
            geometry = case["geometry"]
            self.assertEqual([], final["identity_equivalence_groups"], case["name"])
            self.assertEqual([], final["backing_sharing_groups"], case["name"])
            self.assertEqual(0, final["live_allocations"], case["name"])
            self.assertEqual(0, final["live_words"], case["name"])
            self.assertEqual(geometry["logical_words"], final["free_words"], case["name"])
            self.assertEqual([[0, geometry["logical_words"]]], final["free_extents"], case["name"])
            self.assertEqual(geometry["identifier_count"], final["free_identifier_count"],
                             case["name"])
            self.assertEqual([], final["resident_pages"], case["name"])


if __name__ == "__main__":
    unittest.main()
