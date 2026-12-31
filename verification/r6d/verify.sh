#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
root=$(mktemp -d "${TMPDIR:-/tmp}/triad-r6d.XXXXXX")
echo "R6D reports under $root"
dotnet build verification/r6d/Oracle.csproj -c Release
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~R6DTests|FullyQualifiedName~FloatTirTests'
TMPDIR="$root" sh verification/r6c3/verify.sh "$@"
set -- "${1:-}" "$root"/triad-r6c3.*/triad-r6c2d.*/build
if [ -n "$1" ]; then
    python3 -B verification/r6d/check.py "$2" "$1/float27-linux.json"
else
    python3 -B verification/r6d/check.py "$2"
fi
echo "Float27 reports and assembly in $2/float27"
