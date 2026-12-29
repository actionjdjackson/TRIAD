# Phase 3A: SSA reference origins and liveness (analysis only)

`OwnershipAnalysis.Analyze(ValidatedProgram)` returns immutable snapshots of
reference origins, possible instruction alias inputs and control-flow liveness.
It works on the existing validated typed SSA graph. No interpreter, compiler,
register allocator or VM execution path invokes it yet. No IR instructions,
allocation budgets or runtime behavior change. This is not an ownership proof.

## Origins

Strings and buffers are references for the managed VM model. Characters, bool,
trit, integer and float values are scalar. String constants are pinned in the
managed VM; text concat/slice and non-string formatting produce fresh objects;
buffer alloc/copy/concat/slice produce fresh buffers. String formatting in the
current VM forwards the existing pointer, not a fresh allocation. Select3
may alias any of its three value operands; all are evaluated in TIR. Block
parameters receive references through parallel edge copies. Reference loads
from buffers are classified separately; reference-containing buffers are not
yet supported by the VM. Fresh buffer identity does not imply unique ownership
of its elements. A reference origin describes a definition site, not the
identity of every dynamic instance. Scalar entries omit ReferenceType.

## Dataflow

Compute a least fixed point by backward iteration from empty live sets. For
edge e to block B, DirectLiveThrough = Entry[B] minus B's parameter names.
RequiredBeforeTransfer = DirectLiveThrough union all argument names, even if
the corresponding parameter is unused. This matches the existing eager
parallel-copy ABI; preserving ordered argument lists also preserves duplicates.
BeforeTerminator is the union of all edge requirements and the condition or
return operand, as applicable. For each instruction, Before = (After minus
its definition) union its operands. Entry is the set immediately AFTER block
parameter assignment and before the first instruction (or terminator for an
empty block). Loops converge over a finite set of SSA names. No reachability
or constant-condition pruning is performed; the validator ensures reachable
blocks structurally. All values, not just references, participate in liveness.

LastUses are operand names absent from After. DeadDefinition is a definition
absent from After. EndingNames on an edge = BeforeTerminator minus
DirectLiveThrough. UnusedParameters records parameters absent from Entry.
ReturnedReference identifies an escaping reference on return. Edge argument
positions map to target parameter positions in the validated graph. The report
preserves each edge separately, even when multiple edges target the same block.
AliasInputs describes select and forwarding operands, not transitive alias
classes. It intentionally does not merge different dynamic loop instances.

## Safety boundary for Phase 3B

None of LastUses, DeadDefinition, EndingNames or UnusedParameters is a release
schedule. A name ending can share an object with a live name, a newly assigned
parameter, or a container. In particular, a self-loop may reassign the same
static parameter name with a new runtime identity. Preserve address and
generation, stage all parallel copies, retain incoming references before
releasing overwritten references, and explicitly handle pinned values and
return escapes. Allocation-site execution in a loop may overwrite an old slot;
static liveness alone does not prove that old slot was initialized or owned.
Do not enable automatic reclamation until those rules are implemented and
validated. Trap behavior and existing memory budgets must be considered
separately. This pass uses conventional host sets, not ternary-native hardware.

## Tests

`dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~OwnershipAnalysisTests`
then `dotnet test TRIAD.slnx -c Release`. Tests cover straight-line last uses,
forwarding, unused results, parallel argument multiplicity, branch-specific
liveness, loop back edges, selection, reference-containing buffers, return
escape, and actual frontend-generated interpolation/loop IR.

### C4J-D7C-1 extension

A string-valued `mem.pop` is classified as `TransferredReference`, not
`LoadedReference` or `FreshAllocation`: the managed VM transfers the
removed slot's existing obligation directly to the result. In contrast,
a managed load retains a new obligation, a selection borrows, and
slice/concat return fresh parents. Non-reference pop results remain
`Scalar`. The analysis still provides origins and liveness, not a
release schedule. See [compiler lowering](ternary-vm-v5-managed-string-array-growth-compiler.md).
