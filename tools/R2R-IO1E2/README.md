# LANG-IO1E2 — R2R register-entry loader (experimental)

Base: `b83a384804da7fd30cb35410a6a7a9adeec8a78a` (the supplied R2R git archive). The pinned simulator CLI originally accepts one input assembly path; both CPU implementations reset registers and establish stack/return sentinel before fetching the first instruction. This patch adds an opt-in startup input transport to both CPUs, not a debugger, general OS ABI or direct native REBEL-6 assembler/loader. It implements the IO1E1 R2R/RV32I register profile only. No input values are inserted into instructions. The original historical checkout should not be modified.

## Install on a separate detached worktree

From the TRIAD repository root, extract the package to Downloads:

```sh
unzip ~/Downloads/TRIAD-LANG-IO1E2.zip -d ~/Downloads/
BASE=b83a384804da7fd30cb35410a6a7a9adeec8a78a
R2R="$PWD/.external/RV32IToREBEL"
R2R_ENTRY="$PWD/.external/R2R-IO1E2"
PKG="$HOME/Downloads/IO1E2"
git -C "$R2R" worktree add --detach "$R2R_ENTRY" "$BASE"
git -C "$R2R_ENTRY" apply --check "$PKG/R2R-IO1E2.patch"
git -C "$R2R_ENTRY" apply "$PKG/R2R-IO1E2.patch"
git -C "$R2R_ENTRY" diff --check
cmake -S "$R2R_ENTRY/code" -B "$R2R_ENTRY/build" \
  -DCMAKE_CXX_FLAGS='-include cstdint -include algorithm -include climits -include cstring'
cmake --build "$R2R_ENTRY/build" -j 4
```

Run commands sequentially, stopping on failure. The forced includes address old upstream missing standard-library includes on our Linux Clang build; they do not change the startup ABI. Use your native CMake/Clang toolchain. The original checkout and any existing benchmark binaries remain untouched. If the destination already exists, inspect it rather than overwriting it. Record the base revision, patch hash, toolchain versions and binary hash with your experiments. Do not commit a modified upstream checkout as though it were the original reference.

## Run handwritten fixture validation

```sh
python3 -B "$PKG/verify_r2r_entry.py" \
  --r2r "$R2R_ENTRY/build/RV32IToREBEL" \
  --out TestResults/io1e2-fixtures-r1
```

If you know your original simulator binary's path, add `--original-r2r /path/to/original/RV32IToREBEL` to compare legacy output and artifacts exactly. The optional original check is not required for the new-mode fixture tests. Use new output directories for repeat runs.

## Run actual TRIAD-emitted validation (IO1E3 first gate)

After IO1E1 compiles and passes its tests:

```sh
dotnet build src/TRIAD.Cli -c Release
python3 -B "$PKG/verify_r2r_entry.py" \
  --r2r "$R2R_ENTRY/build/RV32IToREBEL" \
  --cli src/TRIAD.Cli/bin/Release/net10.0/triad.dll \
  --out TestResults/io1e2-triad-r1
```

The runner emits each of three TRIAD programs once, invokes R2R for every input, checks both CPU result records and SHA-256 of the `.s`, `.bas`, `.mbo` and `.tas` files. It captures each command, stdout/stderr, return code and expected/observed result. There are 112 valid-transport cases (91 checked-add cases, 11 four-argument cases, 10 trit/bool cases), six rejected malformed transport cases and one legacy smoke test. A process failure is not accepted as an arithmetic trap. Optional original comparison is reported separately. On a missing file, timeout or emitter failure, stop and preserve partial evidence. No expected result depends on the simulator output.

Example manual invocation, from a scratch directory (R2R writes outputs in its current directory):

```sh
"$R2R_ENTRY/build/RV32IToREBEL" /path/to/add.s --entry 3 1
```

For the IO1E1 addition artifact or supplied `fixtures/add.s`, expect `TABI_ENTRY RV32I status=0 value=4` and `TABI_ENTRY REBEL6 status=0 value=4`. For `3 2`, both status=1 value=0; for `5 1`, both status=14 value=0; for `3`, both status=15 value=0. The process itself exits 0 when both simulators finish successfully, even if the guest program reports a semantic rejection. Transport failures exit 2; caught entry simulation failures exit 3; aborts are not semantic results. Do not equate upstream `TEST PASSED` with semantic success; it refers to the ecall wrapper (`a0=0`), while `gp` holds the guest status and `a1` the result.

## Boundaries and limitations

- `--entry` accepts 0–4 strict signed decimal int32 tokens (optional minus; no plus, whitespace, fraction, or exponent). Unused registers are zero. `a0..a3` hold values; `a4` is count. The caller does not supply a fifth value. Type widths and Boolean/trit domains are checked by the guest entry prologue, not the transport. This mode requires the existing `main` symbol and a single ecall followed by return through the simulator sentinel. It has a separate 10,000,000-instruction simulator safety ceiling. It is not intended for arbitrary external RISC-V programs.
- Loading occurs after the existing register reset and before the first instruction. Both cores receive the same raw values. Register flip counters include startup stores, so do not compare these numbers with historical performance evidence. A small unsigned bit-count fix removes signed overflow in RV32I's existing counter for extreme int32 values. The legacy smoke fixture produced identical outputs and generated artifacts on original/patched binaries here; that is not proof of all legacy behavior.
- R2R reassembles/translates on each fresh invocation. The runner verifies invariant emitted file hashes; it does not establish reusing one resident in-memory executable or a direct REBEL-6 machine-code image. The translated REBEL simulator executes instruction objects and this revision does not emit a REBEL machine-code object in this path. Some translated operations remain binary-compatible instructions. Direct `emit-native` REBEL-6 execution is a separate gate.
- Locally compiled and tested on Linux Clang against the supplied archive, with handwritten fixture assembly only. The C# SDK is unavailable here; actual TRIAD emission, direct native REBEL-6 execution, hardware, ARM64 and TernaryVM execution are not verified by this package. No floats, text, arrays, or general physical memory ABI are added here. No public research ranking is changed.
