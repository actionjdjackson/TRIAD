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
