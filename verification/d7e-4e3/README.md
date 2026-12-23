# D7E-4E3A/B: floating-point array preparation

This directory is an isolated, independent verification package for protected
floating-point arrays. It changes no VM/compiler code, no ABI, no selector, no
type-tag assignment, and no files under `verification/d7e-4e2b/`. The workload
operations are abstract adapter inputs; they do not prescribe future VM method
signatures.

## Architecture audit

### Float values and encoding

The implementation spells parameterized formats `tf<P,E>`; `E` is exponent
width. The validated TIR range is `P=2..256`, `E=2..9`
([`TirType`](../../src/TIR.Core/Ir.cs)). `float` aliases `tf<18,9>` and
`floatp` aliases `tf<21,6>`. `floatr` is still planned as `tf<15,12>`, which
exceeds the current exponent-width limit; it has no implemented format or
protected-array tag ([float-array contract](../../docs/ternary-vm-v5-float-arrays.md)).

For a format `(P,E)`, the exact field and finite-value rules are:

```text
H    = (3^P - 1) / 2
L    = (3^(P-1) + 1) / 2
Emin = -(3^E - 1) / 2
Emax = -Emin - 1
value = m * 3^(e - (P-1))
```

Finite significands satisfy `|m| <= H`, with `Emin <= e <= Emax`. Zero has
one representation, `(m=0,e=Emin)`. Nonzero `|m| < L` is subnormal and is
valid only at `Emin`; `|m| >= L` is normal. Thus the smallest positive
subnormal is `3^(Emin-(P-1))`, the largest positive subnormal is
`(L-1)*3^(Emin-(P-1))`, the smallest positive normal is
`L*3^(Emin-(P-1))`, and the maximum finite value is
`H*3^(Emax-(P-1))`. The implementation rounds exact rationals, supports
gradual underflow and exponent-boundary rounding, and distinguishes nearest
even-rank ties from nearest-toward-zero ties
([`FloatingPointTypes.cs`](../../src/TRIAD.Float/FloatingPointTypes.cs),
[`FloatRounder.cs`](../../src/TRIAD.Float/FloatRounder.cs)).

The current VM scalar codec concatenates the balanced-ternary exponent field
and significand field into one F27 word. For `P+E=27`, the exact packed
integer is `e*3^P + m`. It supports only `tf<18,9>` and `tf<21,6>`; both occupy
one 27-trit word. Their canonical scalar zero is nonzero. Protected float
array payloads alone interpret an all-zero word as a zero sentinel; typed
loads translate it to canonical scalar zero, and copies retain nonzero
encodings without re-rounding
([`TernaryVmFloatCodec.cs`](../../tools/TernaryVm.Core/TernaryVmFloatCodec.cs),
[`ternary-vm-v5-float-arrays.md`](../../docs/ternary-vm-v5-float-arrays.md)).

### Protected tags and namespace conflicts

The protected-array namespace currently uses:

| Absolute tag | Existing meaning |
|---:|---|
| 1–27 | `ti<1..27>` |
| 28 | `trit` |
| 29 | `bool` |
| 30 | `tf<18,9>` |
| 31 | `tf<21,6>` |
| 32–80 | Reserved for float formats/extensions |
| 81 | `char` |
| 82 | Managed string-array kind, not a primitive element tag |
| 83 | Managed string-object kind |

These are not the scalar typed-entry tags. The scalar codec uses format IDs
`1` for `tf<18,9>` and `0` for `tf<21,6>`, with separate computed entry tags
14617 and 15382; typed-entry array requests add 20000. Do not copy those
values into the protected-array registry.

There is a documentation conflict that must be resolved before assigning tag
32: the historical protected-array roadmap proposed `tf<15,12>`/`floatr` at
32, while the later C4H-B contract explicitly leaves 32 reserved and says
`E=12` is outside current support. This audit assigns no alternative. Tags 81,
82 and 83 remain occupied as above and must not move.

The existing protected identity allocator admits integer tags 1–27, trit 28,
bool 29 and char 81, but not float tags. Its current descriptor and payload
accounting assumes one word per element. The separate F27 float-array path
supports tags 30/31 with a three-word legacy array header and one word per
element; it is not yet wired into generalized two-word identities and
four-word backing headers
([`ExpandedVmHeap.PrimitiveArrayIdentity.cs`](../../tools/TernaryVm.Core/ExpandedVmHeap.PrimitiveArrayIdentity.cs),
[`ExpandedVmMemoryProfile.cs`](../../tools/TernaryVm.Core/ExpandedVmMemoryProfile.cs),
[`TernaryVmBackend.cs`](../../tools/TernaryVm.Backend/TernaryVmBackend.cs)).

### Variable-width storage and registry proposal

Under the existing exact exponent-plus-significand field representation,
`P+E=27` fits exactly one word. `P+E<27` fits within one word but has no
current F27 codec/array tag. `P+E>27` cannot be represented as those same
uncompressed fields in one 27-trit word. A dense-field estimate is therefore
`max(1, ceil((P+E)/27))` words per element: `tf<20,9>` and `tf<28,9>` estimate
two words; `tf<256,9>` estimates ten.

That count is an exploratory dense-field sizing assumption, not an approved
multiword encoding or ABI. The current codec does not specify field splitting,
padding, word order, or multiword validation. A rank/compressed encoding could
have different widths; do not treat the estimate as a final layout decision.
The model retains exact exponent/significand fields and uses the count only
for capacity and page-budget exercises.

The two-word identity and four-word backing headers can remain unchanged if a
stable protected tag uniquely identifies each format and its element width.
The implementation would then need width-aware allocation-size validation
(`4 + capacity*width`), element addressing (`4 + index*width`), copying,
capacity limits, and reclamation. The current `capacity == allocation_words -
4` check and one-word indexing would need corresponding updates. A tag must
not be inferred from `P` or `E` arithmetically: 30–80 has only 51 slots for a
much larger parameter space.

Proposed registry policy, pending approval:

1. Keep tags 30 and 31 immutable and map them to the two implemented F27
   formats.
2. Keep a single explicit table from protected tag to canonical `(P,E)`,
   scalar encoding, element width, and zero-sentinel rule. Aliases resolve to
   the same format entry.
3. Keep 32 unavailable until the historical conflict is reconciled; do not
   shift char 81 or string kinds 82/83.
4. Assign later curated formats only through a reviewed table entry. If all
   TIR formats must be protected-array formats, design a versioned registry or
   descriptor extension rather than exhausting the tag range or inventing a
   formula.

For a multiword array element, the protected zero sentinel must describe the
entire element encoding. Individual zero words cannot independently mean
float zero. The decoder must distinguish an all-zero sentinel cell from a
nonzero, potentially partially-zero encoded cell. The precise multiword
sentinel/validation rules remain unapproved.

### Layer and value-semantics boundary

The TIR interpreter stores immutable `TirValue` objects in typed cells and
supports the declared float formats; NativeAOT supports float-bearing
programs. The expanded VM float-array contract is narrower: only the two F27
formats. RV32I and direct REBEL6 do not support float arrays
([target matrix](../../docs/targets.md)).

This suite treats `alias` as the protected identity-handle operation required
by the D7E-4E2B architectural model. It does not redefine source array
assignment: the current source contract says ordinary `=` copies arrays,
while TIR buffer handles may alias ([array contract](../../docs/arrays.md),
[`CONTRIBUTING.md`](../../CONTRIBUTING.md)). Source-level assignment or
compiler lowering should not be changed as part of this preparation.

## Independent verification package

- [`float_model.py`](./float_model.py) uses integers, tuples of balanced
  trits and `fractions.Fraction` only. It models exact canonical fields,
  special values, the array-only zero sentinel, observable alias/snapshot
  behavior, and a separate identity/backing COW architecture.
- [`generate_workloads.py`](./generate_workloads.py) deterministically
  generates the two workload files. Semantic steps contain observable values
  only. Architectural steps separately contain identity groups, backing
  groups, reference counts, detachment counts, exact stored fields, allocator
  state and failure/retry expectations.
- [`semantic_workloads.json`](./semantic_workloads.json) is a value-semantics
  oracle; it contains no protected tags or COW expectations.
- [`architecture_workloads.json`](./architecture_workloads.json) is an
  architectural oracle and explicitly labels unregistered element widths as
  estimates, with no tag assignment.
- [`test_float_model.py`](./test_float_model.py) verifies the exact model and
  deterministic workload expectations.

The format matrix is `tf<2,2>`, `tf<18,9>`, `tf<21,6>`, `tf<20,9>`,
`tf<28,9>`, and `tf<256,9>`. It includes positive/negative finite values,
subnormal and normal boundaries, extrema, infinities, NaN, exact F27
round-trips, fixed/growable arrays, zero length with capacities 0/1/4,
identity aliases, independent snapshots, same-value and changing writes,
invalid types/indices, logical/identifier/frame exhaustion, transactional
retry, and final reclamation. Exact encoded fields are copied unchanged.

The architecture model is an independent deterministic oracle, not VM
execution evidence. Its first-fit extent and page budgets model logical space,
frame pressure, ownership and atomic staging so a future test adapter can
compare VM results without assuming the adapter's API. It does not model
children or child-object reference counts; float elements are scalar values.
No new selector or implementation-specific VM signature is encoded.

## Run and results

From the repository root:

```sh
python3 verification/d7e-4e3/generate_workloads.py --suite all
cd verification/d7e-4e3
python3 -m unittest -v
```

The targeted implementation checks used during preparation were:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmFloatArray
dotnet test tests/TIR.Tests -c Release --filter "FullyQualifiedName~FloatMemoryTests|FullyQualifiedName~FloatTirTests"
dotnet test tests/TRIAD.Float.Tests -c Release --filter "FullyQualifiedName~FloatValidationTests|FullyQualifiedName~RoundingBoundaryTests|FullyQualifiedName~FloatingPointV04Tests"
```

Preparation results: **19 Python tests passed**. The generated matrix contains
**10 semantic cases / 102 steps** and **13 architectural cases / 145 steps**,
including three transactional failure/retry cases (logical words,
identifiers, and physical frames). Targeted .NET results: **14 VM float-array
tests**, **47 TIR float
memory/scalar tests**, and **29 float validation/rounding tests passed**;
zero failures and zero skips in those filtered runs. The full Release
solution suite was not run for this verification-only change.

## Decisions still required

1. Reconcile tag 32's historical proposal with the later reserved-tag
   contract before assigning it.
2. Approve a canonical multiword field encoding, width/alignment, and
   whole-element zero-sentinel rules before implementing formats with `P+E>27`.
3. Decide whether protected arrays will support only a curated set of formats
   or all TIR-legal `(P,E)` pairs, and version the registry/ABI if needed.
4. Keep this protected identity work distinct from source array assignment and
   from the existing F27-only float-array ABI. Production wiring belongs in
   its authorized implementation checkpoint.

## D7E-4E3C: typed protected-element codec

[`ProtectedFloatElementCodec.cs`](../../tools/TernaryVm.Core/ProtectedFloatElementCodec.cs)
adapts the existing F27 scalar codec for protected tags 30 and 31 only. Its
span-based `IProtectedElementCodec<T>` shape receives or emits a complete
element, allowing a later implementation to use more than one word without
changing the caller contract. This implementation reports one word per
element and rejects any other span length. It neither reads nor writes VM
memory and does not add a format registry; the scalar F27 codec remains the
authority for canonical encodings.

The current one-word whole-element zero sentinel is raw all-zero storage,
which decodes to the format's canonical scalar zero. Encoding scalar zero
emits the sentinel; strict scalar F27 encoding of zero remains nonzero. Future
multiword support should treat a cell as the zero sentinel only when **all**
its words are zero. A zero word within a nonzero multiword encoding is not by
itself a sentinel.

Proposed dense-field storage layout, pending separate approval:

1. Let `W = max(1, ceil((P+E)/27))`; each element occupies `W` consecutive
   27-trit words, and capacity remains measured in elements.
2. Form the scalar field stream as the existing exponent field followed by
   the significand field, both most-significant trit first. Left-pad the
   stream with zero trits to `27*W`, then divide it into `W` words in
   increasing-address, most-significant-first order. `P+E=27` retains the
   existing F27 word exactly.
3. The cell sentinel is the all-zero `W`-word sequence. Any other sequence
   must be decoded and validated as one complete field stream; copies retain
   the exact words without numeric conversion or re-rounding.

This layout is a candidate only; it assigns no tags to formats beyond 30/31.
Tags 32–80 remain reserved. Padding direction, field ordering and validation
must be approved before using this representation in the VM.

Cross-page writes to a future multiword cell must be transactional. Before
modifying any word, validate the entire encoded element, determine every
logical page touched, and preflight/reserve all required frames. Stage the
complete `W`-word result; only after all pages are available may the VM commit
the element. On failure, leave every word of the prior cell unchanged. During
COW detachment or backing replacement, also leave the old backing, reference
counts and identity-to-backing link unchanged until the new backing and its
required pages are ready. The current one-word adapter does not implement this
memory transaction.

The intended D7E-4E2B protected identity model treats ordinary assignment of
an identity handle as sharing the same identity. The current source-array
contract instead specifies value-copy assignment (`=`); the adapter does not
change compiler lowering or decide that language-level discrepancy. Any
source-semantic change needs an explicit contract decision.

Focused adapter coverage is in
[`ProtectedFloatElementCodecTests.cs`](../../tests/TernaryVm.Tests/ProtectedFloatElementCodecTests.cs).

### D7E-4E3C validation

The adapter-focused run reported **5 passed**. The previously run float
filters reported **85 VM tests**, **108 TIR tests**, and **52 float-format
tests** passed, with no failures or skips.

The full Release solution suite was run with:

```sh
dotnet test TRIAD.slnx -c Release --logger "trx;LogFileName=triad-tests.trx" --logger "html;LogFileName=triad-tests.html"
```

Result: **2,022 passed, 0 failed, 1 skipped (2,023 total)**; the command
exited successfully. The skipped test was
`UnmodifiedSimulatorMatchesResultsAndExpectedTraps`. The HTML logger reported
an invalid NUL-character XML error for the Text and TIR test runs, although
the test runs themselves passed and the command returned exit code 0.

## D7E-4E3D: existing F27 identity-backed arrays (heap-only integration)

The production heap now admits tags 30 and 31 into the existing
D7E-4E2B primitive identity operations, using the D7E-4E3C codec at the
typed scalar/storage boundary. The signed header, layout, snapshot and
COW publication algorithms are shared with the existing primitive types.
There are no new guest selectors, compiler changes, formats or multiword
encodings. The source assignment contract is unchanged.

`ExpandedVmFloatArrayIdentityCowTests` reads the original JSON files
as test fixtures and compares exact field strings, not rounded host
floating-point values. The selected coverage is:

| Fixture | Cases | Steps |
| --- | ---: | ---: |
| Semantic, registered formats | 6 | 50 |
| Architecture, registered formats (excluding non-native frame pressure case) | 8 | 72 |

Four unregistered format cases in each file are intentionally not replayed.
The architecture's separate eight-word-page physical exhaustion case has
a native 729-word-page failure/retry counterpart exercising both registered
formats. The smaller-geometry logical and identifier cases check resource
outcomes and topology, not resident frame counts. The wrong-format value
case is mapped to the expected-tag mismatch of the actual heap API: raw
F27 bits alone do not encode the source type. Fixture creation initializes
only nonzero values after zero-initialized allocation; it does not
introduce an atomic initialized-create operation. Architecture checks
include raw live payload words (null means the protected zero sentinel),
metadata, groups, reference counts, detachments, live words/allocations and
resident frame counts when page geometries match. Free extent addresses,
free identifier counts and physical page addresses are not independently
compared. No original oracle expectation is rewritten.

Run from the repository root:

```sh
python3 -B -m unittest discover -s verification/d7e-4e3 -p 'test_*.py' -v
python3 -B -m unittest discover -s verification/d7e-4e2b -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ProtectedFloatElementCodec|FullyQualifiedName~ExpandedVmFloatArrayIdentity|FullyQualifiedName~ExpandedVmPrimitiveArrayIdentity'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

Patch-preparation evidence: the independent Python suites passed (19 float
tests and 23 primitive tests). .NET 10 was not available in the patch
preparation environment; the C# compilation and all execution gates must
still run on the author's machine. The C# workload counts describe intended
test coverage, not observed .NET execution results.
