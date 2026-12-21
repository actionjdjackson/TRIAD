# C4J-D4C — managed string-array reserve and adaptive growth

Baseline: verified D4B. Extend the established raw-array growth model
to the four-word managed array layout, without adding guest selectors
or changing the D4B spare-capacity HSAAPPEND contract. Existing
scalar array growth and its research profile retain their old defaults.
All new heap operations require the D4A managed-string kind/profile.

## Invariants and operations

ReserveManagedStringArray(reference, minimum) validates the managed
parent header and signed minimum. A minimum at or below the current
capacity is a no-op, including a fixed-capacity parent. Negative
minimum traps InvalidAllocationSize. A larger minimum on a fixed
parent traps IndexOutOfBounds. A growable parent reserves exactly
the requested capacity if a contiguous replacement extent and
frame budget are available; otherwise MemoryLimitExceeded.

PushManagedStringAdaptive(reference, string) uses the existing
ownership-aware spare append whenever capacity remains. If full
and fixed, it traps IndexOutOfBounds. If full and growable, it first
preflights the incoming string's retain, then tries the established
3x, 2x, ceil(1.5x) candidate order (initial capacity one). All
candidates are clamped to LogicalWords minus four, not the raw
array cap LogicalWords minus three, with duplicates removed after
clamping. Candidate failure from logical fragmentation, staging
frames or a nonzero post-detach append may select the next smaller
candidate; no alternative retries the child retain or changes its
count on failure. The constructor/header checks still validate the
parent count and extent before any candidate is considered.

Both operations share the existing disjoint first-fit relocation
transaction. The ordered staging writes now accept a header width;
for managed arrays offset zero (the positive parent count) is moved
unchanged, offset one is length, offset two is replacement capacity,
offset three is immutable signed type tag. Only nonzero live slots
are written, skipping nonresident source pages and excluding inactive
slots. No child obligations are created or removed by copying these
opaque live handles from one extent into another: the existing
trusted typed-slot invariant is preserved. Relocation is not an
independent array copy or validation of the entire child graph;
child descriptor validation is still required on typed accesses and
aggregate final release. Fault-injected graph corruption is not
repaired by relocation.

The replacement is never published as a second typed object. The
same handle/generation is redirected only after preflight and
staging succeed. Detach the old extent as storage, not via parent
final-release or child release. This preserves parent aliases,
the full parent count, repeated child slots and their counts.
New spare slots are canonical zero. A growing append retains its
new child once after a successful move, writes the slot and publishes
the incremented length last. Child counts remain backed even if
children share a source page. Neither operation consumes another
identifier, including when the handle is in its final generation.

## Frame preflight

Staging checks all four header destinations and every nonzero
live slot, charging each distinct required frame once before touching
memory or owner/page state. The source cannot fund staging. The
existing post-detach append proof may spend a frame released by an
exclusive source page outside the destination. A source page shared
with a child, other object or destination cannot pay this cost.

A nonempty incoming string requires backing for the appended handle.
An empty (canonical zero) string does not require residency at the
append slot. The length word is part of the staged header, so its
nonzero update is already backed. This distinction applies only to
the managed typed helper; raw scalar push still preflights even zero
payload stores. No new guest frame or scratch table is used for the
ownership transaction. Existing string-array final-release scratch
remains separate.

## Measurement

ManagedStringArrayAdaptiveMetrics is a separate opt-in instance of
the existing adaptive metrics schema, leaving scalar AdaptiveMetrics
and its research candidate controls unchanged. The same reconciliation
identities apply: attempts = failures + spare successes + growth
successes; candidates = logical + staging + append rejects + growth
successes. AppendStores is a successful logical append count, not a
physical write count (empty slot writes may be elided). Payload read/copy
counters count live handles, not string payload units. Existing shared
GrowthMetrics may observe explicit managed reserve work if enabled;
adaptive work uses its separate counters as before. No old recorded
baseline result is modified.

## Predicted evidence and tests

With 14 existing logical words (nine-word capacity-five parent and
five-word child), tail extent limits 33/28/26/25 total words should
select capacity 15/10/8/reject respectively. Both aliases still use
the same handle. Only successful append adds one child reference.

In a five-page layout with source pages shared by other allocations,
a three-frame budget should reject all nonempty append candidates
because the post-detach append page is cold and no source frame can
be freed. With the same layout, appending the canonical empty string
should select triple capacity without mapping a new resident payload
frame. Another fixture tests an exclusive source page that can fund
only the final nonzero append after detach, not staging.

Nine regression test methods cover adjusted maximum and candidate
order, reserve stability at final generation, logical and physical
fallback, split-header preflight, cold zero/nonzero append pressure,
exclusive source page funding, fixed bounds/incoming retain overflow,
metrics isolation/reconciliation and a deterministic 250-operation
list/capacity comparison with profiling on and off. These predictions
are not execution evidence until the .NET tests pass.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayGrowthTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmAdaptivePushTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmHeapRelocationTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

The subsequent [D4D guest ABI](ternary-vm-v5-string-array-services.md)
exposes these same transactions under the existing opt-in flags. It
does not modify the tested D4C growth algorithm. Shallow/deep copy,
slicing/concatenation and compiler integration remain distinct increments.
