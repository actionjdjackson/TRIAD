# C4J-D5A — failure-atomic shallow string-array construction

Baseline: author-verified D4D, including guest reserve/adaptive push.
The author approved reuse of the bounded temporary host-side
multiplicity table approach for batch retention on 2026-12-20,
with modeled ternary scratch as a later research alternative.
This is a heap-only checkpoint; no new SYS selector, image format,
compiler lowering, source semantics flag, or default changes.

## Results and ownership

All three operations use the same four-word protected header and
independent parent identity. A successful result owns a count-one
array; every nonzero live destination slot owns one child obligation.
The source parent(s), their counts, and slots are unchanged. Only
the counts of referenced immutable strings are increased. Duplicate
slots, including self-concatenation, require their full multiplicity.

| Internal helper | Result length | Result capacity | Signed policy |
| --- | --- | --- | --- |
| CopyManagedStringArray(source) | Source length | Source capacity | Preserve |
| SliceManagedStringArray(source, start, count) | count | count | Growable |
| ConcatManagedStringArrays(left, right) | Sum of lengths | Sum of lengths | Growable |

Slice uses full signed start/count operands like TIR mem.slice;
a source half-open start/end interval will be converted by the
compiler. Reject negative or out-of-range start/count with
IndexOutOfBounds; check count against length minus start rather
than adding potentially overflowing operands. An empty slice at
length is valid. Concat validates left then right parent, widens
the length sum, and rejects a result beyond LogicalWords minus
four with MemoryLimitExceeded. All zero-length results have
nonzero identity, including copies of zero-capacity fixed arrays.
Unused destination capacity starts demand-zero; spare source
slots are not inspected, copied or retained.

Parent validation uses the existing trusted managed kind and
descriptor, so disabled ownership profiles, null/stale handles,
wrong kinds and malformed headers retain existing trap categories.
Children are validated by trusted string kind and descriptor,
as in D4A typed load/store; immutable UTF-9T payload is not scanned.
These operations rely on the typed-slot invariant rather than
reconstructing the entire existing ownership graph. They do not
repair a positive but inconsistent count injected by a trusted
diagnostic caller.

## Transaction

1. Validate input shapes, then walk the selected live source spans
   in result order, skipping nonresident pages and zero words.
   Validate every nonzero string descriptor and aggregate prospective
   edge counts by its full generation-tagged handle. Check each
   authoritative child count against MaximumCount minus multiplicity
   before mutation. A failed retain traps ArithmeticOverflow.
   The table contains multiplicities, not a second count mirror.
2. Probe first-fit logical extent and identifier availability
   without consuming either. Count distinct nonresident destination
   pages for all **nonzero** header words and selected nonzero
   handles. Because result addresses strictly increase even for
   self-concat or reverse-address sources, one last-page variable
   suffices. No source frame can pay for a copy, since neither
   source is detached. If any resource fails, return
   MemoryLimitExceeded with result zero and no allocation, page
   mapping, retain, reference publication or generation change.
3. Commit once with the preflighted destination. The shared constructor
   helper writes the initial header, adding the trusted kind only
   after all children have been retained and copied. Increase each
   distinct positive child count with one checked ternary ALU add
   of the aggregated multiplicity. Existing positive count words
   are resident. Repeat sparse traversal to write nonzero handles
   in result order. No spare words need writes. Publish the new
   parent reference last. Source logical extents are disjoint
   from the destination, even when they share a resident page.
   No guest-visible interruption occurs. A violation of a
   preflighted resource promise is an implementation failure.

All modeled failure paths finish before any mutation. As for
D4A/D4C, arbitrary host process failure/OOM is outside this guest
fault model. Neither the source nor the result is a raw allocation
kind that could bypass typed ownership.

## Scratch and predicted cost

ManagedStringArrayCopyScratchPeakEntries is a new independent
host-only diagnostic: maximum number of distinct nonzero children
in any shallow construction attempt (including preflight rejection).
The existing final-release scratch diagnostic is unchanged.
The table holds at most one entry per distinct selected live
managed string, also bounded by installed memory; it is allocated
only as needed and discarded at transaction return. Self-concat
can double multiplicity but never the number of distinct entries.
No temporary payload buffer, page set, persistent child mirror,
or modeled protected scratch frame is introduced. Actual host
bytes, timings and hardware costs are unmeasured. A future
protected dictionary would need at least two modeled words per
entry (handle and multiplicity), plus indexing and provisioning;
compare its resource and timing costs as a separate experiment.

Expected traversal work is linear in the selected page spans,
resident source cells and distinct strings, plus existing allocator
first-fit and destination extent mapping costs. Three sparse walks
trade repeated reads for no payload-sized temporary buffer.
Copying a capacity-C parent adds exactly C+4 logical words and
one identifier (no new strings). Slice/concat add result length+4.
Child retain writes are one per distinct nonzero child instead of
one per slot. These are analytical predictions, not performance
measurements. GrowthMetrics can still observe normal allocation
and resident-frame peaks; these calls are not reserve/adaptive
growth requests or relocations. No existing metric schema changes.

## Verification

Ten new heap test methods check independent copy with alias counts
and fixed/growable capacity, dirty spare omission, empty identities,
sparse cross-page slices, reverse-address concat and self-concat,
aggregate overflow at max-1, invalid/stale kinds and wide slice
bounds, missing extent/identifier, cold-payload frame exhaustion,
split nonzero headers, and 100 deterministic list-model iterations
with profiling on and off. Expected checks include:

* A two-occurrence child at max-1 rejects a batch of two or more
  new edges before any mutation; a subsequent one-edge slice can
  reach maximum using the still-unissued final identifier.
* With a capacity-729 parent and five-word ASCII child occupying
  two resident pages, the copy header fits but the nonzero
  destination slot needs a cold third page. With zero free frames
  the copy rejects; a zero-only slice succeeds with the next
  previously unissued handle and no new physical frame.
* Once sources and results are released, all heap extents,
  children, mappings and resident pages should be reclaimed.

These are test expectations until .NET execution is observed.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayCopyTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

D5B exposes shallow construction through the
[guest string-array services](ternary-vm-v5-string-array-services.md).
The subsequent [D6A deep-copy checkpoint](ternary-vm-v5-managed-string-array-deep-copy.md)
adds independent string allocations with preserved internal sharing
and a multi-object resource preflight. Compiler integration and general
object-graph traversal remain later increments.
