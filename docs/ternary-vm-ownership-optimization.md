# Phase 3D.1: redundant ownership cleanup elimination

`--optimize-ownership` (API `optimizeOwnership: true`) implies last-use reclamation,
managed memory and ownership slots where references are used. Other modes retain
their previous lowering. No monitor ABI or image format changes.

## Conservative forward slot-state analysis

The state is the set of SSA reference homes that **may** contain a non-null
handle. The prologue initializes all homes to null. Each definition adds its
home; the same early-clear lists used by Phase 3C remove their homes. An edge
first installs all successor parameters, then applies the edge cleanup list.
Pinned literal cache homes are never cleared early. Join states are unions,
including loop backedges; iterate until no entry set grows. Exit cleanup uses
the union of states at all returns. Unreachable paths can only overestimate
occupancy. Each emitted branch arm gets an independent copy of the input set.

An absent home is definitely empty. Skip its redundant clear; for fresh
allocations only, install the already-owned address and generation with two
stack stores rather than calling HEAP_REPLACE_SLOT (2195). This is safe for
trusted compiler output: monitor allocation has validated the handle and the
frame is fixed. Both words are initialized before subsequent use. Suspensions
can occur between stores but no other VM instruction observes the pair until
execution resumes. Borrowed, selected and pinned handles still use the monitor,
as do potentially occupied homes. Parallel-copy retain/release ordering is
unchanged. Final cleanup remains for all potentially occupied homes.

This analysis tracks physical slots, not object identity, and must be updated
if slot reuse or any additional reference writes are introduced. It is not a
proof of memory safety for arbitrary hand-written machine code. No trap-time
unwinding or generation-protected ordinary reads are added.

## Benchmark

Compile `examples/ternary-vm/last-use-stress.triad` with `--optimize-ownership
--tir-budget 5000000`; run with `--max-steps 30000000`. Compare output with
Phase 3C using `cmp`, and record heap diagnostics, instruction count, image
words, stack words and serialized file bytes. Prior Phase 3C measured 21 peak
words, 13,300,245 VM instructions and 10,472 serialized bytes for 100,000
iterations. The optimized lowering should preserve allocation counts, peak
live heap and output while reducing instructions and image size. Actual values
require running the benchmark. Monitor host work is not represented by VM
instruction counts.
