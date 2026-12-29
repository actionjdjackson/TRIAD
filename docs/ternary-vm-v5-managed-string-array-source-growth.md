# C4J-D7C-2A — opt-in scalar source growth

Baseline: author-verified C4J-D7C-1 with both test fixes (14 targeted
TIR tests, 19 managed compiler tests, 434 expanded VM tests, and 1,860
executed full-regression tests passed; one skipped). The author approved
scalar push/pop in both existing experimental growth modes and deferred
bulk mutation and general bounded count arithmetic to D7C-2B.

## Hypothesis

Using the verified typed managed services for scalar source mutations
should retain logical capacity across pop/reappend, avoid per-mutation
parent construction in the ordinary noncaptured case, and preserve
observable source values and independent copies. Fixed-factor growth
should select ceil(1.5x), 2x or 3x when full; adaptive should choose the
existing resource-dependent candidate. Normal teardown should release all
managed homes. In a repeated append/pop loop of bounded lengths, live
guest storage should remain bounded. These are predictions until Release
execution, not measured host performance or physical hardware claims.

## Implemented contract

| Existing entry point | Scalar string push | Scalar string pop |
| --- | --- | --- |
| Compile / CompileFile | Existing singleton + mem.concat | Existing load/slice/rebind |
| CompileWithGrowingPush (and file variant) | Existing checked ti<27> growth CFG, typed mem.reserve and mem.push.inplace | Typed mem.pop |
| CompileWithAdaptivePush (and file variant) | Typed mem.push.adaptive | Typed mem.pop |

This uses the existing D7C-1 validator, interpreter, and guest lowering.
No new switch, operation, instruction, selector, allocation layout,
type or source syntax is needed. Fixed-factor growth clamps the candidate
to LogicalWords minus four for managed string parents rather than the
raw scalar-array three-word header limit. The empty-capacity candidate
is one. A nonfull receiver appends without reserve. A successful pop
retains capacity and transfers the child owner; an empty pop traps.
The fixed-factor reserve and append remain two separately checked
operations, unlike the single adaptive guest transaction. Existing raw
integer, float, and char policy generation is unchanged.

The compiler re-reads the receiver binding after evaluating the argument,
so a.push(a.pop) pops then appends the transferred value. Array push
returns the updated parent; an assignment, declaration, function
argument or return still copies array values at its existing boundary.
No public managed-array handle alias or new mutable string semantics.

An indexed read captures its receiver before evaluating its index.
An indexed assignment captures the receiver before evaluating the index
and the right-hand side. The existing source contract permits the write
to reach that captured old parent when a later expression replaces the
receiver. To preserve this behavior under opt-in in-place mutation,
track the lexical evaluation scope of a captured string-array receiver.
A scalar string push/pop inside that scope first emits a typed shallow
mem.copy and rebinds its named receiver to the new parent, then mutates
it. This is conservative: even another string array mutated in the
capture scope detaches rather than trying to prove identity through
inlining, lazy branches or SSA merges. The old captured parent survives
through ordinary D7B root accounting. There is no new copy on ordinary
uncaptured push/pop; the default compiler never takes this detachment
path. Primitive growth paths are unchanged.

Bulk array-valued push and .pop(n) remain on their existing
concat/slice-rebind lowering, including self-concatenation. They have
not been converted to in-place operations, and the general ti<40>
arithmetic/loop restrictions remain. Default source behavior, explicit
array copy/deepCopy, last-use and fixed-capacity source grammar are not
expanded by this increment. The existing expanded API gates for string
services, ownership and arrays are still required. Adaptive requires
matching enableAdaptivePush on compiler and VM. No CLI flags or defaults
are changed.

## Predicted acceptance evidence

Six grouped test methods compare the ordinary interpreter with all
three fixed factors and adaptive lowering, then compare the opted-in
interpreter with expanded VM results:

- Nested pop/push and assigned push results retain independent array
  values, Unicode strings and canonical empty strings; no ordinary
  concat/slice lowering for scalar opted-in operations.
- Instrument the generated TIR with a capacity observation (rather than
  adding a source feature). Capacity two grows once to 3, 4, 6 or 6
  respectively; pop then reappend uses spare capacity. Fixed growth
  records one reserve relocation. Adaptive records one growth and one
  spare append. The generated string capacity ceiling is one word below
  the raw limit.
- Captured indexed reads and writes preserve the original receiver,
  including a.pop in a later operand, selected lazy branches and push
  during argument evaluation. Test both the original and rebound value.
- An empty-start 200-iteration pop/reappend workload uses one logical
  heap page and should halt with no live managed objects. Predict two
  growths and 201 spare appends (203 total adaptive attempts) with a
  conservative 100-word logical high-water bound. Profile on/off
  preserves machine steps. The bound is not an exact measured peak.
- Empty pop traps, missing capability fails closed, and fixed growth
  does not require the adaptive flag.
- Array-valued push and bulk pop still use their previous TIR and
  reference interpreter semantics; expanded bulk support is not claimed.

Run on the author's .NET 10 development machine:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArraySourceGrowthTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayCompilerTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

The workspace has no .NET SDK. Patch application and static inspection
are not execution evidence. All test outcomes above remain predictions.

### Subsequent bulk compatibility increment

[C4J-D7C-2B-1](ternary-vm-v5-managed-string-array-bulk-compiler.md)
admits a proven managed length subtraction in the expanded backend to
enable the existing copy-based bulk source paths. It does not change
this increment's scalar growth profile or establish atomic in-place
bulk mutation.
