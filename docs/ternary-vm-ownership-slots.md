# Phase 3B: owning SSA spill slots (experimental)

Enable with `--ownership-slots` or `Compile(..., ownershipSlots: true)`;
this implies managed memory for programs using references. Existing default
and `--managed-heap` modes retain their previous behavior. No TIR semantic or
budget changes. This is an opt-in lowering strategy for the currently supported
VM subset; reference-containing buffers and reference return values remain
unsupported.

Each reference SSA home has two consecutive words (address, generation).
Each non-null managed home owns one reference; null is (0,0). Pinned handles
follow the same representation but retain/release is a no-op. Scalar homes
remain one word. Phase 3A origin classification distinguishes fresh allocations
from forwarded and selected aliases. Fresh allocations transfer the initial
reference into the slot; borrowed inputs are retained before replacement.
Buffer allocation/copy preserves its returned generation in a scratch word
through header initialization and element copying. Cached literals reload both
words. Normal exit clears all reference homes while preserving the scalar result.

## Extended monitor service 2195 (replace owning slot)

Inputs: r0 address, r2 generation, r4 stack-relative pair offset, r1 mode
(0 transfer an already-owned reference, 1 retain borrowed input). Null may
be used to clear a slot. Requires initialized managed heap. Both stack words
must be within the active stack. Validate incoming and old handles before
changing counts. Retain borrowed incoming handle, release previous handle,
clear reclaimed RAM, then store incoming pair. r0/r2 preserved, r1=0 on success.
Malformed handles trap MemoryBounds, invalid stack pairs StackBounds, invalid
mode InvalidSystemCall. The caller must initialize the slot to null and supply
an independent owner in transfer mode (including if old and new handles match).
This is a trusted compiler ABI, not a sandbox for hostile assembly; ordinary
raw memory access is still address-based, not generation-checked.

## Branches and repeated definitions

All edge arguments are staged before any destination changes. Reference
arguments are retained as they are captured, even when duplicated. After all
captures, transfer each retained owner into the target parameter slot and clear
its staging pair without releasing it. This protects swaps, self edges and
multiple arguments referencing one allocation. One scratch word preserves
allocation generation during buffer operations and scalar result during exit.
Suspension preserves all slots, including staged references; no asynchronous
collection occurs. A trap stops the VM; automatic trap unwinding is not added.

This phase releases old owners on overwrite and on normal exit, **not** at
last use. Dead SSA slots retain references until overwritten or exit. Some
programs still exhaust RAM (e.g. many simultaneously occupied homes or a growing
string). Phase 3C will use liveness to shorten those lifetimes. The extra stack
words and emitted instructions reduce available heap; benchmark code size,
peak live words, and VM steps separately. Host reference-counting metadata
remains unchanged; no physical ternary performance claim is made.
