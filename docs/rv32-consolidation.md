# Shared RV32I emission and native allocation

`R2RBackend.Emit`, `@target(RV32I)`, CLI `emit-r2r`, and `Rebel6Rv32CompatBackend` now use `Rv32Emitter`. Capability checks, instruction lowering, register allocation, branch arguments, budget checks, and trap handling are shared. The wrappers differ deliberately:

- Program emission does not run the interpreter. It preserves the existing R2R convention: `gp` is status and `a1` is result. `a0=0`, `ecall`, and the `ra` return sentinel remain the experimental termination convention.
- Compatibility compilation first validates emission, then runs the interpreter to construct an oracle and emits a self-checking wrapper. Its result/status checks use `a4`/`a1` and produce upstream pass/fail markers. Only this testing API requires a reference execution.

The common body uses the same register pool for both wrappers. `@target(RV32I)` no longer validates through a narrower, separate backend.

## Supported subset

Both wrappers support bool, numerical trit, constants, checked add/subtract/negate/conversion, comparisons, select, branches, block parameters, loops, runtime enum checks, and scalar or void returns. Basic types extend through `ti<19>`. Numerical trit remains distinct from `ti<1>`.

Shared software lowering adds multiplication/division/remainder, tolerance bands, ranges, abs/min/max, tritwise operators, shifts, rotations, and digit extraction/insertion. These scalar operations and their own counts/indices remain limited to 12 trits, preserving the audited intermediate bounds. The separate buffer path supports `ti<20..40>` counts and indices as described below. Wider values in unrelated basic operations are permitted. This is a deliberate conservative limit, not a claim about the full ISA.

Trap statuses are 1 overflow, 2 TIR execution limit, 3 invalid tolerance, 4 invalid range, 5 invalid digit count, 6 invalid digit index, 7 division by zero, and 13 invalid enum value. Success is 0. Each original TIR instruction/terminator consumes one budget unit; generated helper loops do not consume extra TIR units. Limits remain 1–1,000,000 TIR steps.

Source arrays and typed TIR buffers are now supported by the RV32I path for
`bool`, `trit`, and `ti<1..19>`; `ti<20..40>` counts and indices use paired
spill words. Printing, strings, floats, and a general executable ABI remain
unsupported. Direct native REBEL6 still rejects buffers. Structs, protocols,
initializers, constants, and derived equality work when their lowered operations
fit this subset.

## Register and branch safety

`ScalarRegisterAllocator` computes CFG liveness, including backedges, and colors an interference graph deterministically. Software sequences additionally forbid result/operand aliasing because some read operands after writing their result. RV32I allocates 20 registers, reduced to 18 when tritwise operations reserve x26/x27. Other scratch, budget, result, and status registers are never allocated. Parallel copies use one reserved scratch register to break cycles; branch parameters no longer consume permanent copy temporaries.

RV32I conditional branches use a nearby inverse branch plus `jal`, including branches inside software lowerings. A 64-block limit and 40,000-line image cap keep generated jumps within bounded reach. RV32I now supports [bounded stack spilling](rv32-stack-spilling.md); direct native REBEL6 remains register-only. There is no optimal-coloring guarantee.

`NativeRebel6Backend` uses the same allocator and parallel-copy scheduler with its own X32–X52 register pool and reserved scratch registers. It retains its 12-trit type limit, 400-line assembly cap, native instruction selection, and semihosting convention. Native assembly/encoding validation remains separate from native execution, which is still unverified on a matching real simulator.

Historical Phase 1–3 documents describe earlier restrictions; this document describes the consolidated implementation.

## Validation snapshot (December 10, 2026)

- Release solution build: zero warnings/errors.
- Latest full Release suite on the current working tree: 807 TIR tests plus 52 floating-point tests passed (859 total), no failures or skips. `TRIAD_R2R_SIMULATOR` was configured; the run includes uncommitted issue #6 source-array changes at HEAD `1ad4c70`.
- The simulator integration test passed in this run. Its earlier focused snapshots and corpus counts below remain dated evidence and are not additive to the 859-test total.

### Retained focused and corpus reports

These are separate retained reports, not a decomposition of the latest full
suite above:

- Self-checking wrapper: 515 RV32I/REBEL6 differential cases passed; a deliberately corrupted oracle failed as expected. This includes software scalar operators, every supported trap status, void returns, named trit literals, struct constants/initializers/equality, and protocol specialization/default methods.
- Standalone program wrapper: 127 ternary/arithmetic cases matched interpreter result/status on both pinned simulators. The same cases assembled and encoding-round-tripped as native REBEL6 (`TestResults/unified-ternary/report.json`).
- Direct native baseline: 98 programs assembled and encoding-round-tripped with the pinned Workbench (`TestResults/native-shared-allocation/report.json`).
- NativeAOT host regression: 551 cases passed twice. These host executions do not establish direct REBEL6 execution correctness.

Direct native REBEL6 execution remains untested; no result above substitutes assembly validation for simulator execution.
