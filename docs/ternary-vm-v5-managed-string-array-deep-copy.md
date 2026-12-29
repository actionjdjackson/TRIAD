# C4J-D6A — failure-atomic deep string-array copying

Baseline: author-verified D5B (guest shallow construction). The author
approved preserving internal sharing on deep copy. This is the heap-only
increment: no guest selector, feature flag, image, compiler, or source
semantics change. The existing typed shallow copy remains unchanged.

## Contract

`DeepCopyManagedStringArray(source)` returns a new managed parent with
count one, the same length and capacity, and the same signed fixed/growable
policy. Its inactive slots start demand-zero. A nonzero source child is
identified by its full generation-tagged handle, not by string content.
Exactly one independent managed immutable string is created per distinct
live nonzero child. For example, [A, A, B, A, 0] becomes
[A', A', B', A', 0]. A' has count three and B' count one, with no
extra temporary owning obligation. Equal text at different identities
remains distinct. Zero is the canonical empty string, including inside
a deep copy; even an empty parent has a new nonzero identity.

Source parent and child counts and slots are unchanged. No source frame
or logical extent is released or relocated. Either graph can be released
first; no destination string depends on the original allocation.
The full scalar encoding and canonical padding of each distinct child
are checked (as for scalar HSTRCOPY). As in D5A, the trusted typed slot
invariant is assumed: a positive but inconsistent source ownership count
injected by a trusted diagnostic caller is not repaired or reconstructed.
A source child count at maximum is not an overflow because no retain of
the source string occurs. Destination multiplicity is bounded by array
length, which fits well below the positive 27-trit count maximum.

## Allocation transaction

1. Validate the typed parent and each live nonzero child descriptor.
   Stream over resident live source slots only. For each first occurrence,
   scan its complete UTF-9T payload and record its descriptor and
   multiplicity; retain first-occurrence ordering independently of
   dictionary enumeration order. Inactive words are not inspected.
2. Request a read-only ordered batch first-fit plan: allocate the parent
   (capacity + four words), then each distinct child's exact extent
   (four-word header + packed payload words). The handle allocator
   checks unissued plus reusable identifiers, excluding retired ones.
   The logical allocator simulates the precise first-fit split algorithm
   using a private snapshot of free extents. Total free words alone
   are insufficient; the actual ordered placements must all succeed.
   Planning never reserves an extent or consumes a generation.
3. Preflight physical frames across the entire planned graph. Charge the
   union of currently nonresident pages containing a nonzero destination
   word. Parent header zero length/capacity, empty slots, spare array
   capacity, and zero packed string payload words need no write.
   A page shared by multiple destination objects is charged once.
   First fit may place a later, smaller object at an earlier address;
   the union must not assume monotonically increasing placement.
   Source frames are never borrowed. Reject as soon as the cold-page
   union exceeds the available frame budget.
4. Commit synchronously in the same order. Allocate the new parent
   header, then clone each string using the shared preflighted scalar
   string writer with its aggregate initial count. Revisit source
   slots to write corresponding new handles. Publish the parent kind
   and result last. Each allocation's address is checked against its
   planned first-fit address. No guest code can observe partial state.

All expected guest failures precede mutation. Invalid shape/identity,
wrong kind and invalid encoding follow the existing descriptor traps;
unavailable extent, identifiers or physical backing return
MemoryLimitExceeded. Result is zero on rejection. Logical allocations,
mapping, residency, count words, identities and generations are unchanged.
A violation of commit preflight is an implementation failure, not a
recoverable guest trap. Host process failure/OOM is outside the modeled
guest failure contract, as in D5A.

## Scratch and research predictions (not measured)

With D distinct nonempty children, F free extents, budget B free frames,
and P distinct required nonresident pages, scratch includes a handle-index
dictionary and D child descriptors/multiplicities, D+1 sizes and planned
starts, D clone references, an F-entry free-extent snapshot, and a set of
at most min(P, B+1) cold pages (B <= 729). F is bounded by the
number of live extents plus one; D by nonzero live slots and live
managed string allocations. No payload-sized array or persistent count
mirror is introduced. The source words remain authoritative. The scratch
is host-side, not charged to modeled ternary frames; a future protected
scratch implementation needs a separate provisioning policy and cost study.

The first-fit planning cost is O((D+1)*F) worst case plus O(F)
snapshot creation, deliberately matching the simple existing allocator.
Validation, frame preflight, and construction each stream each distinct string once;
the parent live span is traversed sparsely. The existing allocator can
still incur work proportional to destination mapped extent size.
Expected added logical words are capacity + four plus the sum of the
distinct children’s extents, and added identifiers are D+1. The required
frame count is P. No new profiling schema is introduced: existing growth
metrics observe normal allocation and residency, not reserve/adaptive
growth requests or relocations. Host timing, scratch bytes, and physical
hardware costs are unmeasured.

## Verification

The added tests exercise topology, equal-content separate identities,
different release orders, empty/fixed and sparse arrays, zero packed
text, source maximum counts, invalid descriptors and payloads,
disabled/wrong/stale parents, partial logical and handle exhaustion,
fragmentation, non-monotonic first fit, and shared cold-page accounting.
The allocator tests compare the batch planner with an independent
word bitmap and verify retired/reusable identifier behavior.

The independent algorithm model can be reproduced with
`python3 -B scripts/check_deep_copy_preflight.py`. Its 20,000 fixed-seed
layouts matched the bitmap/sequence oracle: 5,244 accepted, 8,663 logical
rejections, 5,186 identifier rejections and 907 frame rejections.
Among layouts reaching frame preflight, 713 had nonmonotonic placements.
This tests the algorithm model, not execution of the C# code.

Run on .NET 10:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~DeepCopy|FullyQualifiedName~BatchPlan|FullyQualifiedName~BatchFirstFit'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

Author-reported D6A verification on ARM64 macOS: all 20,000 independent
model cases matched, all 12 targeted tests passed, all 404 expanded VM
tests passed, and the full Release run reported 1,809 tests (1,808
passed, zero failures, one skipped). Two MSTest analyzer corrections
changed empty-collection assertions to Assert.IsEmpty before the passing
run. This is execution evidence for the heap checkpoint, not physical
hardware validation.

The subsequent author-approved [D6B guest service](ternary-vm-v5-string-array-services.md)
exposes the same transaction through selector 3675. That increment is
tested separately; compiler ownership and modeled scratch remain deferred.
