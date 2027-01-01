#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
root=$(mktemp -d "${TMPDIR:-/tmp}/triad-r6e.XXXXXX")
echo "R6E reports under $root"
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~R6ETests|FullyQualifiedName~ComplexTirTests'
TMPDIR="$root" sh verification/r6d/verify.sh "$@"
set -- "${1:-}" "$root"/triad-r6d.*/triad-r6c3.*/triad-r6c2d.*/build
if [ -n "$1" ]; then
    python3 -B verification/r6e/check.py "$2" "$1/complex-linux.json"
else
    python3 -B verification/r6e/check.py "$2"
fi
echo "Complex reports and assembly in $2/complex"
