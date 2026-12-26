#!/usr/bin/env python3
"""Generate isolated deterministic M1D-V1 guest and source workloads."""

from __future__ import annotations

import argparse
import json
import random
import sys
from pathlib import Path
from typing import Any


ROOT = Path(__file__).resolve().parent
REPO = ROOT.parents[1]
BASELINE = REPO / "verification" / "d7e-4e4cd"
sys.path.insert(0, str(BASELINE))

from generate_live_differential import (  # noqa: E402
    PAGE_WORDS,
    PHYSICAL_FRAMES,
    _operations_for_type,
    _scenario,
    _wire_value,
)
from model import (  # noqa: E402
    BOOL,
    CHAR,
    FLOAT_18_9,
    FLOAT_21_6,
    INTEGER_TYPES,
    REGISTERED_SCALAR_TYPES,
    STRING,
    TRIT,
    FloatValue,
    HeapModel,
    Reject,
    _float_bounds,
)


SEED = 20261223
TYPE_BY_NAME = {item.name: item for item in REGISTERED_SCALAR_TYPES}


def _wire_scenario(typ: Any, operations: list[dict[str, Any]],
                   name: str, geometry: dict[str, int]) -> dict[str, Any]:
    return _scenario(name, typ, geometry, operations)


def _candidate_value(typ: Any, rng: random.Random) -> Any:
    if typ.category == "integer":
        limit = (3**typ.parameter - 1) // 2
        candidates = [0, 1, -1, limit, -limit]
        return rng.choice(candidates)
    if typ.category == "trit":
        return rng.choice([-1, 0, 1])
    if typ.category == "bool":
        return bool(rng.randrange(2))
    if typ.category == "char":
        return rng.choice(["A", "B", "😀"])
    precision, exponent_width = typ.parameter
    _, _, emin, _ = _float_bounds(precision, exponent_width)
    if rng.randrange(5) == 0:
        return FloatValue.zero(precision, exponent_width)
    return FloatValue.finite(precision, exponent_width, rng.choice([-3, -1, 1, 3]), emin)


def _seeded_guest_scenario(typ: Any, seed: int,
                           geometry: dict[str, int]) -> dict[str, Any]:
    rng = random.Random(seed)
    probe = HeapModel(**geometry)
    operations: list[dict[str, Any]] = []

    def apply(operation: dict[str, Any]) -> None:
        op = operation["op"]
        if op == "create":
            probe.create_array(operation["name"], typ, operation["values"],
                               operation["capacity"], operation["fixed"])
        elif op == "alias":
            probe.alias(operation["destination"], operation["source"])
        elif op == "snapshot":
            probe.snapshot(operation["destination"], operation["source"])
        elif op == "write":
            probe.write(operation["name"], operation["index"], operation["value"])
        elif op == "read":
            probe.read(operation["name"], operation["index"])
        elif op == "push_many":
            probe.push_many(operation["destination"], operation["source"],
                            operation["policy"])
        elif op == "pop_many":
            probe.pop_many(operation["source"], operation["destination"],
                           operation["count"])
        elif op == "slice":
            probe.slice(operation["source"], operation["destination"],
                        operation["start"], operation["count"])
        elif op == "concat":
            probe.concat(operation["left"], operation["right"],
                         operation["destination"])
        else:
            raise AssertionError(f"unhandled generated operation {op}")
        probe.check_invariants()

    initial = [
        {"op": "create", "name": "a",
         "values": [_candidate_value(typ, rng), _candidate_value(typ, rng)],
         "capacity": 4, "fixed": False},
        {"op": "alias", "destination": "alias", "source": "a"},
        {"op": "snapshot", "destination": "saved", "source": "a"},
        {"op": "create", "name": "incoming",
         "values": [_candidate_value(typ, rng)], "capacity": 2, "fixed": False},
    ]
    for operation in initial:
        apply(operation)
        operations.append(operation)

    for step in range(12):
        names = sorted(probe.names)
        source = rng.choice(names)
        length, _ = probe.length_capacity(source)
        option = rng.randrange(6)
        if option == 0 and length:
            operation = {
                "op": "write", "name": source, "index": rng.randrange(length),
                "value": _candidate_value(typ, rng),
            }
        elif option == 1 and length:
            operation = {"op": "read", "name": source, "index": rng.randrange(length)}
        elif option == 2:
            destination = f"alias_{step}"
            operation = {"op": "alias", "source": source, "destination": destination}
        elif option == 3:
            destination = f"slice_{step}"
            start = rng.randrange(length + 1)
            operation = {
                "op": "slice", "source": source, "destination": destination,
                "start": start, "count": rng.randrange(length - start + 1),
            }
        elif option == 4:
            destination = f"tail_{step}"
            operation = {
                "op": "pop_many", "source": source, "destination": destination,
                "count": rng.randrange(length + 1),
            }
        else:
            destination = f"joined_{step}"
            right = rng.choice(names)
            operation = {
                "op": "concat", "left": source, "right": right,
                "destination": destination,
            }
        try:
            apply(operation)
        except Reject:
            continue
        operations.append(operation)

    for name in sorted(probe.names):
        operation = {"op": "release", "name": name}
        probe.release(name)
        operations.append(operation)
    probe.check_invariants()
    if probe.allocations:
        raise AssertionError("seeded guest model leaked allocations")

    return _wire_scenario(
        typ, operations, f"seed-{seed}-{typ.name}", geometry)


def _literal(typ: Any, value: Any) -> str:
    if typ.category == "bool":
        return "true" if value else "false"
    if typ.category == "char":
        return "'" + value + "'"
    if typ.category == "string":
        return json.dumps(value, ensure_ascii=True)
    if typ.category == "float":
        return f"{value:.1f}"
    return str(value)


def _safe_source_values(typ: Any, rng: random.Random) -> tuple[Any, ...]:
    if typ.category in ("trit", "integer") and (
        typ.category == "trit" or typ.parameter == 1
    ):
        domain = [-1, 0, 1]
    elif typ.category == "integer":
        limit = (3**typ.parameter - 1) // 2
        domain = [0, 1, 2, -1, -2, limit, -limit]
    elif typ.category == "bool":
        domain = [False, True]
    elif typ.category == "char":
        domain = ["A", "B", "C", "D", "E", "F", "G", "H"]
    elif typ.category == "string":
        domain = ["A", "B", "C", "D", "E", "F", "G", "H"]
    else:
        domain = [1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0]
    return tuple(rng.choice(domain) for _ in range(8))


def _source_workload(typ: Any, profile: str, seed: int) -> dict[str, Any]:
    rng = random.Random(seed)
    values = _safe_source_values(typ, rng)
    first, second, third, fourth, mutate_a, mutate_b, mutate_c, mutate_d = values
    if typ.category == "string":
        type_name = "string"
    else:
        type_name = typ.name

    visible = {
        "a": ([first, second] if profile == "default" else
              [mutate_d, mutate_b, third]),
        "alias": [mutate_d, mutate_b, third],
        "saved": [first, second],
        "incoming": [third, fourth],
        "suffix": [fourth],
        "sliced": [mutate_a, mutate_b],
        "joined": [mutate_a, mutate_b, fourth],
        "copied": [mutate_c, mutate_b, fourth],
        "deep": [mutate_a, mutate_d, fourth],
        "method_copy": [mutate_a, mutate_b, mutate_c],
        "method_deep": [mutate_d, mutate_b, fourth],
    }

    selectors = [
        ("a", 0), ("saved", 0), ("alias", 2), ("suffix", 0), ("sliced", 1),
        ("joined", 2), ("copied", 0), ("deep", 1), ("method_copy", 2),
        ("method_deep", 0),
    ]

    def scalar_oracle(value: Any) -> Any:
        if typ.category == "string":
            return {"text": value[0]}
        if typ.category == "char":
            return {"text": value}
        if typ.category == "float":
            precision, exponent_width = typ.parameter
            maximum = (3**precision - 1) // 2
            exponent = 0
            significand = int(value) * 3 ** (precision - 1 - exponent)
            while significand > maximum:
                exponent += 1
                significand = int(value) * 3 ** (precision - 1 - exponent)
            return _wire_value(
                typ, FloatValue.finite(
                    precision, exponent_width, significand, exponent))
        return value

    outputs = [
        {
            "expression": f"{name}[{index}]" +
                ("[0]" if typ.category == "string" else ""),
            "return_type": "char" if typ.category == "string" else type_name,
            "expected": scalar_oracle(visible[name][index]),
            "expected_literal": _literal(
                CHAR if typ.category == "string" else typ,
                visible[name][index][0] if typ.category == "string"
                else visible[name][index]),
        }
        for name, index in selectors
    ]
    source_template = f"""
func main() -> __RESULT_TYPE__ {{
    var a: [{type_name}] = [{_literal(typ, first)}, {_literal(typ, second)}];
    var alias: [{type_name}] = a;
    let saved: [{type_name}] = a;
    var incoming: [{type_name}] = [{_literal(typ, third)}, {_literal(typ, fourth)}];
    alias[0] = {_literal(typ, mutate_a)};
    alias[1] = {_literal(typ, mutate_b)};
    alias.push(incoming);
    var suffix: [{type_name}] = alias.pop(1);
    var sliced: [{type_name}] = alias.slice(0, 2);
    var joined: [{type_name}] = sliced + suffix;
    var copied: [{type_name}] := joined;
    var deep: [{type_name}] ::= joined;
    var method_copy: [{type_name}] = joined.copy();
    var method_deep: [{type_name}] = joined.deepCopy();
    copied[0] = {_literal(typ, mutate_c)};
    deep[1] = {_literal(typ, mutate_d)};
    method_copy[2] = {_literal(typ, mutate_c)};
    method_deep[0] = {_literal(typ, mutate_d)};
    alias[0] = {_literal(typ, mutate_c)};
    alias[0] = {_literal(typ, mutate_d)};
    return __OUTPUT__;
}}
""".strip()
    return {
        "name": f"source-{profile}-{typ.name}-{seed}",
        "profile": profile,
        "element_type": typ.name,
        "seed": seed,
        "operations": [
            "assignment", "snapshot", "explicit_copy", "deep_copy", "push_many",
            "pop_many", "slice", "concat", "same_identity_write", "repeat_write",
        ],
        "source_template": source_template,
        "outputs": outputs,
        "expected": {"arrays": visible},
    }


def _string_workload(geometry: dict[str, int]) -> dict[str, Any]:
    model = HeapModel(**geometry)
    x = None
    y = None
    operations: list[dict[str, str]] = []
    milestones: list[dict[str, Any]] = []

    def record(stage: str) -> None:
        model.check_invariants()
        arrays: dict[str, Any] = {}
        for name in sorted(model.names):
            identity, backing, _, element_type = model._resolve_identity(name)
            arrays[name] = {
                "identity_references": model.identity_refcount(name),
                "backing_owners": model._backing_owners(backing),
                "signed_tag": model._header_int(backing, 3),
                "length": model.length_capacity(name)[0],
                "capacity": model.length_capacity(name)[1],
                "values": [
                    model._string_text(value) if value is not None else None
                    for value in model._values(backing, element_type)
                ],
            }
        milestones.append({
            "stage": stage,
            "string_references": {
                "x": model._string_refcount(x)
                    if x is not None and x in model.allocations else 0,
                "y": model._string_refcount(y)
                    if y is not None and y in model.allocations else 0,
            },
            "identity_equivalence_groups": model.identity_groups(),
            "backing_sharing_groups": model.backing_groups(),
            "arrays": arrays,
            "live_allocations": len(model.allocations),
            "live_words": model.live_words,
        })

    def operation(name: str, action: Any) -> None:
        action()
        operations.append({"operation": name})
        record(name)

    def create_x() -> None:
        nonlocal x
        x = model.new_string("X")
        if x is None:
            raise AssertionError("The guest string workload requires a nonempty string.")

    def create_y() -> None:
        nonlocal y
        y = model.new_string("Y")
        if y is None:
            raise AssertionError("The guest string workload requires a nonempty string.")

    operation("new_string_x", create_x)
    operation("new_string_y", create_y)
    operation("create_empty_array", lambda: model.create_array(
        "a", STRING, [None, None], 2, False))
    operation("store_x_at_0", lambda: model.write("a", 0, x))
    operation("store_x_at_1", lambda: model.write("a", 1, x))
    operation("alias_a", lambda: model.alias("alias", "a"))
    operation("snapshot_a", lambda: model.snapshot("saved", "a"))
    operation("store_y_through_alias", lambda: model.write("alias", 0, y))
    operation("release_snapshot", lambda: model.release("saved"))
    operation("release_a", lambda: model.release("a"))
    operation("release_alias", lambda: model.release("alias"))
    operation("release_string_x", lambda: model.release_string_root(x))
    operation("release_string_y", lambda: model.release_string_root(y))
    if model.allocations:
        raise AssertionError("Managed-string guest oracle leaked allocations.")
    return {
        "name": "managed-string-hia-child-multiplicity",
        "geometry": geometry,
        "operations": operations,
        "operation_count": len(operations),
        "milestones": milestones,
    }


def build_workloads(seed: int = SEED) -> dict[str, Any]:
    fixture = json.loads((BASELINE / "vm_differential_workloads.json").read_text())
    base = [scenario for scenario in fixture["scenarios"]
            if scenario["name"].startswith("registered-type-cow-bulk-")]
    if len(base) != len(REGISTERED_SCALAR_TYPES):
        raise AssertionError("Expected one baseline guest scenario per scalar type.")
    geometry = base[0]["geometry"]
    guest_scenarios = list(base)
    seeded = [
        _seeded_guest_scenario(typ, seed + index, geometry)
        for index, typ in enumerate(REGISTERED_SCALAR_TYPES)
    ]
    guest_scenarios.extend(seeded)

    source_types = (*REGISTERED_SCALAR_TYPES,)
    source_scenarios = [
        _source_workload(typ, profile, seed + index)
        for index, typ in enumerate(source_types)
        for profile in ("default", "identity")
    ]
    string_type = type("StringElement", (), {
        "name": "string", "category": "string", "parameter": None,
    })()
    source_scenarios.extend(
        _source_workload(string_type, profile, seed + len(source_types))
        for profile in ("default", "identity")
    )
    guest_operations = sum(len(item["steps"]) for item in guest_scenarios)
    string_workload = _string_workload(geometry)
    return {
        "schema": "triad-m1d-v1-above-heap-v1",
        "seed": seed,
        "baseline": {
            "source": "verification/d7e-4e4cd/vm_differential_workloads.json",
            "scenario_count": len(base),
            "operation_count": sum(len(item["steps"]) for item in base),
        },
        "guest": {
            "scenario_count": len(guest_scenarios),
            "operation_count": guest_operations,
            "scenarios": guest_scenarios,
        },
        "source": {
            "scenario_count": len(source_scenarios),
            "operation_count": sum(len(item["operations"]) for item in source_scenarios),
            "scenarios": source_scenarios,
        },
        "string": string_workload,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seed", type=int, default=SEED)
    parser.add_argument("--output-dir", type=Path, default=ROOT)
    args = parser.parse_args()
    args.output_dir.mkdir(parents=True, exist_ok=True)
    workloads = build_workloads(args.seed)
    for key in ("guest", "source"):
        path = args.output_dir / f"{key}_workloads.json"
        path.write_text(json.dumps(workloads[key], indent=2, ensure_ascii=True) + "\n")
        print(f"{key}: {workloads[key]['scenario_count']} scenarios, "
              f"{workloads[key]['operation_count']} operations -> {path}")
    path = args.output_dir / "string_workload.json"
    path.write_text(json.dumps(workloads["string"], indent=2, ensure_ascii=True) + "\n")
    print(f"string: {workloads['string']['operation_count']} operations -> {path}")


if __name__ == "__main__":
    main()
