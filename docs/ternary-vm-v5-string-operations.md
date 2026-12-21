# Expanded v5 string operations (C4J-B2)

Baseline: C4J-B1B. The author approved selectors 3659–3661 and
confirmed their register convention on 2026-12-20. This increment
extends the opt-in compiler and machine string-service profile without
changing the image format, source syntax, TIR semantics or legacy targets.

## ABI

SYS 13 dispatch uses r5. All inputs occupy full signed 27-trit words.
Each successful operation advances PC, consumes one attempted VM step,
sets r1 to zero and preserves registers other than its documented output.

| r5 | Service | Inputs | Output |
| --- | --- | --- | --- |
| 3659 | HSTRCMP | r0 left, r2 right string reference | r3 -1, 0, or +1 |
| 3660 | HSTRCAT | r0 left, r2 right string reference | r0 result reference |
| 3661 | HSTRSLICE | r0 source reference, r2 scalar start, r3 scalar count | r0 result reference |

Both compiler (expandedV5: true, enableStringServices: true) and machine
(enableStringServices: true) must opt in; disabled selectors remain
InvalidSystemCall. Compiler text.cmp3 retains the existing numeric
comparison lowering for char operands. String text.cmp3, text.concat
and text.slice call the new services. No extra TIR steps are charged.

## Semantics and resource model

- Compare lexicographically by Unicode scalar value, with shorter prefixes
  first. No normalization, locale dependence or UTF-16 comparison.
- Concat joins complete UTF-9T scalar sequences, including across
  three-unit word boundaries. Slice uses a scalar start and scalar count
  (not UTF-9T unit, UTF-16 code unit, or grapheme indices).
- Empty results use canonical reference zero, including a valid empty
  slice at the end. Nonempty concat and slice results always allocate
  independent immutable objects, even for an empty operand or a full slice.
  The compiler may forward their handles without cloning; these operations
  are not the language-level explicit copy or deep-copy feature.
- Validate complete source objects from left to right before comparison
  or construction, including invalid trailing padding after an early
  comparison difference. Invalid handles/tags/encoding preserve existing
  trap categories. Slice validates source first, then checks full-width
  nonnegative bounds before narrowing; start + count must not exceed the
  scalar count.
- Payloads are streamed with bounded local decoder and packing state.
  The existing CreateValidatedString preflights logical capacity, identifiers
  and physical page frames, then publishes an independently repacked
  canonical result. Unoccupied final lanes are zero; zero words remain
  demand-zero. Source objects are never mutated and no guest-sized
  temporary host array or host string is constructed.
- Compare has no modeled heap allocation; concat and slice use the
  existing demand-zero allocation protocol. Failure leaves the source
  and any existing heap contents, generations, extent/frame accounting,
  registers and faulting PC/SP unchanged.

Hypothesis: comparison needs constant auxiliary decoder state, and
concat/slice require only the result's modeled heap extent plus bounded
local repacking state; they need no guest stack staging. Traversal and
construction are linear in the validated input/output unit counts with
multiple passes and repeated unit reads. No performance speedup or
hardware cost claim is made.

Like B1B, this deliberately keeps constructed strings alive for the
execution lifetime, including temporary dynamic results. A loop that
repeatedly concatenates or slices may exhaust memory until ownership and
automatic reclamation are integrated. The opt-in is not a hostile-guest
capability system; raw assembly can still mutate or free extents. Print,
formatting, string returns/entry, copy assignment and string arrays remain
outside this increment.

## Validation

Direct heap tests compare exact canonical packed UTF-9T with the reference
codec across word alignment, supplementary scalars, zero units,
non-normalized strings and pages, check malformed input and exhausted
logical/physical/identifier resources, and verify source preservation.
Guest tests check successful register contracts, selector gates and
failure atomicity. Compiler tests compare source and direct TIR operations
against the interpreter and test full-width slice bounds.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmString
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

C4J-D1B introduces an opt-in [managed string ownership profile](ternary-vm-v5-managed-strings.md)
with retain/release and explicit runtime copy. The B2 profile remains
unchanged. Compiler ownership/borrowing and arrays of strings follow.
