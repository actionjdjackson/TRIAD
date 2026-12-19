# M1D-F3C-A — Proposed protected scalar array contract

Design checkpoint only. Baseline: F3B verified, 1484 passing tests, one existing skip; historical corpus 101 matching executable pairs. This document extends the F2 target contract, not the instruction set. Versions 1–4 and default target selection remain unchanged.

## Representation

A validated `buf<T>` reference occupies one 27-trit word containing the existing packed allocation handle. T is initially ti<1..27>, trit or bool. Each element occupies one full word, with its existing scalar value encoding (bool 0 or 1). No nested buffers, text, float, packed elements, array entry arguments or array returns in this stage.

One allocation contains length at offset 0, type tag at offset 1, and element i at offset i+2. Proposed tags: integer width 1..27, trit 28, bool 29; zero and other values reserved. Header is immutable in compiler-generated code after initialization. The tag is a representation invariant, not a security boundary: raw guest assembly can write header words through HSTORE. No new capability or hardware type enforcement is claimed. Compiler-generated access uses only SYS 13 heap calls, never raw heap addresses.

For count n, validate n >= 0 and n <= LogicalWords-2 before adding 2; negative count traps InvalidAllocationSize, count exceeding architectural capacity traps MemoryLimitExceeded. Actual available contiguous space and handle slots are checked by HALLOC. Zero-length arrays allocate two words and have distinct identities. Initialize header with HSTORE; payload remains demand-zero, without a loop of zero stores. Header writes consume physical capacity. A failure after successful HALLOC is terminal, and may leave a partially initialized allocation; do not claim multi-instruction atomicity. Do not publish the destination reference before initialization succeeds.

## Lowering and checks

Use existing validated AllocOp, LengthOp, LoadOp, StoreOp and BufferCopyOp. F3C-B implements alloc/len, C implements indexed load/store, D implements copy and lifetime policy. Concat and slice (source push/pop) remain rejected until separately implemented and tested. All unsupported operations, including unreachable ones, must be rejected before image publication.

Use r5 selector 3646 HALLOC (r0 count/result), 3647 HFREE (r0 handle), 3648 HLOAD (r0 handle, r2 offset, r3 result), 3649 HSTORE (r0 handle, r2 offset, r3 value). r1 becomes zero on success. Preserve live compiler values across these clobbers using stack homes. Load length before indexing; compare signed index against zero and length before computing offset. Invalid index traps IndexOutOfBounds, including empty arrays. Header reads must resolve a live handle; stale handles fault MemoryBounds. Validated TIR supplies element type; compare tag before element access, mismatch traps BufferTypeMismatch. Length conversion must preserve checked result-width semantics. Bounds checks must not narrow or wrap input values.

Source uses ti<40> for count and index constants and mem.len. Initially admit only proven word-representable ti<40> constants and length results, and explicitly audited checked conversions whose mathematical result fits a word. Reject general wide arithmetic, wide block parameters, wide returns and unproven conversions. Do not silently redefine ti<40> as ti<27>. Source forms requiring unsupported wide operations remain rejected. Add acceptance and rejection tests before broadening this rule.

## Value semantics and lifetime

TIR block argument transfers alias the same buffer; simultaneous copies preserve identity and cyclic edge behavior. Source array assignments already emit mem.copy; preserve this explicit deep copy, including zero length, rather than copying only the handle. Copy reads source cells and writes destination cells, with distinct allocations and no mutation of source. Initial copy may materialize zero pages; sparse-copy optimization is deferred. Failure during copy is terminal and may leave an unpublished partial allocation.

First implementation retains allocations until run end, matching the TIR interpreter's retention policy. Do not free a handle merely because an SSA name is overwritten or goes out of scope. F3C-D must design and verify alias-aware reclamation before enabling HFREE in compiled code; block transfers, loops, copies and last-use analysis must be covered. If early reclamation is introduced, document differences in allocation-budget behavior explicitly. No refcount header is reserved in this layout; a later ownership scheme may use compiler metadata or require an explicit ABI revision. Machine disposal ends all lifetimes; HALT does not itself imply zero live heap allocations.

## Resource and fault contract

TIR interpreter defaults (one million cells, ten thousand allocations) differ from architectural logical space, physical frames and handle capacity. Header words are not TIR cells. F3C does not claim resource-limit equivalence; compare semantic results under sufficient capacity, and separately verify target-specific exhaustion. TIR instruction budgets count original TIR operations; internal lowering loops and heap calls consume VM steps, not extra TIR instructions. Preserve existing budget ordering. Each heap syscall is fault-atomic under M1D, not the entire lowered array operation. No swap, process isolation, recovery handler or guest page-table API.

## Acceptance gates

- B: zero/one/large sparse allocations, header/tag, demand-zero payload, negative and excessive count, narrow length overflow, source ti<40> constants/length and rejection of unsupported wide values.
- C: first/last element, negative and length index, empty array, page crossings (indices 726/727 for page-aligned allocation), signed min/max, bool/trit, stale handle and type mismatch in low-level fixtures, no raw heap LD/ST.
- D: independent source copies, TIR aliasing, simultaneous block transfers, loops, zero-length copy, copy failure, lifetime/reclamation contract and stale handle tests. Retention remains default until safe reclamation is verified.
- E: shared-page isolation, header and payload pressure, sparse reads, failed first writes, independent machines, instruction-budget interruption, frame accounting and no claim of operation-level rollback.
- F: differential TIR/legacy/v5 where supported; source and direct TIR, explicit v5 CLI, historical legacy executable comparisons, full Release regression. Record resource-limit differences and unsupported fixtures. No performance or physical hardware claims.

Open decisions: reclamation strategy, concat/slice staging, packed element representation, wide arithmetic and any guest-enforced header protection. These require separate review; this proposal does not change runtime behavior.
