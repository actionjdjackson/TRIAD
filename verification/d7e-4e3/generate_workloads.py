"""Generate deterministic, separate semantic and architectural float-array suites."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Any

from float_model import (
    AllocationFailure,
    FloatArrayArchitectureModel,
    FloatArraySemanticOracle,
    FloatEncoding,
    FloatFormat,
)


FORMATS = (
    FloatFormat(2, 2),
    FloatFormat(18, 9),
    FloatFormat(21, 6),
    FloatFormat(20, 9),
    FloatFormat(28, 9),
    FloatFormat(256, 9),
)


def samples(fmt: FloatFormat) -> dict[str, FloatEncoding]:
    h = fmt.maximum_significand
    l = fmt.minimum_normal_significand
    emin = fmt.minimum_exponent
    emax = fmt.maximum_exponent
    return {
        "zero": FloatEncoding.zero(fmt),
        "minimum_positive_subnormal": FloatEncoding.finite(fmt, 1, emin),
        "minimum_negative_subnormal": FloatEncoding.finite(fmt, -1, emin),
        "maximum_positive_subnormal": FloatEncoding.finite(fmt, l - 1, emin),
        "minimum_positive_normal": FloatEncoding.finite(fmt, l, emin),
        "maximum_positive_finite": FloatEncoding.finite(fmt, h, emax),
        "maximum_negative_finite": FloatEncoding.finite(fmt, -h, emax),
        "positive_infinity": FloatEncoding.infinity(fmt, 1),
        "negative_infinity": FloatEncoding.infinity(fmt, -1),
        "nan": FloatEncoding.nan(fmt),
    }


def _float_cow_operations(fmt: FloatFormat, fixed: bool) -> list[dict[str, Any]]:
    value = samples(fmt)
    initial = [
        value["zero"],
        value["minimum_positive_subnormal"],
        value["minimum_negative_subnormal"],
        value["maximum_positive_subnormal"],
        value["minimum_positive_normal"],
        value["maximum_positive_finite"],
        value["maximum_negative_finite"],
        value["positive_infinity"],
        value["negative_infinity"],
        value["nan"],
    ]
    return [
        {"op": "create", "name": "a", "format": fmt, "values": initial,
         "capacity": len(initial) + 2, "fixed": fixed},
        {"op": "alias", "destination": "b", "source": "a"},
        {"op": "snapshot", "destination": "frozen", "source": "a"},
        {"op": "write", "name": "b", "index": 0, "value": value["zero"],
         "note": "same encoded zero; shared-backing write still detaches"},
        {"op": "write", "name": "a", "index": 1,
         "value": value["maximum_positive_subnormal"]},
        {"op": "write", "name": "b", "index": 2,
         "value": value["maximum_negative_finite"]},
        {"op": "snapshot", "destination": "copy", "source": "a"},
        {"op": "write", "name": "copy", "index": 3,
         "value": value["minimum_negative_subnormal"]},
        {"op": "read", "name": "frozen", "index": 1},
        {"op": "release", "name": "b"},
        {"op": "release", "name": "frozen"},
        {"op": "release", "name": "a"},
        {"op": "release", "name": "copy"},
    ]


def _semantic_zero_operations(fmt: FloatFormat, capacity: int, fixed: bool) -> list[dict[str, Any]]:
    return [
        {"op": "create", "name": "empty", "format": fmt, "values": [],
         "capacity": capacity, "fixed": fixed},
        {"op": "alias", "destination": "same", "source": "empty"},
        {"op": "snapshot", "destination": "copy", "source": "empty"},
        {"op": "release", "name": "same"},
        {"op": "release", "name": "empty"},
        {"op": "release", "name": "copy"},
    ]


def _jsonable(value: Any) -> Any:
    if isinstance(value, FloatFormat):
        return value.as_json()
    if isinstance(value, FloatEncoding):
        return value.as_json()
    if isinstance(value, dict):
        return {key: _jsonable(item) for key, item in value.items() if key != "note"}
    if isinstance(value, (tuple, list)):
        return [_jsonable(item) for item in value]
    return value


def _run_semantic_case(case_id: str, operations: list[dict[str, Any]]) -> dict[str, Any]:
    oracle = FloatArraySemanticOracle()
    results = []
    for operation in operations:
        op = operation["op"]
        result = None
        if op == "create":
            oracle.create(operation["name"], operation["format"], operation["values"],
                          operation["capacity"], operation["fixed"])
        elif op == "alias":
            oracle.alias(operation["destination"], operation["source"])
        elif op == "snapshot":
            oracle.snapshot(operation["destination"], operation["source"])
        elif op == "write":
            oracle.write(operation["name"], operation["index"], operation["value"])
        elif op == "read":
            result = oracle.read(operation["name"], operation["index"]).as_json()
        elif op == "release":
            oracle.release(operation["name"])
        else:
            raise AssertionError(f"Unknown semantic operation: {op}")
        results.append({
            "operation": _jsonable(operation),
            "expected_observable": {
                "result": result,
                "visible_arrays": oracle.visible(),
            },
        })
    return {"case": case_id, "steps": results}


def generate_semantic_workloads() -> dict[str, Any]:
    cases = []
    for index, fmt in enumerate(FORMATS):
        cases.append(_run_semantic_case(
            f"cow-{fmt.name}", _float_cow_operations(fmt, fixed=(index % 2 == 0))))
    for capacity, fixed in ((0, True), (1, False), (4, True), (4, False)):
        cases.append(_run_semantic_case(
            f"zero-length-cap{capacity}-{'fixed' if fixed else 'growable'}",
            _semantic_zero_operations(FloatFormat(18, 9), capacity, fixed)))
    return {
        "schema": "triad.float-array.semantic.v1",
        "description": "Observable values only; no tags, backing groups, counters, or COW assumptions.",
        "formats": [fmt.as_json() for fmt in FORMATS],
        "cases": cases,
    }


def _execute_architecture_operation(
    model: FloatArrayArchitectureModel, operation: dict[str, Any],
) -> Any:
    op = operation["op"]
    if op == "create":
        model.create(operation["name"], operation["format"], operation["values"],
                     operation["capacity"], operation["fixed"])
    elif op == "alias":
        model.alias(operation["destination"], operation["source"])
    elif op == "snapshot":
        model.snapshot(operation["destination"], operation["source"])
    elif op == "write":
        model.write(operation["name"], operation["index"], operation["value"])
    elif op == "read":
        return model.read(operation["name"], operation["index"])
    elif op == "release":
        model.release(operation["name"])
    elif op == "reserve_external":
        model.reserve_external(operation["name"], operation["words"])
    elif op == "write_external":
        model.write_external(operation["name"], operation["offset"], operation["value"])
    elif op == "release_external":
        model.release_external(operation["name"])
    else:
        raise AssertionError(f"Unknown architectural operation: {op}")
    return None


def _run_architecture_case(case_id: str, operations: list[dict[str, Any]],
                           geometry: dict[str, int]) -> dict[str, Any]:
    model = FloatArrayArchitectureModel(**geometry)
    steps = []
    for specification in operations:
        operation = {key: value for key, value in specification.items()
                     if key != "expected_failure"}
        expected_failure = specification.get("expected_failure")
        before = model.fingerprint()
        try:
            _execute_architecture_operation(model, operation)
        except AllocationFailure as error:
            if expected_failure != error.reason:
                raise AssertionError(
                    f"{case_id}: expected failure {expected_failure}, got {error.reason}") from error
            if model.fingerprint() != before:
                raise AssertionError(f"{case_id}: failed allocation changed modeled state.")
            outcome = {"success": False, "failure": error.reason, "state_preserved": True}
        except IndexError:
            if expected_failure != "index_out_of_bounds":
                raise
            if model.fingerprint() != before:
                raise AssertionError(f"{case_id}: invalid index changed modeled state.")
            outcome = {
                "success": False, "failure": "index_out_of_bounds", "state_preserved": True,
            }
        except ValueError:
            if expected_failure != "invalid_value":
                raise
            if model.fingerprint() != before:
                raise AssertionError(f"{case_id}: invalid value changed modeled state.")
            outcome = {"success": False, "failure": "invalid_value", "state_preserved": True}
        else:
            if expected_failure is not None:
                raise AssertionError(f"{case_id}: expected {expected_failure}, operation succeeded.")
            outcome = {"success": True}
        steps.append({
            "operation": _jsonable(operation),
            "expected_outcome": outcome,
            "expected_architecture": model.architecture_state(),
        })
    return {
        "case": case_id,
        "geometry": geometry,
        "steps": steps,
        "final_reclamation": {
            "live_allocations": model.live_allocations,
            "live_words": model.live_words,
            "resident_frame_count": len(model.resident_pages),
            "detachment_count": model.detachment_count,
        },
    }


def _format_architecture_case(fmt: FloatFormat, fixed: bool) -> list[dict[str, Any]]:
    return _float_cow_operations(fmt, fixed)


def _zero_architecture_case(fmt: FloatFormat, capacity: int, fixed: bool) -> list[dict[str, Any]]:
    return [
        {"op": "create", "name": "empty", "format": fmt, "values": [],
         "capacity": capacity, "fixed": fixed},
        {"op": "alias", "destination": "same", "source": "empty"},
        {"op": "snapshot", "destination": "copy", "source": "empty"},
        {"op": "release", "name": "same"},
        {"op": "release", "name": "empty"},
        {"op": "release", "name": "copy"},
    ]


def _resource_scenarios() -> list[dict[str, Any]]:
    fmt = FloatFormat(18, 9)
    change = FloatEncoding.finite(
        fmt, fmt.minimum_normal_significand, fmt.minimum_exponent)
    initial = [FloatEncoding.finite(fmt, 1, fmt.minimum_exponent)]
    base = [
        {"op": "create", "name": "a", "format": fmt, "values": initial,
         "capacity": 2, "fixed": False},
        {"op": "snapshot", "destination": "frozen", "source": "a"},
    ]

    logical_geometry = {
        "logical_words": 16, "page_words": 8, "physical_frames": 4, "identifier_count": 32,
    }
    logical_ops = [
        *base,
        {"op": "reserve_external", "name": "scratch", "words": 1},
        {"op": "write", "name": "a", "index": 0, "value": change,
         "expected_failure": "logical_exhaustion"},
        {"op": "release_external", "name": "scratch"},
        {"op": "write", "name": "a", "index": 0, "value": change},
        {"op": "release", "name": "a"},
        {"op": "release", "name": "frozen"},
    ]

    identifier_geometry = {
        "logical_words": 64, "page_words": 8, "physical_frames": 8, "identifier_count": 4,
    }
    identifier_ops = [
        *base,
        {"op": "reserve_external", "name": "scratch", "words": 1},
        {"op": "write", "name": "a", "index": 0, "value": change,
         "expected_failure": "identifier_exhaustion"},
        {"op": "release_external", "name": "scratch"},
        {"op": "write", "name": "a", "index": 0, "value": change},
        {"op": "release", "name": "a"},
        {"op": "release", "name": "frozen"},
    ]

    physical_geometry = {
        "logical_words": 128, "page_words": 8, "physical_frames": 3, "identifier_count": 32,
    }
    physical_ops = [
        *base,
        {"op": "reserve_external", "name": "scratch", "words": 14},
        {"op": "write_external", "name": "scratch", "offset": 8, "value": 1},
        {"op": "write", "name": "a", "index": 0, "value": change,
         "expected_failure": "physical_frame_exhaustion"},
        {"op": "release_external", "name": "scratch"},
        {"op": "write", "name": "a", "index": 0, "value": change},
        {"op": "release", "name": "a"},
        {"op": "release", "name": "frozen"},
    ]
    return [
        {"case": "transaction-logical-exhaustion-retry", "geometry": logical_geometry,
         "operations": logical_ops},
        {"case": "transaction-identifier-exhaustion-retry", "geometry": identifier_geometry,
         "operations": identifier_ops},
        {"case": "transaction-physical-frame-exhaustion-retry", "geometry": physical_geometry,
         "operations": physical_ops},
    ]


def generate_architecture_workloads() -> dict[str, Any]:
    cases = []
    for index, fmt in enumerate(FORMATS):
        operations = _format_architecture_case(fmt, fixed=(index % 2 == 0))
        value = samples(fmt)
        length = len(operations[0]["values"])
        mismatched_format = FloatFormat(21, 6) if fmt == FloatFormat(18, 9) else FloatFormat(18, 9)
        operations = operations[:3] + [
            {"op": "write", "name": "a", "index": length, "value": FloatEncoding.zero(fmt),
             "expected_failure": "index_out_of_bounds"},
            {"op": "write", "name": "a", "index": -1, "value": value["zero"],
             "expected_failure": "index_out_of_bounds"},
            {"op": "write", "name": "a", "index": 0,
             "value": FloatEncoding.zero(mismatched_format),
             "expected_failure": "invalid_value"},
        ] + operations[3:]
        cases.append(_run_architecture_case(
            f"cow-{fmt.name}", operations,
            {"logical_words": 8192, "page_words": 729, "physical_frames": 64,
             "identifier_count": 128}))

    for capacity, fixed in ((0, True), (1, False), (4, True), (4, False)):
        cases.append(_run_architecture_case(
            f"zero-length-cap{capacity}-{'fixed' if fixed else 'growable'}",
            _zero_architecture_case(FloatFormat(18, 9), capacity, fixed),
            {"logical_words": 64, "page_words": 8, "physical_frames": 8,
             "identifier_count": 16}))

    cases.extend(_run_architecture_case(
        scenario["case"], scenario["operations"], scenario["geometry"])
        for scenario in _resource_scenarios())
    return {
        "schema": "triad.float-array.architecture.v1",
        "description": (
            "Reference expectations for identity/backing ownership and COW. "
            "For unregistered formats element_words is only a dense-field lower-bound model."
        ),
        "format_registry": [
            {**fmt.as_json(), "existing_protected_tag": fmt.protected_tag,
             "element_words_assumption": fmt.minimum_packed_words}
            for fmt in FORMATS
        ],
        "same_value_shared_write_policy": "detach",
        "identity_header_words": 2,
        "backing_header_words": 4,
        "cases": cases,
    }


def _write_json(path: Path, document: dict[str, Any]) -> None:
    path.write_text(json.dumps(document, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--suite", choices=("all", "semantic", "architecture"), default="all")
    args = parser.parse_args()
    directory = Path(__file__).resolve().parent
    if args.suite in ("all", "semantic"):
        _write_json(directory / "semantic_workloads.json", generate_semantic_workloads())
    if args.suite in ("all", "architecture"):
        _write_json(directory / "architecture_workloads.json", generate_architecture_workloads())


if __name__ == "__main__":
    main()
