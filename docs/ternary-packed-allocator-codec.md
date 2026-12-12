# Phase 4B — Packed descriptor codec

Implements the descriptor portion of `ternary-packed-allocator-v1.md` without changing the allocator, monitor, compiler, or guest ABI. `PackedHeapDescriptor` holds three immutable words; `PackedHeapDescriptorCodec.Pack` and `Unpack` convert to and from the existing `HeapBlockSnapshot` logical record. The codec validates the full RAM interval; the future allocator must additionally validate its configured heap interval and allocation provenance.

The codec uses `TritFieldAlu.Insert` and `Extract`, and independent centered unsigned limbs. The generation recombination uses UInt64 because all 40-trit patterns fit that type but some exceed Int64.MaxValue. It rejects those patterns before narrowing. Production conversion uses digits, not strings. Tests use an independent biased base-3 digit oracle.

`WithAddress`, `WithLength`, `WithReferences`, and `WithGeneration` validate both the original and candidate descriptors and preserve all unrelated trits. They return new immutable descriptors, not mutable memory operations. `IncrementReferences` is a checked managed-only codec operation, not allocator retain (pinned retain remains a future allocator no-op). Use `Pack` with a complete logical record for compound state changes; no standalone state setter is provided because different canonical states require simultaneous identity or count changes. `NextGeneration` checks standalone counter overflow; VM generation ceilings remain separate. Invalid semantic input throws ArgumentException; malformed encoded input throws FormatException; checked increment overflow throws OverflowException.

The global 16-word metadata region, protected backing store, ordered table, lookup, splitting, coalescing, and metadata traffic accounting are deferred to Phase 4C/D. No physical atomicity or hardware speed claim is made. Full decoding for validation deliberately precedes each update; future selective accesses must retain the same semantics and be measured.

Tests: `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~PackedHeapDescriptorCodecTests` followed by `dotnet test`.
