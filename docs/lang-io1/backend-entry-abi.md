# LANG-IO1E1 — Experimental physical entry profiles (TABI draft 0.1)

Status: authored for local build/test, not verified native execution. Retains LANG-IO1A v0.2 logical ABI and all historical Track B evidence. This is a TRIAD startup convention, NOT a claim to implement the upstream REBEL-6 general-purpose ABI, nor an FFI or operating system ABI. Legacy backend routes still reject parameterized entry by default. Each new route is explicitly opt-in. Use unannotated TRIAD source (select the target through the explicit CLI command/option), or TIR with `--tir`: existing source `@target(...)` annotations validate through the legacy backend before these opt-in options are considered.

## Capability boundaries

| Route | New entry profile | Execution transport | Remaining work |
|---|---|---|---|
| TIR interpreter | All v0.2 value and one-dimensional array types | existing typed API / CLI | regression evidence |
| Native REBEL-6 `--register-entry` | up to four bool, trit, ti<1..12> | loader/debugger sets registers before `main` | assemble, verify compatible simulator register injection and execute |
| R2R/RV32I `--register-entry` | same scalar inputs, no buffer operations in this experimental route | loader supplies x10..x14 before `main` | translate, verify startup register injection in both simulators and execute |
| TernaryVM `--monitor-entry` | same scalar inputs | existing SYS 1 integer input from monitor stdin | run image and regression tests |
| macOS ARM64 `--native-entry` | all v0.2 value and array inputs, existing NativeAOT-supported body operations/returns | argv, same exact text and JSON decoding as interpreter | build native binary and run smoke/regression tests |
| Legacy ARM64 C11/LLVM/Clang routes | parameterless only | unchanged | separate native C/FFI ABI, if desired |

The first scalar profile deliberately shares a small domain across three targets. It is not the maximum hardware integer width. Do not infer float/text/array entry support from a backend's existing support for internal operations. NativeAOT uses exact software ternary floats; it does not claim ternary hardware arithmetic on ARM64.

## Register profile: TABI-Register-0.1

Target: existing pinned native REBEL-6 emitter profile with sufficient extended registers, and the existing RV32I/R2R standalone emitter. No commitment to all newer REBEL hart layouts. The external loader starts at `main` (or native `_start` alias), provides appropriate stack/environment for the existing emitter, and initializes:

* a0..a3 (x10..x13 on RV32I): signed mathematical integer argument payloads, declaration order. bool is 0/1, trit is -1/0/+1. Unused slots should be zero.
* a4 (x14): declared invocation argument count (0..4). This is a custom startup header, not the fifth argument of the upstream C calling convention.

The generated program checks count, then each full incoming value against declared bounds before body execution. Input-register homes are disjoint from the incoming bank. No user value is a compiler immediate, and no executable code is patched by the caller. Input setup does not decrement the TIR instruction budget. Hardware instruction counts include the prologue. The caller/loader must actually initialize every slot; zero is a legitimate argument, not evidence of initialization. No text parsing is provided at the raw register boundary.

Preserve the existing experimental result convention: direct REBEL-6 a2=status, a1=value, a0=status for exit semihosting; R2R/RV32I gp=status, a1=value, existing ecall exit wrapper. These are the legacy project-specific conventions, not the newer upstream ABI (whose gp role may differ). Status 0 success; 1 arithmetic overflow; existing execution trap codes unchanged. New status 14 input range, 15 argument count, zero result on failure. This is a standalone start/exit profile, not a callee-preserved register convention for ordinary external function calls.

Emit a fixed artifact once:

```
dotnet src/TRIAD.Cli/bin/Release/net10.0/triad.dll emit-native /tmp/add.triad --register-entry > /tmp/add.tas
dotnet src/TRIAD.Cli/bin/Release/net10.0/triad.dll emit-r2r /tmp/add.triad --register-entry > /tmp/add.s
```

For `func main(a: ti<2>, b: ti<2>) -> ti<2> { return a+b; }`, require the same artifact to execute all of these cases after a fresh reset and loader initialization:

| a4 | a0 | a1 | expected status | expected result |
|---:|---:|---:|---:|---:|
| 2 | 3 | 1 | 0 | 4 |
| 2 | -4 | 4 | 0 | 0 |
| 2 | 3 | 2 | 1 | 0 |
| 2 | 5 | 1 | 14 | 0 |
| 2 | 1 | -5 | 14 | 0 |
| 1 | 3 | 1 | 15 | 0 |

Also test all 81 operand pairs, distinct bool/trit domain checks, four ordered inputs, unused invalid input, loop parameters and register pressure. Record assembler and simulator hashes/revisions, exact register setup, output registers and unchanged machine artifact hash. Assembly acceptance is not execution evidence. Test the pinned external tools before relying on a register setter. Public Workbench currently documents R2R remote debugging ([README](https://github.com/aiunderstand/ternary-workbench), [ABI](https://github.com/aiunderstand/ternary-workbench/blob/master/docs/rebel6-abi.md)), but the older pinned R2R revision b83a384804da7fd30cb35410a6a7a9adeec8a78a and Workbench revision 4ed77bb8f2123a1556ae6f321a1f7e7c41286a62 are distinct from current upstream documentation. Keep them unchanged. If no compatible loader exists, add a separately versioned loader/debugger adapter or investigate a newer pinned simulator in a separate checkout. Do not insert the input values as `li` instructions or change the image per case and call that native runtime input.

## TernaryVM monitor profile

Compile with `--monitor-entry` and run the serialized image normally. The input record is a signed decimal count line followed by that many signed decimal value lines; bool is 0/1. Use a fresh VM per run. The monitor's existing SYS 1 parses signed decimal values into one 27-trit word; malformed, missing or beyond-word transport inputs are status 16, while values fitting a word but not the declared type are status 14. Count mismatch is 15. The VM exits via SYS 3 with its semantic code; the existing VM CLI prints `EXIT code=N` and maps nonzero VM exit to OS exit 1. Extra lines after the declared record are not consumed. This is a framed monitor stream, not general argv, a byte wire format, or full IO1D type semantics. No new opcode, image version or memory handle representation. The normal image execution path still checks arithmetic traps as before.

```
dotnet run --project tools/TernaryVm -c Release -- compile /tmp/add.triad -o /tmp/add.tvm --monitor-entry
printf '2\n3\n1\n' | dotnet run --project tools/TernaryVm -c Release -- run /tmp/add.tvm
printf '2\n3\n2\n' | dotnet run --project tools/TernaryVm -c Release -- run /tmp/add.tvm
```

## ARM64 NativeAOT profile

`triad build program.triad --target MacOS_ARM64 --native-entry -o executable` emits and compiles direct TIR control flow to a standalone macOS ARM64 binary. No interpreter or TRIAD compiler is embedded. The compiled signature drives `EntryArgumentText.ParseSignature` and `EntryBinding.Prepare` with the same budgeted `MemoryState` used for body execution. All v0.2 entry types are intended to work, including exact ternary floats, text and one-dimensional arrays. NativeAOT resources embed the existing parsers and binder; no source path or source recompile is required at invocation. The default 1,000,000 Unicode scalar budget applies, with cell/allocation limits set at build time. Use normal OS argv (no extra `--` separator needed). Native process diagnostics remain human-readable. Existing NativeAOT execution statuses 1..13 preserved; construction 14 range, 15 count, 16 parse, 17 other input failure (stderr preserves exact code). This differs from interpreter CLI process codes by design, avoiding a conflict with existing native status 2 for execution limit. `emit-csharp --native-entry` emits source only; use `build` or the exported project API for runtime files.

No source-language register width or encoding is tied to ARM64's binary floating point. AOT runtime performs exact software ternary arithmetic. Future targets need separately specified float representation, text descriptors, array length/element representation, memory region bounds, ownership/lifetimes, stack alignment and target-specific loader services. A physical buffer descriptor must not permit unchecked raw handles into interpreter/runtime memory. Validate shape, bounds and all elements before execution; copy ownership as in v0.2. Defer borrowed buffers and external array results until their ownership semantics are designed.

## Verification gates

Run `dotnet test`, the historical IO1D CLI suite, and `tests/cli/verify_io1e.py --arm64 --out TestResults/io1e-r1` after building TRIAD.Cli and TernaryVm Release. Optional `--workbench-dll` checks native assembly encodings but does not execute the native REBEL program. Preserve original baseline and use fresh evidence directories. No claim of hardware execution or benchmark improvement until actual runtime tests pass. Review source and toolchain changes before publication. Do not merge the experimental routes until their support status is accurately documented.
