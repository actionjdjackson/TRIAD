# Phase 4A.2 — Packed allocator metadata v1

Status: proposed normative implementation contract for Phase 4B; no runtime changes.

## Source contract

Verified against `tools/TernaryVm.Core/TernaryHeapAllocator.cs`, `TernaryVmMachine.cs`, `TernaryVmInteger.cs`, `CompactHeapReference.cs`, and `tests/TernaryVm.Tests/TernaryHeapAllocatorTests.cs` in the reconstructed Phase 3E.7C tree. The Phase 3E.7D patch adds research tooling only.

The standalone allocator is single-threaded, nonmoving, first fit in increasing address order. Its block fields are `int Address`, `int Words`, `HeapBlockState State`, `int References`, `long Generation`. Retain uses checked Int32 increment. Generations and cumulative statistics use checked Int64 arithmetic. Allocation generations are globally monotonic within an allocator instance; successful allocations alone increment generation and allocation count. Free and pinned reference counts are already zero in the existing implementation.

The standalone generation limit is Int64.MaxValue (9,223,372,036,854,775,807). VM legacy paired references have a separate positive signed 27-trit limit (3,812,798,742,493); compact references have a separate limit (1,162,261,466), optionally lowered by the VM constructor. Preserve the monitor's existing prechecks, ordering and traps, including its generation check before invoking allocation. Do not narrow standalone limits to guest limits. This format does not change the guest reference ABI, image versions, compiler, heap ceiling, RAM or ISA.

## Descriptor encoding

An ordered table in protected, separately accounted storage holds three 27-trit words per active block. Trit positions are zero-based from the least significant end. `W0`, `W1`, `W2` denote increasing metadata word addresses, not a single 81-trit signed integer.

| Word | Start | Width | Field |
|---|---:|---:|---|
| W0 | 0 | 8 | Address |
| W0 | 8 | 8 | Length |
| W0 | 16 | 1 | State (signed -1 free, 0 managed, +1 pinned) |
| W0 | 17 | 10 | Reference count low |
| W1 | 0 | 27 | Generation low |
| W2 | 0 | 13 | Generation high |
| W2 | 13 | 10 | Reference count high |
| W2 | 23 | 4 | Reserved, all zero |

Unsigned fields use the existing centered-residue mapping: for width n, radix R=3^n, encode u in [0,R-1] as u if u <= (R-1)/2, otherwise u-R. Decode a negative centered value by adding R. Each limb is encoded independently. Split references using quotient and remainder by 3^10=59049; split generation by 3^27=7625597484987. Recombine the *decoded unsigned limbs* using checked arithmetic or a wider temporary. Never concatenate centered limbs as if they were a single balanced integer. Validate combined values against Int32.MaxValue and Int64.MaxValue respectively; the larger representational capacities are not permitted semantic values. In particular, 3^40-1=12157665459056928800 is below UInt64.MaxValue, so unsigned 64-bit intermediates suffice. Check before narrowing to signed types.

W0 permits structural scans without reading generation. W1 contains the entire low generation limb, with W2 needed for extended identity or high refcount. This layout deliberately revises the earlier provisional 17/23 split: a complete generation limb occupies a native word and extension fields share W2. No hardware latency advantage is assumed. All reads/writes are counted when actually executed; zero high limbs cannot be assumed without checking or a separately specified invariant.

## Canonical validity

Address 0..4095, length 1..4096, exclusive end <=4096; additionally each block fits the configured heap interval. Free: refs=0 and gen=0. Managed: refs in 1..2147483647 and gen in 1..9223372036854775807. Pinned: refs=0 and gen positive. Reject wrong word widths, invalid ranges, nonzero reserved trits and invalid state combinations. All-zero descriptor is invalid (zero length). It may be used as inactive-slot fill, never as an active record. Address zero with positive generation is legal for standalone allocation; VM restrictions remain independent. Codec validation proves representation, not provenance.

## Table and global state

For capacity C=end-start, provision C descriptor slots (3C metadata words), active prefix of N descriptors, ordered by start address. C may be zero. No active descriptor exists for an empty heap. No artificial metadata exhaustion below the payload capacity: every descriptor spans at least one word, hence N<=C. Initial nonempty heap has one canonical free descriptor. Split inserts a suffix and shifts later slots; coalescing removes slots and shifts later slots. Clear vacated slots to zero; count those writes. Host containers may implement the backing memory but must not hold authoritative decoded block records or an unreported index. Transient decoding is permitted.

For the initial full packed design, reserve 16 global 27-trit words: six one-word unsigned fields (start, end, active count, capacity, live words, peak live words), then five two-word counters (generation, allocations, reclamations, reclaimed words, failed allocations). Each counter uses low 27 and high 13 trits with the remaining 14 high-word trits zero; semantic range 0..Int64.MaxValue. Retain generation and allocations separately for initial contract fidelity, even though they are equal. This is a proposed logical accounting/storage layout for Phase 4C, not a claim about current host memory. Immutable capacity can later be derived or moved to configuration registers. Diagnostics derive pinned words, free words, free/live block counts and largest free block exactly as before. Any cached or extra authoritative state must be explicitly specified and counted.

Worst-case C=4096: descriptor capacity 12288 words, plus 16 global words = 12304 words (332208 trits). Active storage = 3N+16 words. Guest RAM remains 4096 words; this separate capacity is a real modeled cost, not free storage. No concurrent reader, asynchronous interrupt or multiword atomicity guarantee is introduced.

## Operation compatibility

- Constructor: preserve range validation and empty interval behavior.
- TryAllocate: reject nonpositive sizes; first suitable free descriptor by ascending address; return false/default handle and checked failed-allocation increment on no fit. Check generation/allocation counter overflow before mutation on successful fit. Allocate at the start of the free block, managed refs=1 or pinned refs=0; split only when remainder positive. Update live and peak counts.
- GetSize, Retain, Release: locate exact live base and generation; stale/unknown handles throw InvalidOperationException. Interior addresses do not validate as handles. Retain pinned is a no-op; managed retain overflow throws OverflowException without mutation. Release pinned returns false; managed refs>1 decrement and return false. Last release checks cumulative counters before mutation, clears identity and refs, marks free, coalesces left then right, returns true.
- ContainsLiveWord accepts interior live addresses; ContainsLiveSpan requires exact live base and 0<=words<=block length. Preserve zero-length span behavior. Snapshot returns detached, ordered logical records; diagnostics preserve all fields and accounting. Partition covers exactly [start,end), adjacent free blocks forbidden; live generations unique, positive and <= global generation; allocations-reclamations=live block count; generation=allocations; peak >= live and <=capacity.
- Allocator does not own guest payload RAM. Monitor initialization/reclamation clearing, error mapping, slot replacement and existing compact/legacy generation prechecks remain unchanged. Preserve current failure precedence; do not convert standalone overflow into a new guest trap as part of this phase. Prevalidate multiword changes before committing expected logical errors; host OOM/process failure recovery is outside scope.

## Phase 4B codec acceptance

Implement pure checked Pack/Unpack and field updates using shared TritFieldAlu and immutable TritNumber; no string conversion in production routing. Use an independent arithmetic/digit oracle in tests. A single-field update preserves unrelated bits, validates the complete resulting descriptor; no persistent intermediate invalid state. Compound transitions (e.g., managed to free) use a validated complete replacement. Test every legal address and length individually, boundary combinations (0, 3280, 3281, 4095/4096), reference limb rollover 59048/59049, generation limb rollover 7625597484986/7625597484987, centered sign boundaries for each limb, Int32/Int64 maxima and first invalid values, free/pinned canonical rules, invalid reserved bits, widths, malformed encodings, randomized round trips and field isolation. Test arithmetic overflow rejection independently of billions of actual retains/allocations. No new guest opcodes needed.

## Phase 4C–E acceptance

Use original allocator as differential oracle: compare returns, exception types, snapshots and all diagnostics after each deterministic and seeded random operation, including failed requests, stale handles, pinned blocks, zero-size heap, both-neighbor merge, full one-word partition and generation/refcount boundary cases via controlled test fixtures. VM integration must be optional and preserve existing guest images, output, results, RAM and heap statistics for the same executable. Keep separate logical metadata read/write totals (including global state, descriptor shifts and clearing), peak active and reserved words, search iterations, splits, merges and routing widths. Do not add metadata transfers to guest RAM counters without a separately labeled combined metric. Compare against Phase 3E.7D baseline; report host timing separately from architectural work and retain drift warnings. Protected metadata is a modeled isolation boundary, not a guarantee of physical security or native performance.
