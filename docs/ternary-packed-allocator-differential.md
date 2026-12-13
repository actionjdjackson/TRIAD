# Phase 4C.2 — Differential allocator validation

The original `TernaryHeapAllocator` is the behavioral oracle for the standalone
`PackedTernaryHeapAllocator`. No production source or guest ABI changes in this
phase. Both must pass their existing independent tests as well.

Run from the repository root:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~PackedAllocatorDifferentialTests'
dotnet test
```

The seeded test executes 100,000 **iterations** (five heaps, 20,000 each), with
at least one paired operation per iteration. Some iterations perform multiple
operations. Every paired operation checks expected exception type, return value,
logical snapshots, all diagnostic fields, invariants and modeled metadata
occupancy. Invalid operations must preserve the logical state. Seeds and heap
sizes are fixed in source; failures include seed, capacity and iteration. The
large heap uses bounded live managed block counts to keep the test practical.
Pinned allocations are limited to avoid degenerating into a permanently full
heap. A separate deterministic test fills a 32-word partition, fragments it,
checks first fit, stale handles, pinned behavior and live-word/span queries.

Overflow tests inject equivalent states into both implementations via reflection
(test code only). These are synthetic boundary fixtures, not histories produced
by billions of calls. They verify reference-limb rollover, full Int32 retain
overflow, generation-limb rollover, full Int64 generation exhaustion, failed
allocation count overflow and reclaimed-word count overflow. The overflow
checks explicitly require OverflowException and unchanged logical state and raw
packed storage. Reclamation-count overflow is not independently forced: under
the valid generation/allocation accounting invariant it cannot overflow while a
live allocation remains. Internal query methods are invoked via reflection to
avoid widening the production API. Private field names/layout are intentionally
coupled to Phase 4C.1 and must be updated if that implementation changes.

These tests are evidence of equivalence over the exercised cases, not a proof
for all operation sequences. VM-level guest output, memory, trap behavior and
profiling equivalence remain Phase 4C.3 work. The modeled metadata capacity is
not a physical memory or timing measurement.
