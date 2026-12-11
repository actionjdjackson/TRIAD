# UTF-9T v0.1 — experimental encoding contract

This is a TRIAD research encoding, not a Unicode Consortium standard or a claim of novelty. Unicode scalar identity is independent of storage. No normalization is performed; U+0000 is valid data, not a terminator. Surrogates U+D800–DFFF and values outside U+0000–10FFFF are invalid.

## Code units

A unit has nine balanced trits, with control at its most significant position (position 8). Control −1 means continuation, 0 means single, +1 means start. The eight payload trits represent signed B in [−3280,3280]; unsigned P=B+3280. Unit numeric value = 6561*C + P−3280. U below 6561 uses (0,U); otherwise use (+1,floor(U/6561)), (−1,U mod 6561). Reject overlong, truncated, wrong-control and invalid-scalar sequences. The complete Unicode scalar count is 1,112,064. The single-unit boundary is U+19A0; U+19A1 starts the two-unit range.

## Packing

Lane zero is least significant: W=u0+19683*u1+19683²*u2. Signed word range is ±3,812,798,742,493. A character may span words; a unit may not. Unoccupied lanes have numeric value zero (all zero trits, not encoded NUL). Do not count padding as scalar starts. Exact word count is ceil(unit count/3). Empty text has zero words.

The immutable host descriptor carries encoding ID, scalar count, code-unit count and words. ID 1 is library-local; no VM tag allocation has been made. Suggested future VM layout is [scalar count, encoding/version ID, unit count, payload words...]. No serialized byte format or VM ABI is committed yet.

## Research seams

ITernaryTextEncoding separates semantics from codec choice. Utf9TWord exposes extraction and occupied-lane scalar-start masks and counts. These are software reference operations using signed binary host integers; they are not physical ternary instructions. GetScalar validates the entire object, then skips words by scalar-start count. It is O(n), not constant-time. A validated view, streaming scanner and optional index are potential improvements. Masks are not a substitute for canonical sequence validation. Future hardware might extract control positions 8,17,26 in parallel, count beginnings and identify boundary state. Preserve this baseline while experimenting with new layouts and using all three balanced states in new ways. Compare logical trits, host bytes, decoded scalar throughput, memory traffic and eventual circuit timing separately.

.NET strings are strict UTF-16 boundary inputs; unpaired surrogates are rejected, not replaced. Output is UTF-16; standard .NET UTF-8 transcoding can provide external interoperability. No VM, compiler, ALU or existing tests are modified.
