# Phase 3D.2: direct ownership moves (forwarded strings)

`--move-ownership` (API `moveOwnership: true`) implies Phase 3D.1,
last-use reclamation and managed ownership slots. Prior modes remain unchanged.
This first move optimization covers string-to-string `TextFormatOp` forwarding.
A source slot must be a non-cache reference, at its last use, distinct from the
new destination, and the destination must be definitely empty according to
forward occupancy analysis. Validated SSA and the existing ownership lowering
ensure a live source holds a valid owner. May-occupancy alone is not a proof of
non-nullness; the actual operand-use invariant provides that guarantee.

Load the source address and generation, store both into the destination, then
zero both source words without a release. The reference count stays unchanged:
other aliases, if any, keep their own counts. Update the local occupancy set
and run the ordinary last-use cleanup, which now skips the emptied source.
If the result is dead, the usual cleanup still releases its transferred owner.
The fixed-point occupancy transfer function is unchanged because the source
was already in the early-clear list and the destination is still defined.
The transient duplicate pair between machine stores is not an extra owner;
execution may suspend but cannot observe it via another generated operation.
This is trusted compiler lowering, not an atomic primitive for arbitrary code.

Pinned literal cache homes must not move. A source that remains live or a
possibly occupied destination uses the existing retain/replace/release path.
Array copies remain allocations; selection moves and parallel branch-edge
moves are deliberately deferred. No VM ABI changes, full stale-pointer access
protection, trap-time unwinding, or new physical metadata are introduced.

## Validation

Run TernaryVmLastUseTests and the full suite. The differential tests compare
all four automatic ownership modes against the interpreter and check final
ownership diagnostics. The dedicated move test includes a still-live alias,
a pinned literal source, a dead forwarded definition and an eligible move.

Compile `examples/ternary-vm/ownership-move.tir` with `--optimize-ownership`
and `--move-ownership`; compare stdout, heap diagnostics, steps, image words,
stack words and file sizes. It explicitly forwards three references, avoiding
source frontend simplification. Also repeat `last-use-stress.triad` at 100000
iterations with `--tir-budget 5000000` to detect regressions. That workload may
contain no eligible moves, so do not assume a speedup. VM steps are not time.
