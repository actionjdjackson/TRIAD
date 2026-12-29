# C4J-D7C-1 — typed string-array mutation and construction

Baseline: author-verified C4J-D7B (11 targeted, 421 expanded VM tests,
1,825 executed full-regression tests passed, one skipped).
This increment extends validated TIR and expanded v5 lowering only.
The author approved separating these operations from opt-in source
growth and bounded-count lowering (D7C-2).

## Hypothesis and verification boundary

Existing typed guest transactions should preserve parent aliases,
capacity policy and independent shallow-construction results, with
no raw array access or duplicate child retain on pop. Conservative
counted homes should reclaim every owner on normal exit, including a
revisited pop or construction definition. In a bounded loop with
fixed-size parents and short strings, live modeled storage should
remain bounded (one heap page suffices). These are predictions until
the targeted and full Release execution gates pass.

No new guest ABI, image format, parser syntax, default compiler flag,
source growth selection or last-use optimization. Existing raw
scalar-array and scalar-string profiles must remain unchanged.

## TIR and lowering contract

| Validated operation | Existing selector | Ownership / result |
| --- | --- | --- |
| mem.reserve | HSARESERVE 3670: r0 parent, r2 minimum | Borrow parent; preserves its identity |
| mem.push.inplace | HSAAPPEND 3668: r0 parent, r2 string | Borrow both; guest owns new edge |
| mem.push.adaptive | HSAPUSHADAPT 3671: r0 parent, r2 string | Same, with independent adaptive flag |
| mem.pop | HSAPOP 3669: r0 parent | r3 transferred child; install once, no retain |
| mem.slice | HSASLICE 3673: r0 parent, r2 start, r3 count | r0 fresh parent; exact-length growable |
| mem.concat | HSACAT 3674: r0 left, r2 right | r0 fresh parent; exact-length growable |

Full signed operands are passed without narrowing; existing admitted
count definitions and width restrictions remain. No raw header addresses
or raw allocator services are emitted for these managed operations.
The typed service handles failure preflight and manages child edges.
The compiler registers fresh and transferred results through the D7B
conservative replacement machinery, releasing an old permanent-home
occupant on dynamic revisits. Successful pop is distinct from load:
the removed edge becomes the result owner, not a second retain.
The new ownership-analysis origin is TransferredReference (scalar pops
remain Scalar). Raw static release still excludes string-element buffers.
Expanded string last-use with array types remains rejected.

The validator admits only matching string-array/string types alongside
existing admitted types; no generalized unsupported scalar/float
widening. The interpreter reuses its typed buffer operations, clearing
a popped string from the inactive host slot. Its adaptive candidate
ceiling matches the managed four-word header limit, with duplicate
clamped candidates removed. The interpreter still models host-cell
budgets, not guest frames, headers, identity generations or reference
counts. A reserve/push/copy failure in a fragmented or physically
exhausted VM need not match a host-budget outcome without equivalent
resource constraints. NativeAOT, macOS C, RV32I/REBEL6 and legacy VM
retain their previous mutation support boundaries.

The expanded API still requires enableStringServices,
enableStringOwnership and enableStringArrays. Adaptive additionally
requires enableAdaptivePush on both the compiler and VM. Under the
approved D7B fail-closed capability policy, a missing runtime adaptive
gate traps on first adaptive service use (prior allocations may remain
live on terminal trap). No source switches changed: an existing source
push fallback that emits mem.concat may now compile when the other
operations are admitted. General ti<40> count arithmetic, including
the ordinary source pop subtraction, remains outside the expanded
subset. In-place source growth semantics and bulk/argument-order
integration require D7C-2 review.

## Predicted verification

Six new TIR tests cover exact types, origins/uses, first-feasible
host-cell candidates, host failure atomicity, clearing a popped inactive
slot, and explicit negative target emission. The old char-array test
now tests char mismatch without incorrectly rejecting string growth.

Eight new managed compiler test methods exercise the full service map,
TIR alias mutation, exact-reference-count terminal trap, fixed-capacity
and invalid-range cases, one-page adaptive fallback, construction and
reserve exhaustion, recurrent ownership homes, profile mismatches and
source fallback, TIR-step budgeting and VM single-instruction resume.
Expected values include:

- A borrowed parent alias sees length 3 and capacity 9 after reserve,
  appends, growth and pop; independently constructed slice retains
  capacity 3 after pop; combined scalar result 19.
- Before a terminal empty-pop trap, a single nonempty child has
  exactly six obligations (literal, original edge, two concat edges,
  two transferred pop result homes); the empty slice has no edges.
- In the controlled one-page layout, initial capacities 175, 180,
  240, 290 select 525, 360, 360, failure respectively. The corresponding
  host cell budget is 729 - 13 in this particular layout, derived from
  two four-word headers and a five-word child. This is not a general
  conversion between modeled VM words and host allocation cells.
- A 200-visit loop should return 400, finish in one heap page, reclaim
  every live object, and have a conservative 80-word upper bound on
  logical high-water (not an exact measured peak).

Run on the author's .NET 10 development machine:

```sh
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~StringArrayGrowthTests|FullyQualifiedName~CharArrayGrowthTests|FullyQualifiedName~OwnershipAnalysisTests'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayCompilerTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

The workspace does not supply a .NET SDK, so patch applicability and
static inspection are not Release test execution. All new results
above remain analytical expectations. No performance or physical
hardware claim is made.

### Subsequent source increment

[C4J-D7C-2A](ternary-vm-v5-managed-string-array-source-growth.md)
extends the existing opt-in fixed-factor and adaptive source compiler
modes to scalar string push/pop. D7C-1's TIR/guest implementation and
original scope above remain historical; bulk operations and generalized
count lowering are still deferred.
