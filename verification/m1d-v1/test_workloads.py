from __future__ import annotations

import json
import unittest

from generate_workloads import SEED, build_workloads


class GeneratedWorkloadTests(unittest.TestCase):
    def test_generation_is_deterministic_and_reuses_all_scalar_baselines(self) -> None:
        first = build_workloads(SEED)
        second = build_workloads(SEED)
        self.assertEqual(first, second)
        self.assertEqual(32, first["baseline"]["scenario_count"])
        self.assertEqual(32, first["guest"]["scenario_count"] - 32)
        self.assertEqual(66, first["source"]["scenario_count"])
        self.assertEqual(66, first["source"]["operation_count"] // 10)
        self.assertEqual(32, len({
            scenario["element_type"]
            for scenario in first["guest"]["scenarios"]
            if scenario["name"].startswith("seed-")
        }))

    def test_source_profiles_preserve_copy_and_identity_expectations(self) -> None:
        workloads = build_workloads(SEED)["source"]["scenarios"]
        by_key = {(item["element_type"], item["profile"]): item for item in workloads}
        self.assertEqual(66, len(by_key))
        for (element_type, _), scenario in by_key.items():
            self.assertEqual(10, len(scenario["outputs"]), element_type)
            self.assertIn("copy", scenario["source_template"])
            self.assertIn("deepCopy", scenario["source_template"])
            self.assertEqual(
                ["assignment", "snapshot", "explicit_copy", "deep_copy",
                 "push_many", "pop_many", "slice", "concat",
                 "same_identity_write", "repeat_write"],
                scenario["operations"],
            )
        for type_name in [f"ti<{width}>" for width in range(1, 28)] + [
            "trit", "bool", "tf<18,9>", "tf<21,6>", "char", "string"
        ]:
            self.assertIn((type_name, "default"), by_key)
            self.assertIn((type_name, "identity"), by_key)

    def test_guest_sequences_use_reproducible_operations_and_final_releases(self) -> None:
        workloads = build_workloads(SEED)["guest"]
        self.assertEqual(workloads["scenario_count"], len(workloads["scenarios"]))
        self.assertEqual(
            workloads["operation_count"],
            sum(len(scenario["steps"]) for scenario in workloads["scenarios"]),
        )
        for scenario in workloads["scenarios"][32:]:
            operations = [step["operation"]["op"] for step in scenario["steps"]]
            self.assertEqual("release", operations[-1])
            self.assertGreaterEqual(len(operations), 16)

    def test_json_round_trip_is_stable(self) -> None:
        data = build_workloads(SEED)
        encoded = json.dumps(data, sort_keys=True, separators=(",", ":"))
        self.assertEqual(data, json.loads(encoded))

    def test_string_guest_oracle_tracks_child_multiplicity_and_reclamation(self) -> None:
        workload = build_workloads(SEED)["string"]
        self.assertEqual(13, workload["operation_count"])
        self.assertEqual(13, len(workload["milestones"]))
        by_stage = {item["stage"]: item for item in workload["milestones"]}
        self.assertEqual({"x": 3, "y": 1},
                         by_stage["store_x_at_1"]["string_references"])
        detached = by_stage["store_y_through_alias"]
        self.assertEqual({"x": 4, "y": 2}, detached["string_references"])
        self.assertEqual([["a", "alias"], ["saved"]],
                         detached["backing_sharing_groups"])
        self.assertEqual(2, by_stage["release_snapshot"]["string_references"]["x"])
        self.assertEqual(0, by_stage["release_string_y"]["live_allocations"])


if __name__ == "__main__":
    unittest.main()
