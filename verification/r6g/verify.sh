#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
root=$(mktemp -d "${TMPDIR:-/tmp}/triad-r6g.XXXXXX")
echo "R6G reports under $root"
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~R6GTests'
TMPDIR="$root" sh verification/r6f/verify.sh "$@"
set -- "${1:-}" "$root"/triad-r6f.*/triad-r6e.*/triad-r6d.*/triad-r6c3.*/triad-r6c2d.*/build
if [ -n "$1" ]; then
    python3 -B verification/r6g/check.py "$2" "$root/performance" "$1/performance-linux.json"
else
    python3 -B verification/r6g/check.py "$2" "$root/performance"
fi
echo "R6G paired report and raw logs in $root/performance"
