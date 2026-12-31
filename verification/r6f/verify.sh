#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
root=$(mktemp -d "${TMPDIR:-/tmp}/triad-r6f.XXXXXX")
echo "R6F reports under $root"
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~R6FTests'
TMPDIR="$root" sh verification/r6e/verify.sh "$@"
set -- "${1:-}" "$root"/triad-r6e.*/triad-r6d.*/triad-r6c3.*/triad-r6c2d.*/build
if [ -n "$1" ]; then
    python3 -B verification/r6f/check.py "$2" "$1/wide-linux.json"
else
    python3 -B verification/r6f/check.py "$2"
fi
echo "R6F reports and assembly in $2/wide"
