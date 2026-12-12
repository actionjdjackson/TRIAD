# Phase 3D.4B: block-local reference spill reuse

`--reuse-reference-slots` implies `--reuse-scalar-slots` and all previous
ownership optimizations. It shares two-word address/generation homes only
for instruction-defined reference values whose ownership lifetime starts
and ends in the same basic block. This is deliberately narrower than full
control-flow reference graph coloring.

A candidate must have a supported ownership origin, no live-in or
terminator liveness, and a last-use or dead-definition cleanup point in
its block. These are exactly the cleanup points used by the existing
last-use lowering. Intervals include the defining instruction and the
cleanup instruction, since results are installed before operand cleanup.
Greedy interval coloring reuses pairs only when the preceding interval
ends strictly before the next begins. Independent blocks reuse the same
color pool; all eligible owners are empty on every outgoing edge, including
backedges. Pinned literal caches, block parameters, and cross-block
references retain dedicated pairs. Scalars, staging and scratch are disjoint.

The existing forward may-occupancy analysis continues to track logical
owners by SSA name. For eligible locals the physical slot is empty before
its next interval, and the previous name is absent from occupancy; it cannot
clear a newer owner. The existing move lowering remains safe because
operands and results interfere even at a shared last-use instruction.
Branch copies only use dedicated reference homes. Prologue initialization
and normal-exit cleanup deduplicate physical offsets. No ISA or monitor
changes are required. Raw pointer validation and trap-time unwinding are
unchanged. This does not implement reuse for cross-block references or
mixed-width packing.

`reference-spill-reuse.tir` prints twelve independent strings and returns
zero. Compare `--reuse-scalar-slots` with `--reuse-reference-slots`:
expected frame sizes 28 and 6 words, same output and heap accounting, and
fewer initialization instructions. Compare the standard interpolation
workload too. Measure actual code and frame size and VM steps; predictions
are not execution evidence. Allocation addresses/free-block geometry may
change as a result of smaller code and frame sizes.
