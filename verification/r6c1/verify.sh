#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
source_dir=${R2R_SOURCE:-"$HOME/Desktop/R2R-current-source"}
binary=${R2R_BINARY:-"$PWD/TestResults/backend/R2R"}
out=$(mktemp -d "${TMPDIR:-/tmp}/triad-r6c1.XXXXXX")
echo "Build and reports in $out"
dotnet build tools/BackendExperiment -c Release
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~NativeRebel6BackendTests|FullyQualifiedName~TernaryBackendTests|FullyQualifiedName~EntryNativeBackendTests|FullyQualifiedName~TriadTargetTests|FullyQualifiedName~TriadTernaryControlTests|FullyQualifiedName~VoidFunctionTests'
python3 -B verification/r6b/build.py "$source_dir" "$out/build"
python3 -B verification/r6b/boundaries.py "$out/build"
python3 -B verification/r6c1/check.py "$out/build" --r2r "$binary"
python3 -B verification/r6b/run.py "$out/build" --r2r "$binary"
if [ "$#" -gt 0 ]; then
    python3 -B verification/r6b/compare.py "$1/r6b-linux.json" "$out/build/results/report.json"
    python3 -B - "$1/pressure-linux.json" "$out/build/pressure/report.json" <<'PY'
import json
from pathlib import Path
import sys
a,b = [json.loads(Path(p).read_text()) for p in sys.argv[1:]]
if len(a) != 22 or a != b:
    raise SystemExit("Pressure case results or assembly differ")
print("PASS 22 matching pressure reports")
PY
fi
echo "Reports in $out/build/pressure and $out/build/results"
