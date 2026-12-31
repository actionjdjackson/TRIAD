#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
root=$(mktemp -d "${TMPDIR:-/tmp}/triad-r6c3.XXXXXX")
echo "R6C3 reports under $root"
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~R6C3Tests'
TMPDIR="$root" sh verification/r6c2d/verify.sh "$@"
if [ "$#" -gt 0 ]; then
    python3 -B verification/r6c3/check.py "$root"/triad-r6c2d.*/build "$1/dynamic-linux.json"
else
    python3 -B verification/r6c3/check.py "$root"/triad-r6c2d.*/build
fi
