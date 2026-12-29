# M1C-B experimental page table

The standalone host model follows the M1C-A geometry and the multi-level
paging principle in OSTEP chapter 20. It is not wired into executable loading
or execution. Legacy versions and v5 rejection are unchanged.

A root of 729 slots references lazily allocated leaves of 729 entries each.
Map, SetFrame and Unmap take aligned logical word addresses; Lookup takes any
valid logical word address. Missing entries are unmapped; mapped entries
without a frame are nonresident; resident entries translate to frame * 729 +
offset. Frame zero is valid. Empty leaves are reclaimed. Invalid operations
throw before changing mapping state. The model is single-threaded.

This is a mapping mechanism, not a frame allocator: repeated frame IDs are
permitted, and ResidentPages counts mappings, not unique frames. No physical
storage, zero fill, permissions, swapping, TLB, fault handler, or ownership
policy is implemented. Host nullable integers and auxiliary occupancy counts
are not a proposed native PTE encoding or authoritative packed ternary words.

Hypothesis: sparse workloads need fewer reserved table slots than a flat
531441-entry table. With L allocated leaves the model reserves 729*(1+L)
slots, including root pointers. One leaf gives 1458 slots (99.73% fewer);
729 leaves give 532170 slots (729 more than flat). These are analytical slot
counts, not host bytes or physical hardware costs. Auxiliary occupancy
counters (729 host integers), object headers and references are excluded
from this metric. Future measurements must account for them separately.

Reference: https://pages.cs.wisc.edu/~remzi/OSTEP/vm-smalltables.pdf
