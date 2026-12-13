# Historical Step 5: restricted REBEL-6 backend experiment

This document preserves the original restricted backend experiment and its
dated measurements. Current RV32I limits, including bounded spilling and typed
buffers, are in [the consolidation contract](docs/rv32-consolidation.md) and
[target matrix](docs/targets.md#current-capability-matrix).

This experiment compiles validated TIR to RV32I assembly, then uses the **unmodified thesis R2R translator, assemblers, and simulators** to execute both RV32I and mixed binary/ternary REBEL-6. Both results are checked against the existing BigInteger TIR interpreter, including overflow and execution-limit outcomes.

The target is explicitly [Soppe/RV32IToREBEL](https://github.com/Soppe/RV32IToREBEL/tree/b83a384804da7fd30cb35410a6a7a9adeec8a78a), revision `b83a384804da7fd30cb35410a6a7a9adeec8a78a`. This is an indirect compilation baseline. It is **not** a direct native ternary backend, an R6CC integration, or an implementation of the newer Ternary Workbench ISA. In this revision native `add.t` and `sub.t` execution is unimplemented; R2R retains binary `add`/`sub` while translating comparisons, branches, jumps, and constant loading to supported ternary instructions. For example, `slt.t` here produces a binary 0/1 predicate; TIR's -1/0/+1 comparison is reconstructed from two predicates.

## Supported semantics

- Numerical `trit` and `ti<1>` through `ti<12>` remain distinct TIR types. Their values fit the binary baseline without loss.
- `const`, `tadd.checked`, `tsub.checked`, `tneg.checked`, `tconvert.checked`, `tcmp3`, and scalar `tselect3`.
- Checked arithmetic retains TIR's `ti<N>` operand restriction; a numerical `trit` is not implicitly a `ti<1>`.
- Parameterless entry; arbitrary valid reachable CFGs, `br`, `switch3`, block arguments, joins, loops, and `ret`.
- All TIR static validation happens before lowering. The validated snapshot is used throughout compilation.
- Addition/subtraction intermediates are at most ±531440, safely within signed 32 bits. Explicit checks enforce the destination's balanced-ternary range. Narrowing conversions also check bounds. No wrapping is substituted for checked arithmetic.
- Each dynamic TIR instruction and terminator consumes one budget unit before execution, matching the interpreter. Block binding and generated machine instructions do not consume extra TIR units. The experiment accepts budgets from 1 through 1,000,000.
- Branch arguments are copied into temporary registers before any parameter is overwritten. This preserves simultaneous assignment on self-edges and loop swaps.
- Liveness-based register reuse supports 20 registers (18 when tritwise operations reserve extra scratch). Parallel copies break cycles with reserved scratch space. Excess live values spill into a bounded stack frame; see [stack convention](docs/rv32-stack-spilling.md). Basic scalar operations support ti<1..19>; software scalar lowerings remain limited to operands/results of at most 12 trits. RV32I programs are limited to 64 blocks and 40,000 emitted lines, with conditional branches routed through nearby jumps.

Output convention: `a1` contains the result on success; `gp` is 0 for success, 1 for overflow, 2 for execution limit, 3 for negative tolerance, 4 for invalid range, 5 for negative digit count, 6 for invalid digit index, 7 for division/remainder by zero, or 13 for invalid enum values. Trap results are normalized to zero. `a0=0` satisfies the upstream test harness convention; its “TEST PASSED” message alone does **not** establish TIR success. The comparison runner checks `gp` and `a1` for both targets. `tp` holds the budget; `ra` retains the simulator's return sentinel. Scalar multiplication/division/remainder and ternary digit operations now have software lowerings; see [current target coverage](docs/targets.md). This experiment's original baseline did not include spills or memory lowering; current support is documented above. No OS ABI, runtime calls, general-purpose heap, or machine-code executable deployment is provided.

## Emit one program

From the TRIAD directory, with .NET 10:

```sh
dotnet build TRIAD.slnx -c Release
dotnet run --project tools/BackendExperiment -c Release --no-build -- examples/sum.tir sum.s 1000
```

This writes `sum.s` and prints JSON containing the reference interpreter's expected status and result. Unsupported programs fail before replacing the output. The tool runs the interpreter only to compute the comparison oracle; generated instructions do not embed that answer.

The reusable compiler API is `R2RBackend.Emit(TirProgram|ValidatedProgram, maxInstructions)` in `TIR.Core`. It emits assembly without running the interpreter and has no external dependency.

## Reproduce the external comparison

Requires Python 3, a C++20 compiler (`clang++` by default), Git, and .NET 10. External tools are opt-in; ordinary builds/tests require none of them.

```sh
mkdir -p .external
git clone https://github.com/Soppe/RV32IToREBEL.git .external/RV32IToREBEL
git -C .external/RV32IToREBEL checkout b83a384804da7fd30cb35410a6a7a9adeec8a78a
dotnet build TRIAD.slnx -c Release
python3 tools/backend/run_experiment.py
```

Use `--r2r-root /path/to/RV32IToREBEL`, `--dotnet /path/to/dotnet`, `--cxx clang++`, and `--output /path/to/results` to override locations. The runner refuses a different revision or modified tracked upstream files. It builds upstream with C++20 and `-O2`, supplying `algorithm`, `limits`, and `cmath` headers through compiler flags for portability. It makes no upstream source changes. Upstream emits two unused-comparison warnings in destructors; these are separate from TRIAD's warning-free build.

The runner saves each TIR source, emitted RV32I input, upstream `.bas`/`.tas` assembly, simulator transcript, and a combined `report.json` under `TestResults/backend`. Every process has a timeout, including a 10-second wall-clock guard for each simulation. An expected TIR budget trap is distinct from a process timeout, simulator crash, missing register report, diagnostic, or mismatched value; those fail the experiment.

## Evidence and interpretation

The corpus covers all diamond arms, the sum loop, an infinite loop, simultaneous parameter swaps, each selection arm, negative values, checked arithmetic at widths 1/2/6/12, narrowing, and exact budget boundaries. A retained report is in `tools/backend/baseline-report.json`; re-running produces a fresh report and full local artifacts. The report records source hashes, backend hash, upstream revision, compiler, SDK, host, dynamic instruction counts, and register bit/trit flips.

Verification on 2026-12-03: **230 unit tests passed; all 98 external programs matched on both simulators (196 target comparisons)**. The .NET Release build completed with no warnings or errors. Selected dynamic instruction counts from the saved report:

| Program | Result | RV32I instructions | REBEL-6 instructions |
|---|---:|---:|---:|
| diamond | -1 | 45 | 43 |
| sum | 55 | 379 | 339 |
| parallel-copy | 1 | 70 | 70 |

These are **simulator instruction counts and register-switching counters**, including checks, budget maintenance, copies, setup, and return machinery. Bit flips and trit flips have different physical interpretations and are not directly comparable energy measurements. No cycle timings, physical speedups, or power savings are established. The small corpus establishes initial semantic agreement; it is not a proof of compiler correctness. Current register/size limits intentionally keep this experiment inspectable.

The original next-work proposal was to add direct lowering, wider values, typed memory, arithmetic expansion and register allocation. Later contracts document those extensions and their separate limits; the original external counts above are not fresh measurements of them.

Direct native assembly emission is now available separately: see [NATIVE-BACKEND.md](NATIVE-BACKEND.md). It has passed Workbench assembly/encoding checks; native simulator execution is still pending.

## Relationship to current execution paths

The [RV32 compatibility phases](docs/rebel6-compat-phase3.md) and [RV32 consolidation](docs/rv32-consolidation.md) describe later binary-compatible work. The [target matrix](docs/targets.md) is the current capability index. TRIAD also has an independent [27-trit TernaryVM](docs/ternary-vm-contract.md) and hybrid [digit ALU runner](docs/ternary-alu-contract.md); neither executes the pinned REBEL-6 machine format. The [Phase 4E research baseline](docs/research-results.md) measures the independent VM, not R2R or Workbench. External simulator tests require the appropriate pinned tools and configuration; do not count a skipped external test as a successful execution.
