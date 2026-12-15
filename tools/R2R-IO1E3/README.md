# LANG-IO1E3 — direct REBEL-6 assembly execution (experimental)

## Scope and provenance

Base R2R revision: `b83a384804da7fd30cb35410a6a7a9adeec8a78a`. Apply the included, unchanged IO1E2 loader patch first, then the incremental IO1E3 patch. No TRIAD C# modifications required beyond the earlier IO1E1 emitter. Neither the historical R2R checkout nor the working IO1E2 checkout should be changed. This package is for trusted compiler-generated or controlled fixture assembly; the upstream parser is not hardened against arbitrary malformed text and can abort. Keep experimental simulator sources separate from production tools.

The new `--native-entry` route parses native `.tas` assembly, resolves labels in the existing REBEL6 assembler, and executes the resulting instruction objects in its CPU without invoking the RV32I translator. It adds missing add/subtract, comparison and negate semantics; direct-mode ADDI.T and LI.T obey the 24-trit word range. The old simulator's translated route is retained. The exit convention is TRIAD-specific semihosting (`a7=93`, `a0=a2`, `a2=status`, `a1=result` at ECALL.T), not an implementation of privilege-level architectural trap entry. Input registers a0..a3 are int32 transport values, a4 count; guest prologue checks declared ranges and count. Inputs are independent of assembly. The supported language profile remains up to four bool/trit/ti<1..12> inputs, scalar operations within the existing native emitter's limits. No memory, float, text or array ABI is added here. Only a restricted register/branch/exit subset is accepted, not arbitrary REBEL-6 assembly.

Instruction arithmetic and comparison are based on the pinned Workbench ISA reference: https://github.com/aiunderstand/ternary-workbench/blob/4ed77bb8f2123a1556ae6f321a1f7e7c41286a62/docs/rebel6-isa.md . Add/subtract wrap modulo 3^24; TRIAD's guest range checks enforce narrower checked types. The simulator is an adapted older instruction-object execution engine, not a cycle-accurate or fully ISA-conformant processor. No native machine-code fetch/decode or hardware execution is claimed. Optional Workbench encoding/round-trip verification is separate from executing the assembly; it does not execute the encoded words. This runner assembles the same source on each invocation and checks unchanged source SHA-256; it does not reuse one resident image. Do not use these runs as performance comparisons.

## Install (new worktree)

From the TRIAD repository root, with IO1E1 already applied:

```sh
unzip ~/Downloads/TRIAD-LANG-IO1E3.zip -d ~/Downloads/
BASE=b83a384804da7fd30cb35410a6a7a9adeec8a78a
R2R="$PWD/.external/RV32IToREBEL"
NATIVE="$PWD/.external/R2R-IO1E3"
PKG="$HOME/Downloads/IO1E3"
git -C "$R2R" worktree add --detach "$NATIVE" "$BASE"
git -C "$NATIVE" apply --check "$PKG/R2R-IO1E2.patch"
git -C "$NATIVE" apply "$PKG/R2R-IO1E2.patch"
git -C "$NATIVE" apply --check "$PKG/R2R-IO1E3.patch"
git -C "$NATIVE" apply "$PKG/R2R-IO1E3.patch"
git -C "$NATIVE" diff --check
cmake -S "$NATIVE/code" -B "$NATIVE/build" \
  -DCMAKE_CXX_FLAGS='-include cstdint -include algorithm -include climits -include cstring'
cmake --build "$NATIVE/build" -j 4
```

Stop on any failed command. Do not overwrite existing worktrees or results. The forced includes accommodate old upstream omissions. Use native CMake and your native C++ compiler. Preserve the patch set and record the source revision and toolchain.

## Run

```sh
python3 -B "$PKG/verify_native_entry.py" \
  --r2r "$NATIVE/build/RV32IToREBEL" \
  --out TestResults/io1e3-fixtures-r1

dotnet build src/TRIAD.Cli -c Release
python3 -B "$PKG/verify_native_entry.py" \
  --r2r "$NATIVE/build/RV32IToREBEL" \
  --cli src/TRIAD.Cli/bin/Release/net10.0/triad.dll \
  --out TestResults/io1e3-triad-r1
```

In compiler mode all six programs are freshly emitted once with `emit-native --register-entry`; no fallback to handwritten assembly is permitted. The six compiled cases cover checked addition, four-argument arithmetic, trit/bool validation, negation, three-way comparison and lazy selection results. Target: 238/238 semantic probes, four handwritten full-width word tests, fourteen negative transport/assembly/exit tests. Lazy cases test observable result/overflow, not a trace-based proof of evaluation count. The simulator prints `TABI_NATIVE REBEL6 status=... value=...` and opcode counts; process exit zero means successful simulation, not necessarily successful guest arithmetic. Nonzero exit is never accepted as a guest arithmetic trap. The four low-level tests and fourteen negatives are independent fixtures in either mode.

Optional encoding gate: add `--workbench-dll /absolute/path/to/TernaryWorkbench.Cli.dll` to the compiler-mode command using a fresh output directory. The runner calls the same `rebel6 asm -` and `rebel6 dis -` interfaces as IO1E1, checks 32-trit words and exact reassembly, and records hashes. If the pinned assembler rejects a program, preserve the failure; do not silently skip it. This optional gate was not executed here.

Manual invocation:

```sh
dotnet src/TRIAD.Cli/bin/Release/net10.0/triad.dll \
  emit-native "$PKG/fixtures/add.triad" --register-entry > /tmp/io1e3-add.tas
"$NATIVE/build/RV32IToREBEL" /tmp/io1e3-add.tas --native-entry 3 1
"$NATIVE/build/RV32IToREBEL" /tmp/io1e3-add.tas --native-entry 3 2
"$NATIVE/build/RV32IToREBEL" /tmp/io1e3-add.tas --native-entry 5 1
```

Expected `(status,value)` pairs: `(0,4)`, `(1,0)`, `(14,0)`. A single argument should report `(15,0)`. The file must not change between invocations. Output includes executed `.t` instruction counts; no RV32I translation is performed in this mode.

## Regression of IO1E2

The included unchanged E2 runner exercises both translated CPUs:

```sh
python3 -B "$PKG/r2r-regression/verify_r2r_entry.py" \
  --r2r "$NATIVE/build/RV32IToREBEL" \
  --original-r2r "$PWD/.external/R2R-IO1E2/build/RV32IToREBEL" \
  --out TestResults/io1e3-r2r-regression-r1
```

Expected 112/112 and unchanged legacy fixture output. Optional `--cli` can exercise the translated TRIAD path as before. Preserve original benchmark results.

## Authoring verification

Built the actual uploaded R2R source plus E2/E3 patches on Linux using GCC 14.2.0. Executed 238/238 handwritten native semantic probes, 4/4 word-boundary tests, 14/14 rejection tests. E2 translated regression passed 112/112 (224 CPU observations); all 112 old recorded fixture outputs and hashes matched exactly, and legacy comparison with the E2 binary passed. .NET SDK/Workbench unavailable in this environment: actual fresh TRIAD-emitted native assembly and Workbench encoding remain local acceptance gates. The native-mode C# frontend/backend code is unchanged. Physical hardware and execution of encoded machine words remain out of scope.
