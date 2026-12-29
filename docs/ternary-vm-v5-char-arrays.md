# M1D-F3C-E3D-C4I-A — Protected Unicode character arrays

## Recorded design and scope

The author selected the first option: a single 27-trit word per Unicode
scalar, with absolute protected-array tag 81. U+0000 is the natural
demand-zero payload value. Reserve tags 30–80 for floating-point formats,
including the deferred range-oriented format/tag 32. Packed character
storage remains an independent future optimization. No existing signed
tag, allocator geometry, image version, or compiler default is changed.

The source/TIR `char` is exactly one Unicode scalar, not a UTF-16 code unit
or grapheme cluster: values U+0000 through U+10FFFF excluding U+D800–U+DFFF.
The v5 scalar word is the nonnegative scalar code point. This is the same
scalar representation used by the legacy typed-entry target, but not its
array tag or header layout. No string representation is selected here.

Hypothesis: with this representation, the protected word-based allocator
and its candidate preflight are reusable without changing page or frame
accounting. Fresh and copied NUL values need no nonresident payload page
stores. Unicode validation has a guest/host cost; no timing, frame savings
under general workloads, native hardware or energy claim follows
from this correctness checkpoint.

## ABI and supported operations

The unchanged three-word header contains length, capacity, signed element
tag. +81 is growable and -81 fixed. Each live element is stored at offset
i+3. There is no sentinel conversion, separate char allocation, reference
count or packing. Header initialization is the existing multi-syscall
sequence, not an atomic whole-array transaction.

The parameterless opt-in v5 compiler accepts scalar char literals,
ordinal char comparison, selection and block transfers, and raw scalar
returns in r0 (raw result metadata, as for the existing scalar code
point representation). String literals and comparisons, text formatting,
printing, typed entry and legacy text services are still excluded from v5.
No modification to source char or string semantics is introduced.

- Allocation, len, capacity, load, store and copy share the integer/float
  array ABI. Typed indices check bounds and signed tag before payload
  access. Loads and stores validate scalar range and reject surrogate
  halves, trapping InvalidEncoding (the existing scalar Unicode trap).
  A fresh NUL cell is a valid raw zero, including on nonresident pages.
- Copy preserves the length, capacity, signed policy and independent
  identity. It validates nonzero live cells before copying, skips zero
  words into the freshly allocated destination, and never reads spare cells.
  A terminal copy fault may leave an unpublished partial destination.
  It is not whole-operation atomic.
- Bounded push checks capacity, then validates and writes the scalar,
  and publishes length only after successful payload storage. A pop
  validates the raw scalar before publishing the shorter length.
  Explicit NUL append/store still consumes backing if the page was
  nonresident; pop leaves spare storage and does not detach a page.
- HRESERVE selector 3651 accepts positive expected tag 81 with signed
  header ±81. Its exact-capacity stable-handle transaction is unchanged.
  Like other scalar formats, relocation copies raw live payload and skips
  zero writes; it is not a typed read of existing cells. Forged malformed
  cells trap on subsequent typed load/pop/copy, not at relocation.
- HPUSHADAPT selector 3653 retains its opt-in enable gates and register
  convention. r0 is the handle, r2 an exact scalar code point (including 0),
  r3 positive 81. After handle/header checks and before candidate selection
  or mutation, it validates r2 against the Unicode scalar range. Invalid
  characters trap InvalidEncoding; valid values use unchanged spare,
  fixed-full, fallback, staging and post-detach preflight logic.
  Success changes only r1 as before, preserving the original r2 value.
  Failure preserves heap/register state except the attempted step and
  documented diagnostics.
- The conservative static reclamation proof admits char buffers in the
  same cases as other non-reference-bearing single-word arrays. char
  elements are values, not handles. TIR alias transfers retain identity,
  and copies remain independent.

The existing compiler's opt-in CompileWithAdaptivePush and
CompileWithGrowingPush now lower char-valued push and zero-argument pop
to the corresponding supported TIR mutation operations. Ordinary Compile
still uses concat/slice; general concat/slice, array-valued push, pop-many,
source capacity declaration syntax and string/struct arrays remain separate
work. Existing legacy target selections still reject the new mutations.
The array tag is a compiler representation invariant, not a type
security boundary for handwritten raw guest assembly.

## Verification gates

The tests cover NUL, ASCII, supplementary Unicode, the two valid
surrogate-adjacent boundary values, and U+10FFFF; invalid negative values,
surrogates, values above Unicode range and values exceeding 32 bits;
sparse multi-page copies, fixed capacity, bounds, malformed raw cells,
typed TIR validation, source adaptive/fixed-factor lowering,
alias/copy semantics, conservative reclamation, stable handles, candidate
fallback and preflight under physical/logical pressure. Verify the old
integer and F27 tests as well. No changes to existing benchmark datasets.

```sh
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~CharArrayGrowth
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~CharArray
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~CharAdaptive
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~AdaptivePush
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

Record actual author-side execution before marking verified. A subsequent
character workload experiment may measure the fused-vs-original comparison
and zero-density effects; no character benchmark results are inferred
from the C4G integer or C4H float data.
