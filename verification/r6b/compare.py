"""Compare all portable results, ignoring platform-specific executable hashes."""
import json
from pathlib import Path
import sys

def read(path):
    report = json.loads(Path(path).read_text())
    rows = report["cases"]
    if report["caseCount"] != 127 or len(rows) != 127 or len({r["name"] for r in rows}) != 127:
        raise ValueError("Incomplete corpus")
    return {r["name"]: r for r in rows}

a, b = map(read, sys.argv[1:])
diff = sorted(k for k in a.keys() | b.keys() if a.get(k) != b.get(k))
if diff:
    raise SystemExit(f"Different cases: {diff}")
print("PASS 127 matching source and assembly hashes, budgets, interpreter and simulator results")
