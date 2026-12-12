# Compact compiler reference homes (Phase 3E.3)

`--compact-references` (API: `compactReferences: true`) enables the preceding ownership and spill reuse modes. Programs with owned references use compact heap initialization (2202). Pure scalar programs retain the scalar-only path.

Reference home coloring uses width one rather than two. Scalar homes remain disjoint. The existing two-word edge staging stride and one-word scratch reservation are deliberately retained. Staging stores packed reference words directly; non-permutation edges retain before replacing outgoing owners. Permutations and direct forwarding move packed words without refcount changes. Identity edges remain elided.

Fresh legacy allocation results are encoded using 2203 before storage. Borrowed results are encoded then installed through 2199; cleanup installs packed null through 2199. Literal caches test the decoded address, not the signed packed word. Every legacy reference operand is decoded using 2201 before use; a second raw address operand preserves the first in r6. r6 is otherwise temporary in managed mode (buffer copy uses it only after decoding its source). Decode modifies r0, r1, r2 and r5; subsequent legacy service setup occurs after decoding. Buffer allocation generation scratch remains separate.

No monitor or image format change is required beyond Phase 3E.2. Legacy modes keep their previous emitted instruction sequences. Compact mode enforces the existing compact generation limit. This is not full raw memory access generation protection, trap unwinding, or native hardware implementation. Conversion overhead may offset storage gains; measure code words, stack words, instruction count, heap peak and available contiguous memory separately. Phase 3E.4 can reduce the staging stride.
