# Direct native REBEL-6 emission

`NativeRebel6Backend.Emit` lowers validated TIR directly to native `.T` instructions. It does not pass through RV32I or R2R. The target is the Workbench ISA/assembler at revision `4ed77bb8f2123a1556ae6f321a1f7e7c41286a62` of [aiunderstand/ternary-workbench](https://github.com/aiunderstand/ternary-workbench/tree/4ed77bb8f2123a1556ae6f321a1f7e7c41286a62).

**Experimental execution.** R6B compares scalar programs on a modified R2R simulator.
[R6C1](verification/r6c1/README.md) adds bounded spills and tests under register pressure.
The historical Workbench encoding results below cover the earlier corpus.
[R6C2D](verification/r6c2d/README.md) connects experimental LW.T/SW.T to the
legacy simulator's actual tryte vector and checks a separate word-map oracle.
Independent machine encoding and stock direct execution remain unverified.

## Emit a program

From the TRIAD directory, with .NET 10:

```sh
dotnet build TRIAD.slnx -c Release
dotnet run --project tools/BackendExperiment -c Release --no-build -- --native examples/sum.tir sum-native.tas 1000
```

Without `--native`, the existing R2R experiment remains the default. Both modes reject malformed or unsupported TIR before replacing the output file. The reusable `NativeRebel6Backend.Emit(TirProgram|ValidatedProgram, maxInstructions)` API in `TIR.Core` only emits code; the CLI additionally runs the reference interpreter to report the expected value/status.

## Lowering and execution contract

Supported subset: numerical `trit`, `ti<1..12>`, constants, checked addition/subtraction/negation/conversion, `tcmp3`, scalar `tselect3`, branches, three-way switches, block parameters, joins, loops, and returns. Static validation still distinguishes `trit` from `ti<1>`; checked arithmetic requires `ti<N>`.

| TIR operation | Native lowering |
|---|---|
| Constant | `LI.T` |
| Checked add/subtract | `ADD.T` / `SUB.T`, then destination bounds checks |
| Checked negate | `STI.T`, then destination bounds checks |
| Checked conversion | `ADDI.T` copy, then destination bounds checks |
| `tcmp3` | One `CMP.T`, yielding −1, 0, or +1 |
| `tselect3` / `switch3` | `BLT.T`, `BEQ.T`, and explicit paths |
| Block arguments | Schedule parallel copies across registers and spill slots |
| Branch | `JAL.T zero, label` |
| Budget | `BEQ.T` guard and `ADDI.T` decrement before each TIR instruction/terminator |

Native arithmetic wraps modulo 3^24. Restricting operands to at most 12 trits keeps add/subtract intermediates within ±531440, safely inside a native register. Explicit destination checks then implement TIR overflow behavior; wrapping is never used to model a TIR overflow.

This is a standalone **single-hart, M-mode semihosting** program, targeting the `r6-single` register profile. `_start` and `main` alias the first instruction; there is no C runtime, linking, or callable-function ABI. All instruction addresses are resolved by Workbench in instruction slots. The source uses `.text` and labels; Workbench does not support `.globl`.

- SSA values use X32–X52 with shared CFG liveness and deterministic register reuse. Parallel copies use reserved t5 to break cycles. Excess values use private 4-tryte stack slots. When a frame is needed the loader must supply an aligned sp with writable space below it (up to 1024 spill trytes plus 65536 trytes for programs using buffers). X55–X58 reload inputs and X59 holds a spilled result. The common exit restores sp on success and TIR traps.
- `t0` (X5) holds the budget; `t3` (X28) is bounds scratch.
- `a1` (X11) contains the successful result, or zero on a trap.
- `a2` (X12) contains status: 0 success, 1 overflow, 2 execution limit, 3 negative tolerance, 4 invalid range, 5 negative digit count, 6 invalid digit index, 7 division/remainder by zero.
- At exit, status is copied to `a0`, `a7` is set to 93, and `ECALL.T` requests termination. Result inspection will require register access in the future simulator harness; the process exit status carries only the status, not the numerical result.
- X3 is reserved by the native ABI and is not allocated; `gp` is retired. X4 (`tp`) and all negative/system registers are also untouched.

Budgets are 1–1,000,000 TIR operations. Generated checks and copies do not consume additional TIR budget units. Programs exceeding 400 assembly lines are rejected, conservatively bounding branch reach. [R6C2A/B](verification/r6c2/README.md) supports standalone TIR `mem.alloc`, `mem.len`, `mem.load` and `mem.store` over bool, trit and ti<1..12>. Memory status codes are 8 for negative sizes, 9 for arena exhaustion and 10 for invalid indices. [R6C2C](verification/r6c2c/README.md) adds eager `mem.copy` and bounded internal `ti<40>` counters. X64 and X65 hold the source cursor and the copied word. General wide scalar arithmetic remains unsupported. Scalar multiplication/division/remainder and ternary digit operations now have software lowerings; see [current target coverage](docs/targets.md). Tritwise binary operations additionally use scratch registers X53–X54. These limits keep the native experiment aligned with the existing baseline's supported subset; they are not limits of the full ISA.

## Check with Workbench

```sh
mkdir -p .external
git clone https://github.com/aiunderstand/ternary-workbench.git .external/ternary-workbench
git -C .external/ternary-workbench checkout 4ed77bb8f2123a1556ae6f321a1f7e7c41286a62
dotnet build TRIAD.slnx -c Release
python3 tools/backend/check_native.py
```

Skip cloning if the checkout already exists. Options: `--workbench-root`, `--dotnet`, and `--output`. The checker requires the pinned revision and unmodified tracked upstream files; it builds the Workbench CLI without patching its source. Workbench is an optional external dependency, not required for ordinary TRIAD builds/tests.

For each of the existing 98 corpus programs, the checker:

1. Emits native assembly and records the reference interpreter's expected outcome.
2. Requires every emitted instruction to use a native `.t` mnemonic.
3. Assembles the complete program, including label resolution.
4. Verifies exactly one 32-trit machine word per emitted instruction.
5. Disassembles and reassembles those words, requiring identical encodings.

A deliberately invalid instruction must also be rejected. Each tool invocation has a timeout. The corpus covers diamond arms, loops, simultaneous parameter swaps, selection, arithmetic boundaries, narrowing, overflow, and budget limits. These cases check that the corresponding code assembles; they do not yet establish its runtime behavior.

Artifacts are under `TestResults/native/<case>/`: `input.tir`, `native.tas`, `machine.trits`, and `decoded.tas`. `report.json` records pinned revision, SDK, source/backend/assembly/encoding hashes, static instruction-word counts, and `nativeExecuted: false`. A retained copy lives at `tools/backend/native-assembly-report.json`. Static image sizes must not be compared with the earlier baseline's dynamic executed-instruction counts as if they measured the same thing.

Next: obtain the matching simulator, run the unchanged corpus, compare actual result/status with the saved interpreter expectations, and only then collect native dynamic instruction counts.

## Scope relative to TRIAD's current architecture

Here “native” means direct emission of REBEL-6 assembly, not physical ternary processor execution. The historical encoding evidence above remains the evidence for this path. The implemented [TernaryVM](docs/ternary-vm-contract.md) is a different 27-trit instruction architecture and cannot substitute for the matching REBEL-6 simulator. Likewise the [hybrid ALU runner](docs/ternary-alu-contract.md) evaluates TIR semantics rather than executing emitted REBEL-6 words. See [targets](docs/targets.md) for current supported subsets and [research results](docs/research-results.md) for VM-only measurements. Do not infer direct native execution from the Phase 4E allocator equivalence results.

## R6C3 opt-in dynamic arrays

[Dynamic scalar arrays](verification/r6c3/README.md) use the standalone
`--dynamic-arrays` profile and `NativeRebel6Backend.EmitDynamic`. Its
8192-line limit and reclaiming array heap apply only to this profile.
Compared with the retaining interpreter, growth capacity and exhaustion
can differ under memory pressure. See the linked checks and limits.

## R6D two-word Float27

[Float27](verification/r6d/README.md) is a separate standalone experimental
profile. Use `emit-native --float27` for direct software arithmetic.
The return pair is a1 (significand) and a3 (exponent), with status in a2.

## R6E complex scalars

[R6E](verification/r6e/README.md) extends the standalone Float27 profile
with internal four-word complex arithmetic. Return scalar results, including
.real, .imag and .absSquared(). The existing exit convention is unchanged.

## R6F complex returns and arrays

[R6F](verification/r6f/README.md) extends the R6E exit convention.
A complex result uses a1/a3 for the real Float27 and a4/a5 for the
imaginary Float27. Status stays in a2. Combine `--float27` with
`--dynamic-arrays` to enable multiword array elements.
