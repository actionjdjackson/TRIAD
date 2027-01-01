#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
source_dir=${R2R_SOURCE:-"$HOME/Desktop/R2R-current-source"}
binary=${R2R_BINARY:-"$PWD/TestResults/backend/R2R"}
out=$(mktemp -d "${TMPDIR:-/tmp}/triad-r6c2c.XXXXXX")
echo "Build and reports in $out"
dotnet build src/TRIAD.Cli -c Release
dotnet build tools/BackendExperiment -c Release
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~R6C2SourceTests|FullyQualifiedName~TriadArrayTests|FullyQualifiedName~NativeRebel6BackendTests|FullyQualifiedName~R6C2BufferTests|FullyQualifiedName~MemoryTests|FullyQualifiedName~EntryNativeBackendTests|FullyQualifiedName~TriadTargetTests|FullyQualifiedName~R2RBackendTests'
python3 -B verification/r6b/build.py "$source_dir" "$out/build"
python3 -B verification/r6b/boundaries.py "$out/build"
python3 -B verification/r6c2c/check.py "$out/build" --r2r "$binary"
python3 -B verification/r6c2c/copies.py "$out/build" --r2r "$binary"
python3 -B verification/r6c2/check.py "$out/build" --r2r "$binary"
python3 -B verification/r6c1/check.py "$out/build" --r2r "$binary"
python3 -B verification/r6b/run.py "$out/build" --r2r "$binary"
if [ "$#" -gt 0 ]; then
    python3 -B verification/r6b/compare.py "$1/r6b-linux.json" "$out/build/results/report.json"
    python3 -B - "$1" "$out/build" <<'PY'
import json
from pathlib import Path
import sys
reference, output = map(Path, sys.argv[1:])
for group, count in [("pressure",22), ("arrays",53), ("source",25), ("copies",7)]:
    a = json.loads((reference / (group+"-linux.json")).read_text())
    b = json.loads((output / group / "report.json").read_text())
    if len(a) != count or a != b:
        raise SystemExit(f"{group} results or assembly differ")
    print(f"PASS {count} matching {group} reports")
PY
fi
echo "Reports and sample assembly in $out/build/source"
