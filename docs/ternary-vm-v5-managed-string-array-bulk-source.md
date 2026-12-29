# C4J-D7C-2B-2C2 — opt-in bulk source lowering

Baseline: author-verified D7C-2B-2C1 (all requested Release gates passed;
exact counts not supplied).

## Hypothesis

The typed atomic bulk operations should avoid creating a new receiver on
each uncaptured array-valued push or suffix pop, preserve spare capacity,
and reduce guest instructions and cumulative parent allocations in a
bounded repeating push/pop workload. The ordinary source and previous
experimental modes provide controls. Predictions are not measurements;
host resource budgets and modeled guest storage are not interchangeable.

## Source API and lowering

The existing Compile/CompileFile and fixed/adaptive entry points remain
unchanged. New overloads accept the explicit enableStringArrayBulkMutation
boolean on CompileWithGrowingPush, CompileWithAdaptivePush and their file
variants. False produces the exact previous TIR. The option applies to
array-valued push and count-valued pop on mutable named [string] only.

| Mode with bulk option | push(array) | pop(count) |
| --- | --- | --- |
| ThreeHalves | mem.push.many, policy 1 | mem.pop.many |
| Double | mem.push.many, policy 2 | mem.pop.many |
| Triple | mem.push.many, policy 3 | mem.pop.many |
| Adaptive | mem.push.many, policy -1 | mem.pop.many |

Policy 0 is available in TIR/guest ABI but no source growth mode is added
for it. The previous scalar growth lowering and all non-string arrays
remain unchanged. No language grammar, generic bulk ABI, CLI default,
or last-use reclamation change.

The argument/count is evaluated first; the receiver binding is then
looked up again. This preserves nested push/pop and self-append evaluation
order. In the existing captured string-array evaluation scope (index or
indexed assignment's subsequent operands), detach and rebind before the
new mutation, preserving the old parent just as with opted-in scalar
mutations. The argument's already evaluated SSA value is not rewritten.
Capture detachment and existing source-level value copies are separate
protected transactions; atomicity refers to the bulk service, not the
whole enclosing source expression or arbitrary operand side effects.
Ordinary uncaptured bulk push returns the same parent; pop returns a
fresh suffix. Assignment, declaration, call and return copy boundaries
are unchanged. Receiver length shrinks but capacity remains; a zero
count returns a distinct empty suffix. The count uses the existing checked
conversion to ti<40>, without subtracting the count from length in TIR.
The guest service checks the full signed word count. Supported expanded
counts still fit a single word; general wide arithmetic is not enabled.

The caller must explicitly enable string services, ownership, arrays and
bulk mutation on the expanded backend and on the machine. Adaptive
continues to require the separate adaptive flag. Non-expanded targets
reject the new operations; neither old compiler mode requires bulk support.

## Acceptance gates

Nine grouped tests check:

- Existing public overloads and explicit false emit identical TIR;
  only the new paths emit the typed operations and exact signed policy.
- Scalar and non-string bulk lowering remains identical.
- Default, previous fixed/adaptive and new fixed/adaptive interpreters
  and expanded machines agree on supported source workloads, including
  self-append, nested mutation, empty/full suffix, Unicode and copies.
- Captured indexed reads/writes (including a lazy selected branch and
  a push in an index argument) preserve the pre-mutation parent.
- Direct TIR observations of generated code verify capacities 3, 4,
  6 and 6 for a length-two receiver after growth, pop and reappend
  (no new source capacity accessor).
- Computed word-sized counts are accepted without the old subtraction
  proof, and invalid full-word signed counts trap.
- A 100-iteration source loop reclaims all guest-managed homes within
  one heap page; predict profile-on/off equal instruction counts and
  a conservative logical high-water bound of 150 words.
- Imported/transitive functions and the new file overloads agree.
- Backend and guest capability gates reject the new instructions when
  omitted, including the independent adaptive gate.

All normal halts should leave no live managed blocks, words or mapped
heap pages. This is an acceptance condition, not a measured result.
Cumulative allocations, dynamic instruction counts, modeled traffic
and runtime performance will be measured separately, not inferred
from static opcode counts.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayBulkSourceTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmGrowingPushCompilerTests|FullyQualifiedName~ExpandedVmAdaptivePushTargetTests'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

The workspace does not contain a .NET SDK. Static inspection and patch
application do not constitute live execution evidence.

### Subsequent research increment

[C4J-D7C-2B-2D](ternary-vm-v5-managed-string-array-bulk-research.md)
defines a paired source experiment; its predictions are independent
of the source-level regression gates.
