#!/usr/bin/env python3
"""Export deterministic HeapModel workloads for the production heap adapter."""

from __future__ import annotations

import json
from pathlib import Path
from typing import Any

from model import (
    INTEGER_TYPES,
    FloatValue,
    HeapModel,
    Reject,
    REGISTERED_SCALAR_TYPES,
    _balanced_digits,
    _float_bounds,
    encode_float_word,
)


ROOT = Path(__file__).resolve().parent
PAGE_WORDS = 729
PHYSICAL_FRAMES = 729


def _trit_text(value: int) -> str:
    return "".join({-1: "-", 0: "0", 1: "+"}[digit]
                   for digit in _balanced_digits(value, 27))


def _wire_value(element_type: Any, value: Any) -> Any:
    if element_type.category == "float":
        if value.is_zero:
            exponent_width = value.exponent_width
            encoded = -((3**exponent_width - 1) // 2) * 3**value.precision
        else:
            encoded = encode_float_word(value)
        return {
            "field_trits": _trit_text(encoded),
            "kind": value.kind,
            "significand": str(value.significand),
            "exponent": value.exponent,
            "format": element_type.name,
        }
    return value


def _is_zero(element_type: Any, value: Any) -> bool:
    return all(word == 0 for word in element_type.encode(value))


def _wire_operation(element_type: Any, operation: dict[str, Any]) -> dict[str, Any]:
    result = dict(operation)
    if operation["op"] == "create":
        result["values"] = [_wire_value(element_type, value)
                            for value in operation["values"]]
    elif operation["op"] == "write":
        result["value"] = _wire_value(element_type, operation["value"])
    return result


def _operations_for_type(element_type: Any) -> list[dict[str, Any]]:
    if element_type.category == "integer":
        values = [-1, 0, 1]
    elif element_type.category == "trit":
        values = [-1, 0, 1]
    elif element_type.category == "bool":
        values = [True, False, True]
    elif element_type.category == "char":
        values = ["A", "\0", "😀"]
    else:
        precision, exponent_width = element_type.parameter
        _, _, minimum_exponent, _ = _float_bounds(precision, exponent_width)
        values = [
            FloatValue.finite(precision, exponent_width, 1, minimum_exponent),
            FloatValue.zero(precision, exponent_width),
            FloatValue.finite(precision, exponent_width, -1, minimum_exponent),
        ]

    return [
        {"op": "create", "name": "a", "values": values[:2],
         "capacity": 8, "fixed": False},
        {"op": "alias", "destination": "alias", "source": "a"},
        {"op": "snapshot", "destination": "saved", "source": "a"},
        {"op": "create", "name": "incoming", "values": [values[2], values[0]],
         "capacity": 2, "fixed": False},
        # A same-value write still detaches shared backing.
        {"op": "write", "name": "a", "index": 0, "value": values[0]},
        # The alias observes this subsequent mutation without another detach.
        {"op": "write", "name": "alias", "index": 1, "value": values[2]},
        {"op": "push_many", "destination": "a", "source": "incoming", "policy": -1},
        {"op": "push_many", "destination": "a", "source": "incoming", "policy": -1},
        {"op": "pop_many", "source": "a", "destination": "tail", "count": 2},
        {"op": "slice", "source": "a", "destination": "part", "start": 1, "count": 2},
        {"op": "concat", "left": "a", "right": "incoming", "destination": "joined"},
        {"op": "release", "name": "alias"},
        {"op": "release", "name": "saved"},
        {"op": "release", "name": "tail"},
        {"op": "release", "name": "part"},
        {"op": "release", "name": "joined"},
        {"op": "release", "name": "a"},
        {"op": "release", "name": "incoming"},
    ]


def _scenario(name: str, element_type: Any, geometry: dict[str, int],
              operations: list[dict[str, Any]]) -> dict[str, Any]:
    heap = HeapModel(
        logical_words=geometry["logical_words"],
        page_words=geometry["page_words"],
        physical_frames=geometry["physical_frames"],
        identifier_count=geometry["identifier_count"],
    )
    external: dict[str, Any] = {}
    steps = []

    for operation in operations:
        model_operation = operation
        result = None
        failure = None
        try:
            op = operation["op"]
            if op == "create":
                heap.create_array(
                    operation["name"], element_type, operation["values"],
                    capacity=operation["capacity"], fixed=operation["fixed"],
                )
            elif op == "alias":
                heap.alias(operation["destination"], operation["source"])
            elif op == "snapshot":
                heap.snapshot(operation["destination"], operation["source"])
            elif op == "write":
                heap.write(operation["name"], operation["index"], operation["value"])
            elif op == "read":
                result = heap.read(operation["name"], operation["index"])
            elif op == "push_many":
                heap.push_many(
                    operation["destination"], operation["source"], operation["policy"])
            elif op == "pop_many":
                heap.pop_many(
                    operation["source"], operation["destination"], operation["count"])
            elif op == "slice":
                heap.slice(
                    operation["source"], operation["destination"],
                    operation["start"], operation["count"],
                )
            elif op == "concat":
                heap.concat(
                    operation["left"], operation["right"], operation["destination"])
            elif op == "release":
                heap.release(operation["name"])
            elif op == "external_alloc":
                external[operation["name"]] = heap.external_extent(
                    operation["name"], operation["words"])
                handle = external[operation["name"]]
                start = heap.allocations[handle].start
                for offset in operation.get("resident_offsets", []):
                    heap._write(start + offset, 1)
            elif op == "external_release":
                heap.release_external(external.pop(operation["name"]))
            else:
                raise ValueError(f"Unknown operation: {op}")
        except Reject as error:
            failure = error.reason

        heap.check_invariants()
        steps.append({
            "operation": _wire_operation(element_type, model_operation),
            "expected_outcome": {
                "success": failure is None,
                "failure": failure,
                "result": None if result is None else _wire_value(element_type, result),
            },
            "expected_architecture": _architecture(heap, element_type),
        })

    if heap.allocations or heap.names or external:
        raise AssertionError(f"Scenario {name} leaked modeled allocations.")
    if heap.metrics.allocated_words != heap.metrics.reclaimed_words:
        raise AssertionError(f"Scenario {name} has an allocation/reclamation imbalance.")
    return {
        "name": name,
        "element_type": element_type.name,
        "geometry": geometry,
        "steps": steps,
        "final": {
            "live_allocations": len(heap.allocations),
            "live_words": heap.live_words,
            "allocated_words": heap.metrics.allocated_words,
            "reclaimed_words": heap.metrics.reclaimed_words,
            "detachment_count": heap.metrics.cow_detachments,
        },
    }


def _architecture(heap: HeapModel, element_type: Any) -> dict[str, Any]:
    arrays = {}
    for name in sorted(heap.names):
        length, capacity = heap.length_capacity(name)
        values = heap._values(heap.backing_handle(name), element_type, length)
        sparse = []
        for index, value in enumerate(values):
            if not _is_zero(element_type, value):
                sparse.append([index, _wire_value(element_type, value)])
        identity = heap.array_identity(name)
        backing = heap.backing_handle(name)
        arrays[name] = {
            "length": length,
            "capacity": capacity,
            "signed_tag": heap._header_int(backing, 3),
            "identity_references": heap.identity_refcount(name),
            "backing_owners": heap.backing_owner_count(name),
            "nonzero_values": sparse,
        }
    return {
        "arrays": arrays,
        "identity_equivalence_groups": heap.identity_groups(),
        "backing_sharing_groups": heap.backing_groups(),
        "live_allocations": len(heap.allocations),
        "live_words": heap.live_words,
        "mapped_pages": len(heap.page_owners),
        "resident_frames": len(heap.resident_pages),
        "free_frames": heap.free_frames,
        "detachment_count": heap.metrics.cow_detachments,
    }


def _resource_scenarios() -> list[dict[str, Any]]:
    tag27 = INTEGER_TYPES[-1]
    cases = []

    cases.append(_scenario(
        "logical-growth-fallback",
        tag27,
        {"logical_words": 22, "page_words": PAGE_WORDS,
         "physical_frames": PHYSICAL_FRAMES, "identifier_count": 64},
        [
            {"op": "create", "name": "a", "values": [7], "capacity": 1, "fixed": False},
            {"op": "snapshot", "destination": "saved", "source": "a"},
            {"op": "create", "name": "incoming", "values": [8], "capacity": 1, "fixed": False},
            {"op": "push_many", "destination": "a", "source": "incoming", "policy": -1},
            {"op": "release", "name": "saved"},
            {"op": "release", "name": "a"},
            {"op": "release", "name": "incoming"},
        ],
    ))

    cases.append(_scenario(
        "severe-fragmentation-retry",
        tag27,
        {"logical_words": 32, "page_words": PAGE_WORDS,
         "physical_frames": PHYSICAL_FRAMES, "identifier_count": 64},
        [
            {"op": "create", "name": "a", "values": [7], "capacity": 1, "fixed": False},
            {"op": "snapshot", "destination": "saved", "source": "a"},
            {"op": "create", "name": "incoming", "values": [8], "capacity": 1, "fixed": False},
            {"op": "external_alloc", "name": "hole_a", "words": 4},
            {"op": "external_alloc", "name": "hole_b", "words": 4},
            {"op": "external_alloc", "name": "hole_c", "words": 4},
            {"op": "external_alloc", "name": "hole_d", "words": 4},
            {"op": "external_release", "name": "hole_a"},
            {"op": "external_release", "name": "hole_c"},
            {"op": "push_many", "destination": "a", "source": "incoming", "policy": -1},
            {"op": "external_release", "name": "hole_b"},
            {"op": "push_many", "destination": "a", "source": "incoming", "policy": -1},
            {"op": "external_release", "name": "hole_d"},
            {"op": "release", "name": "saved"},
            {"op": "release", "name": "a"},
            {"op": "release", "name": "incoming"},
        ],
    ))

    cases.append(_scenario(
        "identifier-exhaustion-retry",
        tag27,
        {"logical_words": 64, "page_words": PAGE_WORDS,
         "physical_frames": PHYSICAL_FRAMES, "identifier_count": 6},
        [
            {"op": "create", "name": "a", "values": [7], "capacity": 1, "fixed": False},
            {"op": "snapshot", "destination": "saved", "source": "a"},
            {"op": "create", "name": "incoming", "values": [8], "capacity": 1, "fixed": False},
            {"op": "external_alloc", "name": "id_blocker", "words": 1},
            {"op": "push_many", "destination": "a", "source": "incoming", "policy": -1},
            {"op": "external_release", "name": "id_blocker"},
            {"op": "push_many", "destination": "a", "source": "incoming", "policy": -1},
            {"op": "release", "name": "saved"},
            {"op": "release", "name": "a"},
            {"op": "release", "name": "incoming"},
        ],
    ))

    cases.append(_scenario(
        "shared-pop-three-identifier-exhaustion-retry",
        tag27,
        {"logical_words": 64, "page_words": PAGE_WORDS,
         "physical_frames": PHYSICAL_FRAMES, "identifier_count": 6},
        [
            {"op": "create", "name": "a", "values": [7, 8, 9], "capacity": 3, "fixed": False},
            {"op": "snapshot", "destination": "saved", "source": "a"},
            {"op": "external_alloc", "name": "id_blocker_a", "words": 1},
            {"op": "external_alloc", "name": "id_blocker_b", "words": 1},
            {"op": "pop_many", "source": "a", "destination": "tail", "count": 1},
            {"op": "external_release", "name": "id_blocker_a"},
            {"op": "external_release", "name": "id_blocker_b"},
            {"op": "pop_many", "source": "a", "destination": "tail", "count": 1},
            {"op": "release", "name": "tail"},
            {"op": "release", "name": "saved"},
            {"op": "release", "name": "a"},
        ],
    ))

    capacity = 2000
    length = 1900
    physical_geometry = {
        "logical_words": PAGE_WORDS * 730,
        "page_words": PAGE_WORDS,
        "physical_frames": PHYSICAL_FRAMES,
        "identifier_count": 32,
    }
    physical_values = [0] * length
    for index, value in ((0, 1), (800, 2), (1400, 3), (1800, 4)):
        physical_values[index] = value
    blocker_words = 724 * PAGE_WORDS
    cases.append(_scenario(
        "physical-payload-preflight-exhaustion-retry",
        tag27,
        physical_geometry,
        [
            {"op": "external_alloc", "name": "frame_blocker", "words": blocker_words,
             "resident_offsets": list(range(0, blocker_words, PAGE_WORDS))},
            {"op": "create", "name": "a", "values": physical_values,
             "capacity": capacity, "fixed": False},
            {"op": "snapshot", "destination": "saved", "source": "a"},
            {"op": "write", "name": "a", "index": 1, "value": 5},
            {"op": "external_release", "name": "frame_blocker"},
            {"op": "write", "name": "a", "index": 1, "value": 5},
            {"op": "release", "name": "saved"},
            {"op": "release", "name": "a"},
        ],
    ))
    return cases


def main() -> None:
    geometry = {
        "logical_words": 4096,
        "page_words": PAGE_WORDS,
        "physical_frames": PHYSICAL_FRAMES,
        "identifier_count": 256,
    }
    scenarios = [
        _scenario(
            f"registered-type-cow-bulk-{element_type.name}",
            element_type,
            geometry,
            _operations_for_type(element_type),
        )
        for element_type in REGISTERED_SCALAR_TYPES
    ]
    scenarios.extend(_resource_scenarios())
    payload = {
        "schema": "d7e-4e4cd-live-differential-v1",
        "model": "verification/d7e-4e4cd/model.py:HeapModel",
        "purpose": "Deterministic expected steps for direct production heap replay.",
        "scenario_count": len(scenarios),
        "operation_count": sum(len(item["steps"]) for item in scenarios),
        "scenarios": scenarios,
    }
    output = ROOT / "vm_differential_workloads.json"
    output.write_text(json.dumps(payload, indent=2, ensure_ascii=True) + "\n")
    print(json.dumps({
        "output": str(output),
        "scenarios": len(scenarios),
        "operations": payload["operation_count"],
        "types": len(REGISTERED_SCALAR_TYPES),
        "seeded_identifier_budget": geometry["identifier_count"],
    }, sort_keys=True))


if __name__ == "__main__":
    main()
