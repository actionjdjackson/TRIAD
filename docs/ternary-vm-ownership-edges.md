# Phase 3D.3: parallel-edge ownership optimization

`--optimize-edges` (API `optimizeEdges: true`) implies `--move-ownership`
and all earlier ownership modes. Earlier options retain their code generation.
The optimization preserves the existing staging frame and TIR step budget.

On each selected edge, reference identity assignments (source name equals
parameter name) leave their owning homes unchanged. Other copies still stage
all incoming values before any writes. This remains safe if another parameter
receives the same source: that extra copy retains its own reference first.
Scalar staging and copying are unchanged.

A pure reference permutation has a distinct source name for every reference
parameter, and its set of source names equals its set of destination names.
Thus every reference home that is overwritten already owns exactly one of the
incoming handles. Capture the non-identity address/generation pairs in staging
without retain, then write the captured pairs directly to the destination
homes without release, and clear staging. All incoming handles are captured
before writes, even across cycles. The multiset of owned allocations is
unchanged (including distinct SSA names that alias the same allocation).
The unchanged post-edge liveness cleanup can still release unused parameters
and other dead owners. Pinned literal cache homes cannot be block parameters.

Non-permutation edges retain the conservative retain-before-replace algorithm
for every non-identity reference. In particular duplicate inputs are not
permutations. The existing occupancy transfer function is unchanged: every
parameter receives a value, followed by the same early clears. Identity
omission and permutation lowering do not change heap allocation counts or
peak heap usage. They depend on trusted generated code with valid live SSA
operands; the pair writes are not atomic and trap-time unwinding is not
introduced. Suspension/resume is supported at the instruction boundary.
No ISA, monitor ABI, slot allocation, or language semantics change.

## Validation and benchmark

Run `TernaryVmLastUseTests` and the complete suite. The differential helper
compares the interpreter and all five automatic ownership modes, including
aliases, branch arms, loops, pinned literals and array value semantics.
Dedicated tests exercise a repeated swap plus identity, a mixed
identity/duplicate edge, and a three-cycle of aliased mutable TIR buffers. They check output, final reclamations, peak heap,
steps, and (for the permutation) image size and unchanged frame size.

Compile `examples/ternary-vm/ownership-edges.tir` with `--move-ownership`
and `--optimize-edges`. The 1000-iteration program alternates two strings
and preserves a third. The 999 backedges each avoid a retain and a release
for each of three reference assignments. Two non-identity moves each save
four VM instructions; the identity assignment saves fifteen. Predicted
savings: 999 * 23 = 22977 instructions, assuming unchanged other lowering.
Output, return value, allocation and reclamation counts, and peak heap should
match. Compare actual results, image words, stack words and executable bytes.
Repeat `last-use-stress.triad` at 100000 iterations with the same TIR budget.
It may contain no reference permutations. VM steps are not wall-clock time.
