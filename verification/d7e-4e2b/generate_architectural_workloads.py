#!/usr/bin/env python3
"""Emit deterministic internal COW/ownership workloads, separate from semantics."""

from __future__ import annotations

import argparse
import json
from collections import Counter
from pathlib import Path
from typing import Any

from model import (
    ALL_TYPES,
    BACKING_HEADER_WORDS,
    BOOL_TYPE,
    FailureReason,
    INTEGER_TYPES,
    PrimitiveArrayHeapModel,
    ResourceFailure,
    TRIT_TYPE,
    TYPE_BY_NAME,
)


DEFAULT_GEOMETRY = {
    "logical_words": 4096,
    "page_words": 729,
    "physical_frames": 64,
    "identifier_count": 256,
}


def _values_and_changes(value_type: Any) -> tuple[list[Any], tuple[Any, Any, Any]]:
    if value_type.category == "integer":
        maximum = (3**value_type.width - 1) // 2
        return [0, maximum], (maximum, -maximum, 0)
    if value_type.category == "trit":
        return [0, 1], (1, -1, 0)
    if value_type.category == "bool":
        return [False, True], (True, False, False)
    if value_type.category == "char":
        return ["A", "B"], ("B", "A", "A")
    raise AssertionError(value_type.category)


def _type_workload(value_type: Any, fixed: bool) -> dict[str, Any]:
    values, changes = _values_and_changes(value_type)
    operations = [
        {"op": "create", "name": "a", "type": value_type.name,
         "values": values, "capacity": 4, "fixed": fixed, "label": "create"},
        {"op": "alias", "destination": "b", "source": "a", "label": "ordinary_alias"},
        {"op": "snapshot", "destination": "saved", "source": "a", "label": "independent_snapshot"},
        {"op": "write", "name": "b", "index": 0, "value": changes[0],
         "label": "first_shared_write"},
        {"op": "write", "name": "a", "index": 1, "value": changes[1],
         "label": "repeated_value_change_1"},
        {"op": "write", "name": "b", "index": 0, "value": changes[2],
         "label": "repeated_value_change_2"},
        {"op": "release", "name": "saved", "label": "release_snapshot"},
        {"op": "release", "name": "b", "label": "release_alias"},
        {"op": "release", "name": "a", "label": "release_final_alias"},
    ]
    return {
        "name": f"type-cow-{value_type.name}",
        "element_type": value_type.name,
        "array_policy": {"capacity": 4, "fixed": fixed},
        "operations": operations,
    }


def _capacity_workloads() -> list[dict[str, Any]]:
    cases = []
    for fixed in (False, True):
        for capacity in (0, 1, 3):
            name = f"zero-length-{('fixed' if fixed else 'dynamic')}-capacity-{capacity}"
            cases.append({
                "name": name,
                "element_type": "ti<2>",
                "array_policy": {"capacity": capacity, "fixed": fixed},
                "operations": [
                    {"op": "create", "name": "a", "type": "ti<2>", "values": [],
                     "capacity": capacity, "fixed": fixed, "label": "create_empty"},
                    {"op": "snapshot", "destination": "saved", "source": "a",
                     "label": "snapshot_empty"},
                    {"op": "release", "name": "a", "label": "release_source"},
                    {"op": "release", "name": "saved", "label": "release_snapshot"},
                ],
            })
    return cases


def _same_value_workloads() -> list[dict[str, Any]]:
    cases = []
    for fixed in (False, True):
        cases.append({
            "name": f"same-value-write-{('fixed' if fixed else 'dynamic')}",
            "element_type": "ti<3>",
            "array_policy": {"capacity": 3, "fixed": fixed},
            "operations": [
                {"op": "create", "name": "a", "type": "ti<3>", "values": [1, 2],
                 "capacity": 3, "fixed": fixed, "label": "create"},
                {"op": "snapshot", "destination": "saved", "source": "a",
                 "label": "share_backing"},
                {"op": "write", "name": "a", "index": 0, "value": 1,
                 "label": "same_value_write"},
                {"op": "release", "name": "a", "label": "release_source"},
                {"op": "release", "name": "saved", "label": "release_snapshot"},
            ],
        })
    return cases


def _invalid_workloads() -> list[dict[str, Any]]:
    invalid_cases = (
        (INTEGER_TYPES[0], [0], 2),
        (TRIT_TYPE, [0], 2),
        (BOOL_TYPE, [False], 1),
    )
    cases = []
    for value_type, values, invalid_value in invalid_cases:
        cases.append({
            "name": f"invalid-value-{value_type.name}",
            "element_type": value_type.name,
            "array_policy": {"capacity": 2, "fixed": False},
            "operations": [
                {"op": "create", "name": "a", "type": value_type.name, "values": values,
                 "capacity": 2, "fixed": False, "label": "create"},
                {"op": "snapshot", "destination": "saved", "source": "a",
                 "label": "share_backing"},
                {"op": "write", "name": "a", "index": 0, "value": invalid_value,
                 "label": "reject_invalid_value", "_expected_failure": "invalid_value"},
                {"op": "release", "name": "a", "label": "release_source"},
                {"op": "release", "name": "saved", "label": "release_snapshot"},
            ],
        })

    cases.append({
        "name": "out-of-bounds-operations",
        "element_type": "ti<2>",
        "array_policy": {"capacity": 3, "fixed": False},
        "operations": [
            {"op": "create", "name": "a", "type": "ti<2>", "values": [1],
             "capacity": 3, "fixed": False, "label": "create"},
            {"op": "snapshot", "destination": "saved", "source": "a",
             "label": "share_backing"},
            {"op": "write", "name": "a", "index": -1, "value": 0,
             "label": "reject_negative_index", "_expected_failure": "out_of_bounds"},
            {"op": "write", "name": "a", "index": 1, "value": 0,
             "label": "reject_length_index", "_expected_failure": "out_of_bounds"},
            {"op": "read", "name": "a", "index": -1,
             "label": "reject_negative_read", "_expected_failure": "out_of_bounds"},
            {"op": "read", "name": "a", "index": 1,
             "label": "reject_length_read", "_expected_failure": "out_of_bounds"},
            {"op": "release", "name": "a", "label": "release_source"},
            {"op": "release", "name": "saved", "label": "release_snapshot"},
        ],
    })
    return cases


def _resource_workloads() -> list[dict[str, Any]]:
    return [
        {
            "name": "logical-exhaustion-retry",
            "element_type": "ti<2>",
            "geometry": {"logical_words": 16, "page_words": 8, "physical_frames": 4,
                         "identifier_count": 16},
            "operations": [
                {"op": "create", "name": "a", "type": "ti<2>", "values": [1],
                 "capacity": 2, "fixed": False, "label": "create"},
                {"op": "snapshot", "destination": "saved", "source": "a", "label": "snapshot"},
                {"op": "reserve_external", "name": "filler", "words": 6, "label": "fill_logical_memory"},
                {"op": "write", "name": "a", "index": 0, "value": 2,
                 "label": "logical_failure", "_expected_failure": FailureReason.LOGICAL_EXHAUSTION.value},
                {"op": "release_external", "name": "filler", "label": "free_logical_memory"},
                {"op": "write", "name": "a", "index": 0, "value": 2, "label": "retry"},
                {"op": "release", "name": "a", "label": "release_source"},
                {"op": "release", "name": "saved", "label": "release_snapshot"},
            ],
        },
        {
            "name": "physical-frame-exhaustion-retry",
            "element_type": "ti<3>",
            "geometry": {"logical_words": 64, "page_words": 8, "physical_frames": 3,
                         "identifier_count": 16},
            "operations": [
                {"op": "create", "name": "a", "type": "ti<3>", "values": [1, 2, 3, 4, 5],
                 "capacity": 5, "fixed": False, "label": "create"},
                {"op": "snapshot", "destination": "saved", "source": "a", "label": "snapshot"},
                {"op": "reserve_external", "name": "separator", "words": 3, "label": "reserve_separator"},
                {"op": "reserve_external", "name": "frame", "words": 1, "label": "reserve_frame"},
                {"op": "write_external", "name": "frame", "offset": 0, "value": 1,
                 "label": "occupy_last_frame"},
                {"op": "write", "name": "a", "index": 0, "value": 9,
                 "label": "physical_failure", "_expected_failure": FailureReason.PHYSICAL_FRAME_EXHAUSTION.value},
                {"op": "release_external", "name": "separator", "label": "release_separator"},
                {"op": "release_external", "name": "frame", "label": "release_frame"},
                {"op": "write", "name": "a", "index": 0, "value": 9, "label": "retry"},
                {"op": "release", "name": "a", "label": "release_source"},
                {"op": "release", "name": "saved", "label": "release_snapshot"},
            ],
        },
        {
            "name": "identifier-exhaustion-retry",
            "element_type": "ti<2>",
            "geometry": {"logical_words": 64, "page_words": 8, "physical_frames": 8,
                         "identifier_count": 4},
            "operations": [
                {"op": "reserve_external", "name": "scratch", "words": 1, "label": "consume_identifier"},
                {"op": "create", "name": "a", "type": "ti<2>", "values": [1],
                 "capacity": 2, "fixed": False, "label": "create"},
                {"op": "snapshot", "destination": "saved", "source": "a", "label": "snapshot"},
                {"op": "write", "name": "a", "index": 0, "value": 3,
                 "label": "identifier_failure", "_expected_failure": FailureReason.IDENTIFIER_EXHAUSTION.value},
                {"op": "release_external", "name": "scratch", "label": "free_identifier"},
                {"op": "write", "name": "a", "index": 0, "value": 3, "label": "retry"},
                {"op": "release", "name": "a", "label": "release_source"},
                {"op": "release", "name": "saved", "label": "release_snapshot"},
            ],
        },
        {
            "name": "fragmentation-retry",
            "element_type": "ti<2>",
            "geometry": {"logical_words": 32, "page_words": 8, "physical_frames": 8,
                         "identifier_count": 32},
            "operations": [
                {"op": "reserve_external", "name": "left", "words": 5, "label": "reserve_left"},
                {"op": "reserve_external", "name": "joiner", "words": 1, "label": "reserve_joiner"},
                {"op": "reserve_external", "name": "middle", "words": 5, "label": "reserve_middle"},
                {"op": "reserve_external", "name": "right", "words": 1, "label": "reserve_right"},
                {"op": "create", "name": "a", "type": "ti<2>", "values": [1],
                 "capacity": 2, "fixed": False, "label": "create"},
                {"op": "snapshot", "destination": "saved", "source": "a", "label": "snapshot"},
                {"op": "reserve_external", "name": "guard1", "words": 4, "label": "reserve_guard1"},
                {"op": "reserve_external", "name": "guard2", "words": 6, "label": "reserve_guard2"},
                {"op": "release_external", "name": "left", "label": "free_left_extent"},
                {"op": "release_external", "name": "middle", "label": "free_middle_extent"},
                {"op": "write", "name": "a", "index": 0, "value": 4,
                 "label": "fragmentation_failure", "_expected_failure": FailureReason.FRAGMENTATION.value},
                {"op": "release_external", "name": "joiner", "label": "coalesce_extents"},
                {"op": "write", "name": "a", "index": 0, "value": 4, "label": "retry"},
                {"op": "release", "name": "a", "label": "release_source"},
                {"op": "release", "name": "saved", "label": "release_snapshot"},
                {"op": "release_external", "name": "right", "label": "release_right"},
                {"op": "release_external", "name": "guard1", "label": "release_guard1"},
                {"op": "release_external", "name": "guard2", "label": "release_guard2"},
            ],
        },
    ]


def _apply(heap: PrimitiveArrayHeapModel, operation: dict[str, Any]) -> None:
    op = operation["op"]
    if op == "create":
        heap.create(operation["name"], TYPE_BY_NAME[operation["type"]], operation["values"],
                    operation["capacity"], operation["fixed"])
    elif op == "alias":
        heap.alias(operation["destination"], operation["source"])
    elif op == "snapshot":
        heap.snapshot(operation["destination"], operation["source"])
    elif op == "write":
        heap.write(operation["name"], operation["index"], operation["value"])
    elif op == "read":
        heap.read(operation["name"], operation["index"])
    elif op == "release":
        heap.release(operation["name"])
    elif op == "reserve_external":
        heap.reserve_external(operation["name"], operation["words"])
    elif op == "write_external":
        heap.write_external(operation["name"], operation["offset"], operation["value"])
    elif op == "release_external":
        heap.release_external(operation["name"])
    else:
        raise AssertionError(f"Unknown abstract operation: {op}")


def _groups(mapping: dict[str, Any]) -> list[list[str]]:
    groups: dict[Any, list[str]] = {}
    for name, handle in mapping.items():
        groups.setdefault(handle, []).append(name)
    return sorted((sorted(names) for names in groups.values()), key=lambda names: names[0])


def _architecture_state(heap: PrimitiveArrayHeapModel) -> dict[str, Any]:
    identity_groups = _groups(heap.names)
    name_to_backing = {name: heap.backing_handle(name) for name in heap.names}
    backing_groups = _groups(name_to_backing)
    identity_counts = {
        group[0]: heap.identity_reference_count(group[0]) for group in identity_groups
    }
    backing_counts = {
        group[0]: heap.backing_owner_count(group[0]) for group in backing_groups
    }
    array_metadata = {}
    for name in sorted(heap.names):
        backing = name_to_backing[name]
        allocation = heap.allocations[backing]
        signed_tag = heap.words.get(allocation.start + 3, 0)
        array_metadata[name] = {
            "type": allocation.value_type.name,
            "length": heap._length(name),
            "capacity": heap.capacity(name),
            "fixed": signed_tag < 0,
            "signed_tag": signed_tag,
        }
    allocation_counts = Counter(item.kind for item in heap.allocations.values())
    return {
        "identity_equivalence_groups": identity_groups,
        "backing_sharing_groups": backing_groups,
        "identity_reference_counts": identity_counts,
        "backing_owner_counts": backing_counts,
        "array_metadata": array_metadata,
        "detachment_count": heap.detachment_count,
        "allocation_counts": dict(sorted(allocation_counts.items())),
        "live_allocations": heap.live_count,
        "live_words": heap.live_words,
        "free_words": sum(size for _, size in heap.free_extents),
        "free_extents": [list(extent) for extent in heap.free_extents],
        "free_identifier_count": len(heap.free_identifiers),
        "resident_frame_count": len(heap.resident_pages),
        "resident_pages": sorted(heap.resident_pages),
    }


def _failure_class(error: Exception) -> str:
    if isinstance(error, ResourceFailure):
        return error.reason.value
    if isinstance(error, ValueError):
        return "invalid_value"
    if isinstance(error, IndexError):
        return "out_of_bounds"
    raise error


def _run_scenario(scenario: dict[str, Any]) -> dict[str, Any]:
    geometry = {**DEFAULT_GEOMETRY, **scenario.get("geometry", {})}
    heap = PrimitiveArrayHeapModel(**geometry)
    operation_results = []
    for source_operation in scenario["operations"]:
        operation = dict(source_operation)
        expected_failure = operation.pop("_expected_failure", None)
        before = heap.fingerprint()
        try:
            _apply(heap, operation)
        except (ResourceFailure, ValueError, IndexError) as error:
            actual_failure = _failure_class(error)
            if expected_failure != actual_failure:
                raise AssertionError(
                    f"{scenario['name']}:{operation.get('label', operation['op'])}: "
                    f"expected {expected_failure}, got {actual_failure}"
                ) from error
            if heap.fingerprint() != before:
                raise AssertionError("Rejected operation changed architectural state") from error
            expected = {
                "status": "rejected",
                "failure_class": actual_failure,
                "state_preserved": True,
            }
        else:
            if expected_failure is not None:
                raise AssertionError(
                    f"{scenario['name']}:{operation.get('label', operation['op'])}: "
                    f"expected failure {expected_failure}"
                )
            expected = {"status": "committed", "failure_class": None, "state_preserved": None}

        heap.check_invariants()
        expected["architecture"] = _architecture_state(heap)
        operation_results.append({**operation, "expected_architecture": expected})

    final = _architecture_state(heap)
    if final["live_allocations"] != 0 or final["live_words"] != 0 or final["resident_pages"]:
        raise AssertionError(f"Scenario does not fully reclaim allocations: {scenario['name']}")
    return {
        **{key: value for key, value in scenario.items() if key != "operations"},
        "geometry": geometry,
        "operations": operation_results,
    }


def generate_document() -> dict[str, Any]:
    scenarios = []
    for index, value_type in enumerate(ALL_TYPES):
        scenarios.append(_type_workload(value_type, fixed=(index % 2 == 0)))
    scenarios.extend(_capacity_workloads())
    scenarios.extend(_same_value_workloads())
    scenarios.extend(_invalid_workloads())
    scenarios.extend(_resource_workloads())

    rendered_scenarios = [_run_scenario(scenario) for scenario in scenarios]
    return {
        "schema": "triad.primitive-array-cow.architecture-workload.v1",
        "purpose": "internal ownership/COW expectations; not language semantics or a VM ABI",
        "semantic_baseline": "workloads_output.json",
        "same_value_shared_write_policy": "detach_on_every_successful_write",
        "scenario_count": len(rendered_scenarios),
        "operation_count": sum(len(scenario["operations"]) for scenario in rendered_scenarios),
        "scenarios": rendered_scenarios,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="write JSON to a new file")
    parser.add_argument("--summary", action="store_true", help="print counts only")
    args = parser.parse_args()
    document = generate_document()
    if args.summary:
        print(f"scenarios={document['scenario_count']}")
        print(f"operations={document['operation_count']}")
        print(f"resource_failure_scenarios={sum('exhaustion' in case['name'] or case['name'] == 'fragmentation-retry' for case in document['scenarios'])}")
        print(f"same_value_scenarios={sum(case['name'].startswith('same-value-write-') for case in document['scenarios'])}")
        return
    rendered = json.dumps(document, ensure_ascii=True, indent=2) + "\n"
    if args.output is None:
        print(rendered, end="")
        return
    with args.output.open("x", encoding="utf-8", newline="\n") as stream:
        stream.write(rendered)
    print(f"Wrote {document['scenario_count']} scenarios / {document['operation_count']} operations to {args.output}")


if __name__ == "__main__":
    main()
