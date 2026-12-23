#!/usr/bin/env python3
"""Generate deterministic randomized results and growth-policy cost tables."""

from __future__ import annotations

import argparse
import csv
import json
from dataclasses import asdict
from pathlib import Path

from growth_analysis import simulate_growth
from model import ALL_MODEL_TYPES, run_randomized_scenarios


STRATEGIES = (
    "exact-fit-research",
    "double",
    "adaptive-3x-2x-1.5x",
)


def build_growth_rows() -> list[dict[str, object]]:
    single_appends = [1] * 96
    short_tail = [1] * 9
    mixed_batches = [7, 1, 13, 2, 9, 3, 17, 1, 11, 4, 19, 2]
    rows = []
    for element_type in ALL_MODEL_TYPES:
        for workload_name, batches in (
            ("single-appends", single_appends),
            ("short-tail", short_tail),
            ("mixed-batches", mixed_batches),
        ):
            for strategy in STRATEGIES:
                result = simulate_growth(
                    strategy,
                    element_type.width_words,
                    batches,
                    initial_length=4,
                    initial_capacity=4,
                    logical_budget_words=1 << 20,
                )
                rows.append({
                    "element_type": element_type.name,
                    "category": element_type.category,
                    "registered": element_type.registered,
                    "element_width_words": element_type.width_words,
                    "workload": workload_name,
                    **asdict(result),
                })
    return rows


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--scenarios", type=int, default=30_000)
    parser.add_argument("--seed", type=int, default=20260622)
    parser.add_argument(
        "--output-dir", type=Path, default=Path(__file__).resolve().parent)
    args = parser.parse_args()
    if args.scenarios < 1:
        parser.error("--scenarios must be positive")
    args.output_dir.mkdir(parents=True, exist_ok=True)

    randomized = run_randomized_scenarios(args.scenarios, args.seed)
    growth_rows = build_growth_rows()
    payload = {
        "checkpoint": "D7E-4E4CD",
        "model": "independent-protected-array-reference-model",
        "scenario_seed": args.seed,
        "randomized": randomized,
        "growth_policy_comparison": {
            "rows": len(growth_rows),
            "strategies": list(STRATEGIES),
            "research_only_strategy": "exact-fit-research",
            "scope": (
                "modeled word and capacity costs; no host timing, frame, "
                "fragmentation, or managed-string child payload cost"
            ),
        },
        "limitations": [
            "No live differential connection to the production VM is included.",
            "Multiword cells are synthetic, unregistered test types only.",
            "The exact-fit comparator is analytical and is not a production policy.",
        ],
    }

    json_path = args.output_dir / "results.json"
    json_path.write_text(json.dumps(payload, indent=2, sort_keys=True) + "\n")
    csv_path = args.output_dir / "growth_policy_comparison.csv"
    with csv_path.open("w", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(growth_rows[0]))
        writer.writeheader()
        writer.writerows(growth_rows)
    print(json.dumps({
        "results_json": str(json_path),
        "growth_csv": str(csv_path),
        "randomized_scenarios": randomized["scenarios"],
        "seed": randomized["seed"],
        "completed_operations": randomized["completed_operations"],
        "rejected_operations": randomized["rejected_operations"],
        "fragmented_layout_scenarios": randomized["fragmented_layout_scenarios"],
        "cleanup_allocation_balance": (
            randomized["metrics_sum"]["allocated_words"] ==
            randomized["metrics_sum"]["reclaimed_words"]
        ),
    }, sort_keys=True))


if __name__ == "__main__":
    main()
