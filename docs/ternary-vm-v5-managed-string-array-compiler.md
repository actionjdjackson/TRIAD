# C4J-D7B — conservative managed string-array compiler lowering

Baseline: C4J-D6B with [D7A audit](ternary-vm-v5-managed-string-array-compiler-audit.md).
The author approved D7A capability policy A: use the existing guest ABI
with fail-closed first use, not a new executable capability mechanism.
This increment admits the conservative managed array subset through the
expanded v5 compiler API; no new VM operation, selector, format,
TIR instruction, interpreter behavior, or source syntax.

## Opt-in admission

```csharp
var artifact = TernaryVmBackend.Compile(validated,
    expandedV5: true, enableStringServices: true,
    enableStringOwnership: true, enableStringArrays: true);
var vm = new ExpandedVmMachine(artifact.Image,
    enableStringServices: true, enableStringOwnership: true,
    enableStringArrays: true);
```

The appended compiler flag defaults false and requires string ownership
(and hence string services and expanded v5). Both Compile overloads
forward the same flag. Array-free programs retain identical emitted
assembly/stack sizes with or without the unused array capability.
Existing scalar string ownership/last-use, raw scalar arrays, legacy
profiles, CLI/default settings and image encoding are unchanged.
D7B originally rejected expandedStringLastUse for managed arrays.
[D7E](ternary-vm-v5-managed-string-array-last-use.md) now admits it
as an opt-in extension. Scalar-only programs retain their existing option.

The HREF(null, 0) ownership probe is emitted before stack reservation
whenever the program has any managed root, including array-only
programs. Absence of scalar ownership still fails immediately. A
scalar-ownership-only VM accepts that probe; its first HSA selector
traps InvalidSystemCall. Earlier stack/literal/other work may already
have executed. The typed service itself fails without publishing a
parent. There is no assertion that every array-mismatched image traps:
a path that never invokes an array service may finish.

## Typed lowering

| Validated IR | Selector | Register protocol |
| --- | --- | --- |
| mem.alloc | 3664 HSANEW | r0 length = r2 capacity, r3 +82; returns r0 parent |
| mem.alloc.capacity / mem.alloc.fixed | 3664 HSANEW | r0 length, r2 capacity, r3 +82/-82; returns r0 parent |
| mem.len / mem.capacity | 3665 HSAINFO | r0 parent; r2 length / r3 capacity, checked result width |
| mem.load | 3666 HSALOAD | r0 parent, r2 index; moves owning r3 string to r0 |
| mem.store | 3667 HSASTORE | r0 parent, r2 index, r3 borrowed string |
| mem.copy | 3672 HSACOPY | r0 borrowed source; r0 fresh parent |
| tselect3, block parameters | 3663 HREF | retain borrowed input; transfer count through result/staging home |

The runtime's managed allocation uses a four-word header, not the raw
three-word header. Creation calls HSANEW with full signed shape and
tag. Bounds, typed kind, chain generation and resource preflight remain
in the guest service. No managed parent goes through raw HALLOC,
HLOAD/HSTORE, raw array address/tag logic, or HFREE. The existing
raw static-reclamation proof explicitly excludes string elements and
is unchanged; it may be used for separately proven primitive arrays.

Ordinary source array initialization, assignment and argument/return
copies already emit mem.copy. They now make independent protected
parents, sharing immutable child identities. The compiler does not
replace that semantic copy with an alias; raw TIR block/selection
aliases still refer to the same parent. No host reference-count
mirror is introduced.

## Counted roots

The D2A permanent-home machinery now accepts either a scalar string
or an opted-in string-array parent. Each nonzero home owns precisely
one obligation. Null homes are demand-zero and HREF(null) is a no-op.
Empty strings have zero identity; even a zero-length parent has a
nonzero identity and must be reclaimed.

Allocation and shallow copy return a fresh owner. A typed load
returns an already retained child; transfer that owner into the
destination, **do not retain it again**. Store borrows the parent and
child; the guest owns all slot-edge updates, including identity store.
A borrowed selection is retained before the previous result home is
released. Dynamic revisits of an SSA definition release its old
occupant before transferring the fresh/staged owner. All supported
origins are checked explicitly; unimplemented origins fail compilation.

On a branch, stage/retain every nonidentity managed argument before
replacing any destination. Transfer and zero the staging home; leave
identity arguments untouched. Duplicate parent arguments retain
multiple parent obligations but do not duplicate child edges. Existing
temporary r6 preservation and the single result-save scratch word are
sufficient; no second compiler-owned child table is required.

Normal scalar/void exit saves the return word, releases all managed
homes in deterministic spill order, zeros them, restores the result
word and removes the frame. A final parent release accounts for all
live child edges in the runtime. The compiler releases only its own
direct roots, not the array's edges. Terminal traps do not unwind;
machine instruction-budget pauses may resume with intermediate
registers/staging and obligations intact.

## Scope boundary

String reserve, append, adaptive push and pop still require the D7C
validator/origin/lowering changes. Concat, slice, bulk operations,
source growth/count lowering and explicit array copy/deepCopy syntax
remain deferred. No relaxation of general ti<40> arithmetic, string
or array main entry/return, expanded printing/formatting, nested
arrays, aggregates, or new default-profile semantics.

## Verification plan and hypotheses

`ExpandedVmManagedStringArrayCompilerTests` exercises both direct
validated TIR and TRIAD source compilation. It includes:

- Source copy independence, empty strings, and a retained child after
  replacing the parent slot; Unicode scalar return.
- Empty parents even with no string SSA definitions, fixed/growable
  allocation and shape queries, wide bounded counts, and void cleanup.
- A terminal bounds trap exposing exact predicted counts: one original
  parent root, two copied-parent roots, seven child obligations (one
  literal, three live edges, three load result homes), and preserved
  fixed policy/capacity. No unwinding is expected at this trap.
- Cyclic parent edges, duplicate and identity arguments, selection,
  and raw TIR alias mutation.
- A 300-visit loop with dynamic parents, concat-created strings and
  shallow copies. It predicts completion within one logical heap
  page and a conservative logical high-water bound of 64 words
  (not an exact measured peak), with zero residual managed allocations.
- Mixed raw/protected-static reclamation without raw release of managed
  parents, invalid shape and bounds failures, narrow-count overflow,
  and a copy that cannot allocate a destination in one heap page.
- Scalar/void/char/bool/float returns, exact float return bits,
  profile mismatches, unchanged array-free assembly, and suspension
  between ownership instructions without additional TIR charges.

The expected reference counts and bound are analytical predictions.
The tests are designed to compare value/trap behavior with the TIR
interpreter as applicable, not equate its cumulative host-cell budget
with the reclaimed modeled heap. No speed, physical hardware or
performance claim is made. The workspace lacks a .NET SDK, so the
Release execution gate remains to be run on the author's machine.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayCompilerTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

### Subsequent increment

[C4J-D7C-1](ternary-vm-v5-managed-string-array-growth-compiler.md)
extends this conservative profile with typed TIR reserve, append,
adaptive push, pop, slice and concat. D7B's verification plan and
original scope above remain historical. See the [D7C closeout](ternary-vm-v5-managed-string-array-growth-closeout.md)
and [D7D closeout and D7E extension](ternary-vm-v5-managed-string-array-last-use.md)
for subsequent changes.
