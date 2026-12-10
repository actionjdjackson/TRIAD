# Compatibility backend register reuse

This allocator is now shared with program RV32I and native REBEL6 emission; see [current consolidation](rv32-consolidation.md).

The RV32I-to-REBEL6 compatibility backend now allocates its 20 general-purpose registers according to value lifetimes instead of assigning a permanent register to every SSA definition. For example, a chain of 100 checked additions can compile even though it defines more than 100 values.

Liveness reaches a fixed point across the CFG, including loop backedges. Successor parameters are supplied by edge arguments; other live values propagate across the edge. The allocator builds interference constraints for simultaneously live values and for every definition that could overwrite a live value, including dead definitions. All block parameters have distinct registers during entry copies. Mutually exclusive branch arguments are conservatively treated as live together.

A deterministic saturation-based greedy coloring assigns physical registers. Dead operands may share the result register where the current instruction lowering permits it. Constants and checked operations are still emitted and charged against the original TIR step budget; this pass does not eliminate code or change overflow behavior.

Branch arguments are parallel assignments. Identity moves disappear, acyclic moves execute in dependency order, and cycles use the reserved `t5` scratch register. This supports swaps, longer cycles, and repeated argument sources without reserving one temporary per parameter. Budget, trap, oracle, and other scratch registers are excluded from allocation.

## Limits

RV32I now supports [bounded stack spilling](rv32-stack-spilling.md) when the register-only allocation fails. Direct native REBEL6 still rejects register exhaustion. Neither path guarantees optimal coloring or rematerializes values. The 64-block cap, scalar type limits, TIR execution budget, and simulator harness remain in place.

## Tests

Regression coverage includes a 100-addition chain, preservation across 50 dead writes, exactly 20 simultaneously live values, spilling above 20, deterministic output, loop swaps, three-value rotations, duplicate branch arguments, diamond merges, checked overflow, and execution-limit precedence. Supported cases are executed by both the unmodified RV32I and REBEL6 simulators when `TRIAD_R2R_SIMULATOR` is set.

Validation on December 7, 2026: Release solution build passed with zero warnings/errors; all 776 tests passed with no skips. The simulator integration passed 171 differential cases and rejected a corrupted oracle. Reports use the `register-reuse-full` prefix in each test project's ignored `TestResults` directory.
