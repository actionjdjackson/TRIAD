# C4J-D3A — explicit scalar copies

Baseline: C4J-D2A (including D1A-fix1). The automatic-sharing and
reference-counted scalar string profile remains opt-in. This increment
exposes the previously approved explicit copies without changing the ABI,
array assignment/mutability contract, or executable format.

| Source form | Scalar string effect |
|---|---|
| `let b: string = a` | Share immutable value |
| `let b: string := a` or `a.copy()` | Independent copy |
| `let b: string ::= a` or `a.deepCopy()` | Independent copy |

A leaf string has no children to recursively copy, so deep and shallow
copies have identical allocation effects. Empty strings use the canonical
empty reference (zero, no heap allocation). Primitive value scalars
(integers, trits, bools, floats and chars) already copy by value: their
explicit copy forms introduce no new IR operation. All four string forms
evaluate the receiver/source once and lower to exactly one fresh
`text.copy` per explicit request. Reassignments require a named mutable
binding; declarations allow both let and var. The contiguous tokens
`::=` and `:=` do not change ordinary colon-based selection. Counted
for initializer and update clauses support named scalar copy assignment.

## Execution and ownership

The new validated IR instruction requires one string operand and a string
result. The interpreter and NativeAOT helper construct distinct nonempty
host strings; their existing host memory/budget model applies. The
expanded v5 backend supports text.copy only with enableStringServices
and enableStringOwnership enabled. It loads the borrowed operand into
r0 and invokes SYS 13 selector 3662 (HSTRCOPY). The VM service returns
a fresh owner in r0. The original remains live through the call; after
success the compiler transfers the new obligation into the result home
using the D2A replacement sequence. Each copy charges one TIR step.
A requested copy is not optimized away even if dead; the optional
expandedStringLastUse pass may release its result immediately after
construction. The ownership analysis records the copy result as a fresh
allocation and the operand as a use. Existing normal-exit cleanup applies.
No additional trap unwinding is introduced.

## Scope and evidence

Existing arrays and aggregates retain their prior assignment/copy rules.
Explicit array/aggregate copying, indexed/member copy assignments,
parameter ownership-mode modifiers, protected arrays of strings, general
object graphs, and expanded-VM entry and return of string handles are not
introduced here. A programmer may already explicitly copy a scalar string
argument at a call site (in admitted, inlined functions). Unsupported
TIR/backend profiles must reject the new instruction rather than imitate
a copy using an alias.

Hypothesis: equal-content nonempty copies are separate managed objects,
but do not change content comparisons. A fixture with one three-unit
literal and four explicit copies should reach five live managed objects
and 25 logical heap words with conservative retention; ordinary aliasing
adds no object. For a single-unit literal plus two unused copies, the
predicted peak is 15 logical words without last-use reclamation and
10 with it. All owners should be reclaimed at normal exit. These are
predictions for the .NET test gate, not measurements of physical hardware.

Eleven regression test methods cover parsing, static validation, content,
host identity, single evaluation, immutable bindings, rejected array
forms, counted loops, emitted NativeAOT code, managed identity, reference
counts, last use, reassignments, call results, profile gating and budgets.

```sh
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~ScalarCopyTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmStringCopyCompilerTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```
