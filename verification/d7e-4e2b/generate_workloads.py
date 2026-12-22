#!/usr/bin/env python3
"""Emit deterministic semantic workloads for a future, separate VM adapter."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Any

from model import ALL_TYPES, EagerOracle


def _initial_values(value_type: Any) -> list[Any]:
    if value_type.category == "integer":
        maximum = (3**value_type.width - 1) // 2
        return [-maximum, 0, maximum]
    if value_type.category == "trit":
        return [-1, 0, 1]
    if value_type.category == "bool":
        return [False, True]
    if value_type.category == "char":
        return ["\0", "A", "😀"]
    raise AssertionError(value_type.category)


def _replacement(value_type: Any, index: int) -> Any:
    if value_type.category == "integer":
        return (3**value_type.width - 1) // 2
    if value_type.category == "trit":
        return -1
    if value_type.category == "bool":
        return index == 0
    if value_type.category == "char":
        return "🧪"
    raise AssertionError(value_type.category)


def _operations(value_type: Any) -> list[dict[str, Any]]:
    initial = _initial_values(value_type)
    final_index = len(initial) - 1
    return [
        {"op": "create", "name": "a", "type": value_type.name,
         "values": initial, "capacity": len(initial) + 2, "fixed": False},
        {"op": "alias", "destination": "b", "source": "a"},
        {"op": "snapshot", "destination": "saved", "source": "a"},
        {"op": "read", "name": "b", "index": 0},
        {"op": "write", "name": "b", "index": 0,
         "value": _replacement(value_type, 0)},
        {"op": "read", "name": "a", "index": 0},
        {"op": "read", "name": "saved", "index": 0},
        {"op": "snapshot", "destination": "second", "source": "saved"},
        {"op": "write", "name": "second", "index": 1,
         "value": _replacement(value_type, 1)},
        {"op": "alias", "destination": "c", "source": "a"},
        {"op": "release", "name": "b"},
        {"op": "write", "name": "c", "index": final_index,
         "value": _replacement(value_type, 2)},
        {"op": "read", "name": "c", "index": final_index},
        {"op": "release", "name": "saved"},
        {"op": "release", "name": "second"},
        {"op": "release", "name": "a"},
        {"op": "release", "name": "c"},
    ]


def _apply(oracle: EagerOracle, operation: dict[str, Any], value_type: Any) -> Any:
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
    raise AssertionError(f"Unknown operation: {op}")


def generate_document() -> dict[str, Any]:
    cases = []
    for value_type in ALL_TYPES:
        oracle = EagerOracle()
        operations = []
        for operation in _operations(value_type):
            result = _apply(oracle, operation, value_type)
            operations.append({
                **operation,
                "expected": {"result": result, "visible": oracle.visible()},
            })
        cases.append({
            "name": value_type.name,
            "type": value_type.name,
            "protected_tag": value_type.protected_tag,
            "protected_model_supported": value_type.protected_tag is not None,
            "operations": operations,
        })
    return {
        "schema": "triad.primitive-array-cow.workload.v1",
        "purpose": "semantic oracle input; not a TRIAD VM ABI",
        "types": [value_type.name for value_type in ALL_TYPES],
        "case_count": len(cases),
        "operation_count": sum(len(case["operations"]) for case in cases),
        "cases": cases,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="write JSON to a new file")
    parser.add_argument("--summary", action="store_true", help="print counts only")
    args = parser.parse_args()
    document = generate_document()
    if args.summary:
        supported = sum(case["protected_model_supported"] for case in document["cases"])
        print(f"types={len(document['types'])}")
        print(f"protected_model_types={supported}")
        print(f"oracle_only_types={len(document['types']) - supported}")
        print(f"cases={document['case_count']}")
        print(f"operations={document['operation_count']}")
        return
    rendered = json.dumps(document, ensure_ascii=True, indent=2) + "\n"
    if args.output is None:
        print(rendered, end="")
        return
    with args.output.open("x", encoding="utf-8", newline="\n") as stream:
        stream.write(rendered)
    print(f"Wrote {document['case_count']} cases / {document['operation_count']} operations to {args.output}")


if __name__ == "__main__":
    main()
