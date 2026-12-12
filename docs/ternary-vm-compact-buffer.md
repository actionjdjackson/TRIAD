# Compact buffer monitor (Phase 3E.5B)

`--compact-buffer` implies `--compact-text` and earlier optimizations;
`TernaryVmBackend.Compile(..., compactBuffer: true)` is the API equivalent.
Earlier modes remain independently selectable. The descriptor remains two
words (length, element tag) followed by one word per scalar element. F27
zero is initialized with exponent -364 and zero significand, not integer zero.
The compiler retains its existing scratch word and stack layout.

Extended SYS 13 selectors (family 2), compact heap mode required:

| Selector | Operation | Input registers | Result |
|---|---|---|---|
| 1459 | Allocate | r0 length, r2 tag | r0 fresh packed owner |
| 1460 | Copy | r0 handle, r2 tag | r0 fresh packed owner |
| 1461 | Length | r0 handle, r2 tag | r0 length |
| 1462 | Load | r0 handle, r2 tag, r4 index | r0 cell |
| 1463 | Store | r0 handle, r2 tag, r4 index, r1 cell | no value |
| 1464 | Print | r0 handle, r2 tag | output |

r5 selects the service; r1 becomes zero on success, r3 receives the fixed
heap ceiling. r0 may be clobbered, r2/r4/r5/r6/r7/r8 are preserved.
Supported tags: bool=1, trit=2, ti<1..27>=101..127, tf<21,6>=15382.
Allocation and copy return exactly one owner; all other calls borrow the
input handle without altering its ownership count. Copy allocates an
independent payload (no reference-containing buffers are introduced).

Non-null handles must decode and match an exact live allocation identity.
Descriptor length must equal allocation size minus two; tag must match the
requested scalar element type. Both checks and index checks occur before
store, copy allocation or output. Invalid/stale/null handles and malformed
lengths trap MemoryBounds; tag mismatch traps BufferTypeMismatch; negative
allocation sizes trap InvalidAllocationSize; out-of-range indices trap
IndexOutOfBounds. Generation exhaustion is checked by TryManagedAllocate.
Existing print validation is reused. Raw cell loads/stores retain the earlier
scalar-word semantics: compiler type checking is relied upon for typed
values. Descriptor tags are not authenticated allocation-kind metadata;
handwritten raw-address instructions can still forge or corrupt descriptors.
This is not an isolation/security boundary against arbitrary guest code.

The service eliminates per-element VM instructions for initialization and
copy, but host allocation, validation and payload traversal still occur.
Service atomicity is at VM instruction/suspension boundaries only. Do not
interpret VM instruction reductions as equivalent native hardware speedups.

## Benchmarks

Compare `--reuse-reference-slots`, `--compact-text`, and `--compact-buffer`.
Use 5,000,000 TIR budget and 30,000,000 VM steps. Expected checksums and
return values (not yet measured):

* buffer-traversal.tir: 32640 (256 writes, 256 reads).
* buffer-vector-add.tir: 32896 (256 elements, a[i]=i, b[i]=1).
* buffer-copy-stress.tir: 1000 (1000 independent copies of a 64-cell buffer).

Expected allocations/reclamations: 1/1, 3/3, 1001/1001 respectively, no
pinned words and no managed words remaining at normal exit. Compare stdout,
return, code and stack words, steps, and heap diagnostics. The four prior
text workloads should retain Phase 3E.5A measurements; no buffer services
are used there. Full .NET regression testing is required.
