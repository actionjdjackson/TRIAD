# CX6C · Width-aware protected complex array mutations

[CX6B](complex-cx6b-protected-heap.md) implemented allocation, typed load,
indexed store, snapshots and reclamation under the internal heap-only
complex capability. CX6C completes its mutation and independent-result
heap operations. The approved tags and two-component storage layout
are unchanged. Existing guest images and compiler paths are unchanged;
no selector numbers, register contracts or new guest flags are enabled
here.

## Operations

| Heap operation | Capacity and ownership behavior |
| --- | --- |
| Reserve | No-op up to current element capacity; exact reserve above it, if mutable and feasible |
| Append | One pair, no growth; detaches a shared backing if needed |
| Push | One pair; exact-minimum capacity growth |
| Adaptive push | One pair; 3×, 2×, then ceil(1.5×) candidates |
| Pop | Returns both canonical scalar words; clears both stored components |
| Bulk push | Existing policies 0 (no growth), 1 (1.5×), 2 (2×), 3 (3×), -1 (adaptive); handles self/alias/snapshot overlap |
| Bulk pop | New independent suffix; original identity retains its capacity and signed policy |
| Copy/deep copy | Independent backing, original capacity and signed policy; both forms equivalent for unmanaged pairs |
| Slice/concat | Independent mutable backing of exact result length |
| Clear | Length zero, capacity and signed policy preserved |
| Shrink | Mutable capacity becomes length; exclusive handle preserved |

The managed identity and backing ownership semantics remain those approved
for the primitive array profile. Aliases share the identity and observe
its mutation. Snapshots own separate identities and share storage until
a write. A copied array is never a snapshot. Fixed-capacity arrays can
perform mutations within the existing capacity; attempts to grow or
shrink that capacity reject. A zero-count bulk pop creates an independent
empty mutable result without detaching the source backing; empty bulk
push and zero-length clear are no-ops.

## Width-aware implementation

The shared unmanaged copy-span, bulk and replacement engines accept
validated scalar or complex descriptors. Logical element offsets are
converted into checked word offsets; complex backing size is 4 + 2*C.
The capacity maximum uses the two-word element width. Growth candidate
selection counts elements; page preflight, allocation, clearing and
reclamation count words. Legacy scalar and managed-string entry points
remain type-restricted and retain their established semantics.

Exclusive relocation retains the original backing handle and generation;
the old extent remains live throughout final-image preflight and staging,
so a source frame cannot be borrowed before commit. In-place shrink
updates capacity in elements even though the allocator shrinks an extent
in words. A shared replacement changes the backing link only when the
new sparse image has been fully planned and constructed.

For single-element append, preflight covers the union of both destination
pages and the length word; bulk append similarly preflights every
destination page. Strict scalar decoding checks both input components
before modifying either. Explicit zero in-place writes may materialize
cold pages. Sparse copy or replacement writes only nonzero words.
When popping, the complete pair is decoded before publishing either
result or changing length. Nonzero old slots are cleared on exclusive
pop, so no cold page is materialized just to erase a zero. On shared
bulk pop, the prefix backing, suffix backing and suffix identity are
planned together; all required frames and all handles must be available
before constructing either result.

No child ownership edges are introduced, and existing managed-string
multiplicity handling is untouched. These changes do not promise pair
atomicity for arbitrary guest stack or raw-memory instructions, which
remain out of scope.

## Verification

```sh
python3 -B verification/cx6/generate_heap_vectors.py |
  diff -u verification/cx6/heap_vectors.tsv -
python3 -B verification/cx6/generate_mutation_vectors.py |
  diff -u verification/cx6/mutation_vectors.tsv -
python3 -B -m unittest discover -s verification/cx6 -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVmComplexArrayIdentity'
dotnet test TRIAD.slnx -c Release
```

The direct-heap replay adds 24 scenarios and 1,332 operations (1,201
accepted, 131 rejected). It checks every output word of single pop,
the signed tag, values, capacity, length, identity/backing groups and
counts, live words and mapped/resident pages after every operation
against an independent Python model. The previous 922-operation CX6B
fixture reproduces unchanged. Incoming values are exact packed scalar
words, including canonical zeros, NaN, infinities, and subnormals.
The focused suite has 23 tests spanning both CX6B and CX6C; the new
targeted tests include exact, geometric and fallback growth, fragmented
reserve/retry, real 729-word page-crossing append (including pair zero),
self-bulk appends, fixed/mutable policies, malformed second components,
mixed tags, empty and shared bulk pop, frame/identifier exhaustion and
retry, tail-page reclamation and complete release.

The new independent mutation model explicitly preflights the complete
destination image before releasing an exclusive old extent. It is
separate from the historical D7E two-stage research allocator experiment
and leaves the earlier fixtures intact. The generated replay checks
heap behavior only; constrained physical and identifier rejections
are tested separately in production-heap tests.

## Next checkpoints

[CX6D](complex-cx6d-guest.md) enables the approved expanded-v6 guest HIA
pair-register contract under the established identity capability and
exercises selectors, trap ordering, and register preservation.
CX6E: integrate source/TIR and supported backends. CX6F: complete
cross-backend and guest verification plus documentation. M1 remains
open, including external simulator verification.
