# CX6E1 · Source and TIR complex arrays

This checkpoint extends the existing typed buffer representation to
`buf<complex>` and `buf<complexp>`. It uses the approved two-component
arithmetic from CX1–CX5, and does not introduce new numerical rules.

## Source contract

```triad
var a: [complex] = [1 + 2i, 3 - 4i]
var b: [complex] = a
b[0] = 9i
a.push(5 + 6i)
let tail: complex = a.pop()
return a[0] + tail
```

The example returns `6 + 8i`. The same operations are supported with
`[complexp]`; each element uses its declared component format. The two
formats cannot be mixed implicitly. Array bindings remain explicitly typed.
Nested arrays and external complex-array entry arguments remain unsupported.

Both formats support literals (including empty arrays), indexing, assignment,
count, concatenation, slicing, scalar and array push, scalar and bulk pop,
copies and iteration. The default source profile copies on assignment.
The opt-in identity profile extends the existing named mutable aliases,
immutable snapshots and `~=` behavior to both formats. Explicit copies
(`:=`, `::=`, `.copy()`, `.deepCopy()`) are independent. Function
arguments, returned arrays and iteration snapshots retain their existing
value-copy boundaries. The host implementations provide eager snapshots,
not protected backing sharing.

## TIR and host runtime

Allocation and capacity allocation, load/store, length/capacity, reserve,
in-place/adaptive push, bulk push/pop, scalar pop, copy/snapshot, slice and
concat accept matching complex buffers. `mem.deepcopy` remains the existing
managed-string operation; source complex deep copies use `mem.copy`.
The validator rejects buffer-format mismatches and external complex inputs.
Complex values and buffers can flow through ordinary internal block parameters.

Every allocated element is initialized to two canonical finite zeros.
Existing host budgets count logical **elements**, not guest architectural
words. Replacement staging and allocation limits retain their existing
semantics. Scalar and bulk adaptive/geometric growth candidates are clamped
to the two-word protected array geometry: floor((logical words - 6) / 2).
This is a growth-policy bound, not a new host allocation or reserve limit.
Each executed TIR memory instruction costs one step; internal element
copies are not individually charged. Complex cells are immutable numeric
pairs, so a value copy requires no recursive child copying.

NativeAOT's generated C# runtime shares the checked host memory implementation.
The generated local classification also treats bulk-pop results as buffers,
not inline scalar values (for all supported element types).

## Verification and scope

```sh
dotnet test tests/TIR.Tests -c Release \
  --filter 'FullyQualifiedName~ComplexArray|FullyQualifiedName~ComplexNativeAot|FullyQualifiedName~ComplexTir|FullyQualifiedName~ComplexSource'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ComplexTargetTests
dotnet test TRIAD.slnx -c Release
```

Tests cover both formats, source assignment profiles, self-append, copy and
snapshot independence, function/return/iteration boundaries, all growth
policies, direct TIR memory operations, canonical zero, checked traps,
budgets, type rejection, text round trips and NativeAOT export/replay.
Native Apple Silicon execution requires the author's macOS test run.

The raw expanded-v6 protected guest services from CX6D are unchanged.
[CX6E2](complex-cx6e2-compiler.md) now connects complex array compiler lowering
to explicitly identity-enabled expanded-v6. Default/v5 VM, C11, RV32I and direct REBEL6 complex paths remain
unsupported. This checkpoint does not add a selector, protected tag,
register convention or default profile change. [CX6F](complex-cx6f-acceptance.md) consolidates cross-backend/model replay and documentation before returning to M1 closure.
