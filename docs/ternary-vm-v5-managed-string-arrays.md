# C4J-D4A — heap-only managed string arrays

Baseline: C4J-D3A, including D1A-fix1. The author approved the host-side
bounded final-release scratch model on 2026-12-20 after comparing it with
modeled protected ternary scratch. This is a correctness reference toward
the TMOM v0.5 string-array edge contract; physical scratch provisioning
and accounting are separate research work.

## Layout and admission

Use the existing opt-in enableStringOwnership profile. Only the internal
heap API can create managed string arrays in this checkpoint. No change
to guest selectors, image formats, source assignment, TIR, or target
lowering. Raw arrays retain their existing three-word headers.
The subsequent [D4B guest ABI](ternary-vm-v5-string-array-services.md)
exposes these operations under its own opt-in flag.

| Physical word offset | Managed string array |
| --- | --- |
| 0 | Positive 27-trit reference count |
| 1 | Length |
| 2 | Capacity |
| 3 | Signed tag: 82 growable, -82 fixed capacity |
| 4 onward | One packed string reference per capacity slot |

Every live slot owns one obligation for its nonzero child, even when
the same string occurs repeatedly. Empty string is the zero handle and
owns no allocation. Inactive slots are zero and own no children; parent
aliases do not create new child edges. An empty array itself is not null:
it has an identity and four header words (capacity may be positive).
The maximum logical capacity is LogicalWords minus four, further
restricted by the available contiguous extent and identifiers.

Trusted managed-array kind is a lazy sparse host set keyed by the complete
handle, separate from managed-string kind. No authoritative count or
child mirror exists. Raw HALLOC cannot manufacture either kind even if
its contents mimic a header. Raw HFREE/HLOAD/HSTORE/HRESERVE/adaptive
push reject both managed kinds. The public host Release method also
rejects managed objects; internal typed final-release paths may destroy
their extent. Host Read/Write still allow trusted diagnostic inspection
and fault injection. No unforgeable ownership capability is claimed.

## Internal operations

All calls are synchronous. No guest steps or resumable budget stops can
interleave a transaction. Descriptor validation (same policy as HREF)
checks the live identity, trusted kind, positive count and extent/header;
string edges require valid string descriptors but do not rescan UTF-9T.
Canonical text is checked when constructs are created and by HSTRCHECK.
A zero array reference is not a valid array even for array-specific
validation/retain/release. Generic guest HREF is still scalar-only here.

| Operation | Obligation effect |
| --- | --- |
| CreateManagedStringArray(length, capacity, fixed) | Allocate parent count 1; initialize all slots as canonical empty strings |
| ManagedStringArraySize | Validate header and return length/capacity |
| ManagedStringArrayReference(+1/0/-1) | Retain, validate or release one parent owner |
| LoadManagedStringElement | Retain the child for an owning result |
| StoreManagedStringElement | Validate incoming/displaced children; retain incoming, publish, release outgoing |
| AppendManagedStringWithinCapacity | Retain child and publish slot and incremented length |
| PopManagedStringElement | Clear live slot, decrement length, transfer the slot's obligation to the result |

Identity store validates but does not transiently retain, including when
the count is maximal. An owning load may fail on retain overflow. Pop
never needs a retain and works even when all frames are occupied. The
caller must release or transfer each nonzero owning load/pop result.
Spare append on both signed tags is permitted; a full array traps
IndexOutOfBounds in this expressly capacity-limited helper (adaptive
growth is not exposed yet). No copy of either sort, concatenation, slicing,
clear-in-place, general array graphs or typed array guest ABI is included.

Create validates signed length/capacity before narrowing and preflights
all nonzero header writes before consuming an identifier. Store and
append preflight retained counts and every required new frame before
changing any word. Slots with zero value remain demand-zero: writing
zero to a nonresident slot does not allocate a frame, unlike raw HSTORE.
A cleared resident slot is zeroed. Positive count and nonzero length
words already have backing. Invalid shapes trap InvalidAllocationSize
on creation; a corrupted typed header/count traps InvalidEncoding.
Stale/null array handles trap MemoryBounds, wrong kinds
BufferTypeMismatch, invalid signed index IndexOutOfBounds, retain at max
ArithmeticOverflow, insufficient extent/identifier/frame capacity
MemoryLimitExceeded. Failure preserves payloads, extents, frame state
and counts; test-only diagnostic scratch high water may advance.

## Last-parent release

When a release would take the parent count from one to zero:

1. Traverse live slots only, skipping nonresident pages (all zero).
   Validate each nonzero child identity/kind/descriptor. Aggregate
   occurrences by full generation-tagged handle in a temporary host
   dictionary.
2. Compare each multiplicity against the child's authoritative count.
   Any insufficient count is InvalidEncoding. Neither validation pass
   mutates the modeled graph.
3. For each distinct child, reclaim the entire leaf if its count equals
   the multiplicity; otherwise subtract that multiplicity using the
   checked ternary ALU. Then reclaim the parent. Never write a live zero
   count. Reclamation of disjoint extents sharing a page keeps the frame
   until its last allocation disappears. No new guest frame is needed.

The temporary dictionary has one entry per distinct nonzero live child
and is bounded by the number of managed string handles and installed
resident words (at most 531,441 entries; actual admissible counts are
smaller due to headers, children and image/stack occupancy). No
preallocation based on logical array capacity. It is discarded after
the transaction. ManagedStringArrayScratchPeakEntries measures maximum
distinct entries in any such attempt, including a rejected preflight,
not bytes, cumulative allocations, hardware operations or modeled
storage. Actual host allocations and timing are unmeasured here.
A minimal future packed table would require at least two modeled words
per entry plus indexing/provisioning overhead. Reserve or otherwise
guarantee reclamation scratch availability before adopting a modeled
table; reclamation cannot rely on acquiring an already-exhausted
ordinary frame pool. Host exceptions such as actual host OOM are
outside the VM guest-resource trap model, as for current allocations.

## Hypotheses and acceptance

A parent of capacity C adds exactly 4+C logical words. With one child
repeated twice and no external owners remaining, a valid last-parent
release should reclaim both allocations, including their count words.
The one-page trace deliberately fills 729 logical words with a parent
of capacity 720 (724 words) and a one-word-payload string (5 words).
It should finish all 128 generations using two identifiers, with zero
remaining words/frames after every iteration and scratch peak one.
Another fixture exhausts every physical frame and predicts that a cold
nonempty append/store rejects without retaining, while final release
needs no extra frame and frees the last heap frame.

Thirteen tests include layouts, aliasing, duplicate edges, owning
load/pop, identity replacement/overflow, invalid descriptors and stale
references, aggregate insufficiency with multiple children, failed
allocation, frame-exhaustion atomicity, raw guest service protection,
a deterministic 400-operation comparison with an independent list
model, and the repeated one-page trace. These expected results are
not execution evidence until the .NET gates pass.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

Next: review typed selectors and managed parent HREF dispatch; extend
reservation/adaptive growth and shallow copy/slice/concat with atomic
batch preflight; then integrate compiler-owned string-array roots and
approved mutability/copy semantics. Deep-copy graphs need their own
multi-allocation preflight and topology contract.

The subsequent [D5A shallow construction checkpoint](ternary-vm-v5-managed-string-array-copy.md)
adds heap-only copy, slice and concatenation with aggregate child retains.
