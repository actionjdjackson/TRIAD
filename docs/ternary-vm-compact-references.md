# Compact heap references — phase 3E.1

Standalone experimental codec for the existing `HeapHandle(int Address, long
Generation)` in TernaryVm.Core. No allocator, VM instruction, monitor, image,
compiler, ownership or storage-layout changes. The codec uses existing
`TritNumber` words, not a binary packed integer as its public representation.

## Encoding

Positions 0–7 (least significant) encode the address; positions 8–26 encode
allocation generation. Each unsigned field uses its centered residue modulo
3^width: C(x,m) = x if x <= (m-1)/2, otherwise x-m. The balanced integer
represented by the complete word is

    H = 6561 * C(G, 1162261467) + C(A, 6561)

For extraction, take the centered remainder of H modulo 6561, then divide the
remaining value by 6561. Convert each negative field back by adding its radix.
This is intentionally not ordinary signed division of the original word.
Field boundaries do not carry into each other. The direct codec writes and
reads the two fields independently; it does not convert the whole word to an
integer. Host scalar arithmetic and string construction still occur; this is
not an implementation of a hardware extraction instruction.

Address range: 0..4095 inclusive. Unused address patterns 4096..6560 are
reserved and rejected. Generation range: 1..1162261466 inclusive. The single
canonical null is (0,0), represented by 27 zero trits; all other generation-zero
patterns are invalid. Address zero with a positive generation is valid, as
in the standalone heap allocator. Null is not an allocated object.

Both paths produce identical words and reject wrong-width words, invalid
handles and reserved encodings. Encoding errors are ArgumentOutOfRangeException;
malformed 27-trit words are FormatException; wrong width is ArgumentException.
`NextGeneration(0)` returns 1; at the upper bound it throws rather than wrapping.

## Integration requirements (phase 3E.2 and later)

The current heap allocator still has its original long generation counter;
this phase does not impose the compact limit on existing VM execution. Before
integrating compact allocation, enforce the limit before any allocation or
heap metadata mutation and define a guest-visible exhaustion trap. Both pinned
and managed allocations consume generations under the existing global counter.
Never silently truncate or wrap a generation, even if the heap becomes empty.
Do not reset a counter while stale handles may survive. Decoding only validates
format; actual liveness/provenance still requires the original allocator lookup.
Handles are not authenticated and are scoped to their allocator instance.
Raw address-only access is not made safe by this codec.

A future compact slot can reduce reference storage from 54 to 27 logical trits.
No such runtime storage reduction is measured in this standalone phase. Compare
code size, instruction counts and monitor work after integration; do not infer
hardware latency, energy or binary-versus-ternary superiority from host code.

## Tests

`dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~CompactHeapReferenceTests`

Tests cover every valid address at eight generation boundaries, all 6561
address patterns at three selected generations, randomized handles, null,
known field vectors, wrong widths, invalid handles, exhaustion and stale
allocation identities. This is not exhaustive over all 3^27 words.
