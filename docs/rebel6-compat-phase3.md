# RV32I-to-REBEL6 compatibility backend — Phase 3

Historical bounded-loop milestone. Its limits and validation counts describe
that snapshot only. See [RV32I consolidation](rv32-consolidation.md) and the
[target capability matrix](targets.md#current-capability-matrix) for current
shared emission, spilling, source-array support, operations, and target status.

Phase 3 adds backward branches and bounded loop execution to `Rebel6Rv32CompatBackend` and `tools/Rebel6Compat`. The scalar types and operations from Phase 2 are retained. Source while and counted for loops, including break/continue, now execute on both simulators when their generated IR fits the existing capacity limits.

## Execution limit

```sh
dotnet run --project tools/Rebel6Compat -- examples/triad/rebel6-sum.triad /tmp/triad_sum.s 1000
```

The optional last argument is the maximum number of **TIR steps**, not RV32I or REBEL6 instructions. It defaults to 100,000 and accepts 1 through 1,000,000. `Compile` and `Emit` expose the same optional `maxInstructions` parameter.

Both reference interpretation and generated assembly use the same limit. One step is charged before each TIR instruction and each terminator, including branches and returns. Block-parameter binding, branch-copy temporaries, range-check code, and verification code do not consume additional TIR steps. A limit of exactly the number of steps needed succeeds; exhaustion stops execution before the next operation. Consequently, exhaustion can precede an otherwise-overflowing operation.

The generated countdown uses reserved register `tp`, which is excluded from SSA allocation. Every step checks the remaining count before decrementing it. Long exits use jumps rather than relying on a distant conditional branch.

## Loops and outcomes

Loop parameters are rebound on every entry. All outgoing arguments are copied into temporaries before any incoming parameter registers are overwritten, preserving self-loop swaps and permutations. Loop-body instruction destinations are recomputed on every execution.

`continue` in a counted loop executes the update; `break` and `return` skip it. Nested loops and condition-false exits retain the frontend's existing semantics. These constructs use ordinary TIR control flow; no loop-specific runtime instruction is added.

Generated tests compare their result or trap status with the interpreter:

| `a1` status | Meaning |
| --- | --- |
| 0 | Returned value in `a4` |
| 1 | Checked arithmetic/conversion overflow |
| 2 | TIR execution limit reached |

`Rebel6CompatArtifact` exposes `ExpectedValue`, `ExpectedOverflow`, `ExpectedExecutionLimit`, and `ExpectedStatus`. An expected trap produces **TEST PASSED** when the simulator observes the same trap; it does not mean the source returned normally. The CLI explicitly reports expected overflow or limit exhaustion.

## Run examples

From TRIAD:

```sh
dotnet run --project tools/Rebel6Compat -- examples/triad/rebel6-sum.triad /tmp/triad_sum.s 1000
dotnet run --project tools/Rebel6Compat -- examples/triad/rebel6-limit.triad /tmp/triad_limit.s 20
```

The first reference result is **55**. The second reference outcome is an execution-limit trap.

Run from a disposable output directory so the simulator's `.bas`, `.mbo`, and `.tas` files stay together:

```sh
mkdir -p /tmp/triad-loop-results
cd /tmp/triad-loop-results
/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL /tmp/triad_sum.s
/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL /tmp/triad_limit.s
```

Both runs should report RV32I TEST PASSED and REBEL-6 TEST PASSED.

## Limits and tests

The 64-block cap still applies. Register reuse and bounded stack spilling are
described in the [current allocation contract](rv32-stack-spilling.md). At this
historical Phase 3 snapshot, memory operations and array/string for-in loops
were unsupported; later RV32I work added bounded buffers and source arrays.
Floats, text, and operations outside the supported scalar subset remain
unsupported on this path. Void returns are supported.

Tests cover sums, zero-iteration loops, while and counted-loop continue, break skipping an overflowing update, loop overflow, nested TIR loops, simultaneous parameter swaps, exact budget boundaries, overflow-versus-budget precedence, and empty infinite loops. Existing arithmetic and branching cases run through the new countdown too.

```sh
export TRIAD_R2R_SIMULATOR=/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL
dotnet test tests/TIR.Tests/TIR.Tests.csproj --filter 'FullyQualifiedName~Rebel6Compat|FullyQualifiedName~Rebel6Rv32Compat'
```

## Validation evidence (December 7, 2026)

- Release solution build: zero warnings and errors.
- Full suite: 775 tests passed (725 compiler/runtime and 50 floating-point), with no failures or skipped tests.
- Simulator integration: 164 RV32I/REBEL6 differential cases passed; a deliberately corrupted expected result was rejected.
- Native regression suite: 530 cases passed twice.
- CLI smoke tests: the sum example returned 55 with a 1,000-step budget; the infinite loop produced the expected execution-limit trap with a 20-step budget. Both simulators passed both examples.
- Invalid CLI budgets `0`, `-1`, `1000001`, and `invalid` were rejected with exit code 2 without writing an assembly file.

Full-suite TRX reports are under each test project's ignored `TestResults` directory with prefix `compat-phase3-full`. CLI smoke artifacts and `report.json` are under the ignored root `TestResults/compat-phase3` directory.
