# Compatibility backend register reuse

The RV32I-to-REBEL6 compatibility backend now allocates its 20 general-purpose registers according to value lifetimes instead of assigning a permanent register to every SSA definition. For example, a chain of 100 checked additions can compile even though it defines more than 100 values.

Liveness reaches a fixed point across the CFG, including loop backedges. Successor parameters are supplied by edge arguments; other live values propagate across the edge. The allocator builds interference constraints for simultaneously live values and for every definition that could overwrite a live value, including dead definitions. All block parameters have distinct registers during entry copies. Mutually exclusive branch arguments are conservatively treated as live together.

A deterministic saturation-based greedy coloring assigns physical registers. Dead operands may share the result register where the current instruction lowering permits it. Constants and checked operations are still emitted and charged against the original TIR step budget; this pass does not eliminate code or change overflow behavior.

Branch arguments are parallel assignments. Identity moves disappear, acyclic moves execute in dependency order, and cycles use the reserved `t5` scratch register. This supports swaps, longer cycles, and repeated argument sources without reserving one temporary per parameter. Budget, trap, oracle, and other scratch registers are excluded from allocation.

## Limits

There is no spilling, rematerialization, or optimal-coloring guarantee. If the greedy allocation needs more than 20 registers it fails explicitly before reference execution or output emission. In particular, 21 simultaneously live independent values cannot fit. The existing 64-block cap, supported scalar types/operations, execution budget, and simulator test-harness calling convention are unchanged. This allocator is specific to the compatibility backend.

## Tests

Regression coverage includes a 100-addition chain, preservation across 50 dead writes, exactly 20 simultaneously live values, rejection at 21, deterministic output, loop swaps, three-value rotations, duplicate branch arguments, diamond merges, checked overflow, and execution-limit precedence. Supported cases are executed by both the unmodified RV32I and REBEL6 simulators when `TRIAD_R2R_SIMULATOR` is set.

Validation on December 7, 2026: Release solution build passed with zero warnings/errors; all 776 tests passed with no skips. The simulator integration passed 171 differential cases and rejected a corrupted oracle. Reports use the `register-reuse-full` prefix in each test project's ignored `TestResults` directory.
