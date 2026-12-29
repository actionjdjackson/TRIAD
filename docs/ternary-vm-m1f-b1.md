# M1F-B1 · Integrated managed object pages and lifetimes

December 27, 2026. The author reported [M1F-A](ternary-vm-m1f-a.md)
passing on macOS. M1F-B is split into managed page integration (B1)
and stack/guard and loader activation (B2) so they can be verified
independently. This is the next isolated M1 host-reference checkpoint
under the [frozen P1–P4 contract](ternary-vm-m1a/contract.md).
No v1–v6 image or executor, compiler, TIR, source-language behavior,
selector binding or guest trap number is changed.

## Single context and scalar authority

The private context exposes one lazily created protected handle table
using the exact same process incarnation as its page root. That table's
backing arena holds automatically managed pages through the context's
global commitment ledger. Raw and code mappings, the manually reserved
managed placeholders from M1F-A, and this automatic arena cannot overlap
at page granularity. Automatic pages are inaccessible even at unused
word offsets to raw numeric reads, writes, copies and raw extent
release. The current internal arena operations are trusted, serialized
host methods reached only after handle/pin and object-field validation;
there is no guest service binding.

A backed object still has a disjoint logical word extent. Page coverage
is derived from that extent; an automatic page has one hold per
intersecting live backing, **not** one per local handle/alias, owner or
pin. Thus two objects in one private page commit just one page. A
multi-page object commits each previously unmapped page only once.
Existing code/raw/placeholder and automatic pages share the installed
capacity across all contexts. A request that would collide with an
incompatible page or exceed new-page headroom returns the existing
trusted placement status `MemoryLimitExceeded`, before slot/generation
publication. No new status values are assigned.

Scalar data of integrated objects resides exclusively in the attached
M1F-A page frames. The old sparse word dictionary is not populated
when the arena is connected to a page root; the standalone M1E
constructors remain for historical independent replay. A read from
an authorized nonresident page yields zero without frame materialization.
A first scalar write, including zero, must materialize a frame and
can fail transactionally through the bounded provider. Owning fields
continue to be separate protected **host reference metadata** relative
to the backing. Typed loads/stores maintain M1E-C's ownership graph
and leave the underlying scalar positions zero. A nonnull reference
does not itself rent a scalar frame. This is not yet the modeled
trit-level tagged-storage implementation.

## Lifetime and reclamation

- A protected backing holds each intersecting page until its final
  ordinary-owner/pin lifetime ends. Releasing a local handle slot
  while pinned does not drop its backing's pages or child edges.
- On final reclaim, clear only the object's scalar subranges on
  resident pages; decrement its holds. Unrelated neighboring objects
  and their edges/payload remain unchanged. The last hold removes the
  automatic mapping and returns its frame to the scrubbed provider.
  Nonresident pages do not need materialization to reclaim.
- Reusing a vacated word range on an existing shared page sees zeros;
  reusing a reclaimed page through raw or managed mapping sees zeros.
- Whole-context exit closes its protected handle table first, consumes
  owners and edge tokens, cancels pins (including pinned orphans) and
  removes all automatic page holds, then closes remaining raw/code
  mappings. Reusing a numeric PID does not confer old handle, pin or
  extent authority. Other contexts retain their private data.

## Transactional relocation

Preflight the valid unpinned object, range and overlap with other
objects. Stage existing nonzero scalar payload by relative offset.
Hold all destination pages before releasing the source pages; this
conservative intermediate commitment bound means a move can reject
when it temporarily needs more pages than installed, even if the
final layout alone would fit. This is an implementation boundary,
not a claim of optimal relocation or compulsory compaction.

Stage any missing destination frames needed for nonzero payload.
If commitment or staged-frame acquisition fails, discard the new
holds/frames without touching scalar data, the old descriptor,
generation, ownership edges, pin counts or existing residency.
On success, clear the old scalar extent, write the staged values at
translated offsets, drop old holds and update the stable backing
descriptor exactly once. Overlapping old/new extents and shared
neighbor pages are safe. Demand-zero portions with only zero values
do not force materialization of new destination pages (relocation is
a trusted sparse move, not a guest zero write). Owning fields follow
the stable backing, not the absolute scalar addresses. Pinned moves
remain rejected even when destination equals source.

The context invariant checker reconciles all object-covered automatic
page holds including pinned orphans, requires those pages to be live
managed mappings, and checks that every nonzero scalar word belongs
to exactly one live backing and no owning field. It retains graph
acyclicity and token/slot validation, and the global page ledgers
reconcile integrated managed, raw and code mappings. Counts are
modeled commitments/attached residency, not measured host RAM or
physical ternary costs.

## Verification

The independent [oracle](../verification/m1f-b1/generate.py) stores
dense *relative* per-object scalar values instead of absolute page
frames. It recomputes owners from roots and child adjacency, sweeps
unheld objects to a fixed point, derives page occupancy from live
extents and tracks a separate residency set. Eight seeded
220-operation scenarios use four installed pages and placements near
page and region boundaries and the final logical word. Each operation
compares result, complete object payloads, owning edges, slot/owner/pin
and reclamation counts, page permissions, region and commitment/
residency ledgers. The C# checker discovers children by authorized
borrows and pin loads, never by directly reading protected dictionaries.
All rejected model operations preserve their architectural snapshot.

| Outcome | Count |
|---|---:|
| Success | 881 |
| InvalidHandle | 317 |
| MemoryLimitExceeded | 207 |
| OwnershipViolation | 174 |
| ObjectBounds | 132 |
| ObjectBusy | 49 |
| Total | 1,760 |

The mandatory trace stages a two-frame relocation, fails the last
rental, retries, then verifies pin-held child lifetime and final
cascade/reuse. Six targeted tests additionally verify multiple
objects on one page with partial clearing, cross-context capacity,
raw/code exclusion and failed generation publication, overlapping
relocation with reference fields, shared-page lifetime during final
unpin, zero-write injection and conservative temporary commitment,
and PID reuse/complete exit cleanup.

```sh
python3 -B verification/m1f-b1/generate.py |
  diff -u verification/m1f-b1/vectors.tsv -
python3 -B -m unittest discover -s verification/m1f-b1 -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1PagedOwnership|FullyQualifiedName~M1ContextMemory|FullyQualifiedName~M1Ownership|FullyQualifiedName~M1Backing|FullyQualifiedName~M1LocalHandle|FullyQualifiedName~ExpandedVmHandleTests'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance record

On the Linux verification host, the focused Release suite passed all
40 tests; the full Release solution passed 2,188 tests with zero
failures and eight environment-dependent skips (seven native build/AOT
tests and the unconfigured external simulator). The M1E-A/B/C, M1F-A
and M1F-B1 Python verification fixtures reproduced successfully and
their tests passed. The M1 core Release build had zero warnings and
zero errors. The author subsequently reported macOS acceptance of B1.

## Remaining boundary

[M1F-B2](ternary-vm-m1f-b2.md) implements protected stack
growth/shrink, moving guard, validated loader and activation boundaries.
M1G privilege/fault frames and reviewed service binding, M1H quota delegation, M1I shared grant lifecycle,
M1J modeled metadata and P5 validation remain open. Standalone M1E
tests still use their own unpaged host model; integrated use must
start from a context's handle table, not combine two independent
authorities. No complete M1 guest kernel, OS or hardware is claimed.
