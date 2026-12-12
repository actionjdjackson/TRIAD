# Phase 3D.4A: scalar spill-slot reuse

`--reuse-scalar-slots` enables the preceding ownership optimizations and
colors one-word scalar SSA homes using the existing fixed-point liveness
report. The option works for scalar-only and mixed reference programs.
Reference homes (including lazy pinned caches), staging, and scratch storage
remain disjoint. No monitor or ISA changes are needed.

Interference includes the live-before and live-after cliques, each definition
against both sets (including dead definitions), the terminator live set, and
all block parameters against each other and the block-entry live set. This
last constraint protects directly live-through values from unused parameter
writes. Edge arguments are captured before destination writes by the existing
parallel-copy emitter. The graph is conservatively colored largest-degree
first with stable definition-order tie breaking. It is not an optimal coloring
solver. Operand/result sharing within one instruction is deliberately excluded.

Reference homes preserve their relative order; scalar colors are allocated
following them. Each physical reference pair remains unique. The existing
StackWords artifact and CLI compile diagnostic include staging and scratch.
No new runtime instructions are emitted; offsets and frame size change.

Compare `scalar-spill-reuse.tir` with `--optimize-edges` and
`--reuse-scalar-slots`: expected 42 versus 3 frame words, return value 40.
Also compare `last-use-stress.triad` and `ownership-edges.tir` to measure
mixed-program frame savings and verify identical outputs and heap statistics
(except available free space). Actual machine-step counts should be unchanged
for these workloads. Serialized image byte sizes need not change.

Reference-slot reuse and cross-width packing are deferred to Phase 3D.4B.
