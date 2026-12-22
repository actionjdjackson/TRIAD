# D7E-4B2 — experimental string-array identity source lowering

Baseline: D7E-4B1, archive revision
`ae0f7ea96ec9cf2e4bb491329e58ce93c427f660`. This checkpoint implements
the named-binding rules from the [approved ownership model](string-array-ownership-model.md)
using the [two-word identity representation](string-array-storage-decision.md).
The normal source and VM profiles remain unchanged.

## Hypothesis and contract

A new independent snapshot identity can share the original backing until
a write; the explicit shallow/deep copy forms continue to construct fresh
storage. For capacity C, a snapshot initially costs two additional protected
logical words rather than C + 6 for a second independent identity and backing.
A subsequent detach pays for separate storage. This is a storage prediction,
not a measurement of end-to-end performance. The eager interpreter is an
independent value oracle, not a matching protected-memory budget model.

| Local binding from a named string array | Emitted ownership operation |
| --- | --- |
| Mutable from mutable with `=` | Same SSA value; retain when additional VM homes are necessary |
| Either binding immutable with `=` | `mem.snapshot` |
| `~=` (declaration or reassignment) | `mem.snapshot` |
| `:=` / `.copy()` | `mem.copy` |
| `::=` / `.deepCopy()` | `mem.deepcopy` |

Rebinding affects only that name. Mutation through aliases of the same
identity affects all such aliases. Independent identities isolate mutation.
No new operation consumes its source; each fresh result owns one reference.
A same-SSA alias has one owning home, not one retain per spelling.
Control-flow transfers use existing HREF staging and release rules.
Immutable bindings reject reassignment and mutation. Non-name expressions
retain the existing boundary-copy behavior, except for explicit copy and
snapshot forms. Function arguments, returns, struct fields and iteration
retain their previous copy boundaries. No primitive-array ownership change.

## API and lowering

```csharp
var compilation = TriadCompiler.CompileWithStringArrayIdentities("""
    var a: [string] = ["A"];
    var b: [string] = a;
    let saved: [string] = a;
    b[0] = "B";
    return a[0] == "B" && saved[0] == "A";
    """);
var artifact = TernaryVmBackend.Compile(compilation.Validated,
    expandedV5: true, enableStringServices: true,
    enableStringOwnership: true, enableStringArrays: true,
    enableStringArrayIdentities: true,
    enableAdaptivePush: true, enableStringArrayBulkMutation: true);
var vm = new ExpandedVmMachine(artifact.Image,
    enableStringServices: true, enableStringOwnership: true,
    enableStringArrays: true, enableStringArrayIdentities: true,
    enableAdaptivePush: true, enableStringArrayBulkMutation: true);
```

The source API chooses the existing adaptive scalar push and typed bulk
mutation instructions for string arrays, not for other element types.
These mutation instructions must be enabled in the target and machine
when used; they are necessary to avoid the legacy resize-by-rebinding
path splitting aliases. The same TIR can be compiled in the eager SA
control profile (omit both identity flags); that is a semantic control,
not the same memory representation. Existing ordinary Compile still
uses eager array assignments and rejects the snapshot operator. The [B3a CLI](ternary-vm-v5-string-array-cli.md) exposes this profile by explicit request.

`%b: buf<string> = mem.snapshot %a` is a typed SSA instruction taking a
matching string-array operand, creating a fresh independent value and
charging one TIR step. Interpreter and NativeAOT use eager shallow copies.
NativeAOT still rejects adaptive/bulk mutation as before. RV32I/R2R,
native REBEL6 and pre-expanded VM profiles reject the new instruction.
The expanded backend emits 3690 HIASNAPSHOT (r0 borrowed source and fresh
owning result, r1 success; other registers preserved), or 3672 HSACOPY
in the eager control. The lifetime analysis classifies the result as a
fresh allocation; it is not an alias input. Explicit copies remain
3688/3689 in the identity profile. No selector, image-format, protected
layout or counter change is introduced by B2.

## D7E-4B3b captured receivers

The author approved identity capture for the experimental source profile.
The receiver expression evaluates once, before the index. A store then
evaluates its right-hand side once. The final load or store checks bounds
against the captured identity's current length and follows its current
backing. This also applies when a nested mutation reallocates storage or
detaches from a snapshot. Existing SSA liveness keeps the receiver alive.

Given mutable aliases a and b initially holding ["A", "B"], the statement
`a[0] = b.pop()` leaves both holding ["B"]. An earlier snapshot keeps both
original elements. Starting again, `a[1] = b.pop()` pops "B" then traps
with IndexOutOfBounds on the store. Both aliases still hold ["A"].
Each individual service remains failure-atomic. A later trap does not
roll back earlier effects. The default and legacy growth profiles keep
their historical captured-parent behavior.

The NestedMutation tests compare eager and identity execution on successful
paths and inspect the failed HIASTORE inputs on the trap path. No new
selector, TIR operation or heap representation is required.

## Deferred issues

The VM's existing
wide arithmetic/array iteration restrictions are unchanged. Physical
resource traps may differ from the eager oracle because their budgets
model different storage and reclamation; no resource equivalence is claimed.

## Verification gates (pending execution)

The new tests include the 32 source assignment/writer combinations
(including rejected immutable writes), both VM representations with and
without last-use reclamation, loop aliases, rebind, bulk mutation,
explicit copy separation, source diagnostics and legacy mode behavior.
The guest topology test checks 106 live words before a 100-slot snapshot
and 108 after, with distinct identities, equal backing handles, and two
backing owners. Function boundaries and interpreter iteration are checked
separately. Each successful VM run checks full heap/stack reclamation.

```sh
python3 -B scripts/check_string_array_ownership.py
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~StringArraySnapshotTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~SnapshotCompiler
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test -c Release
```

The Python model remains a separate test, not execution evidence for the
new instruction or backend. Record actual C# outcomes before tagging B2.

## D7E-4B3c identity slice and concatenation

The approved dedicated selectors require the existing identity capability.
Both borrow inputs and return a new owning identity in r0. Success clears
r1 and preserves other registers. A fault leaves input registers intact.

| SYS 13 | TIR | Inputs |
| --- | --- | --- |
| 3693 HIASLICE | `mem.slice %a,%start,%count` | r0 identity, r2 start, r3 count |
| 3694 HIACAT | `mem.concat %a,%b` | r0 left identity, r2 right identity |

Results have fresh growable backing with capacity equal to length, even
for fixed inputs, full slices, and empty results. Slice permits start at
length only for zero count. Range checks precede narrowing. Concatenation
validates left then right and accepts self-concatenation. The existing
sparse projection planner checks child multiplicities, both allocations
and required frames before committing any retain. Each nonempty slot
retains the original immutable child once. Canonical empty stays zero.
Legacy array handles and private backing handles are invalid inputs.

The eager control retains selectors 3673 and 3674. The two profiles
should agree on values and range traps given adequate resources. The
identity path needs an additional two-word identity and handle per result.
This extends existing TIR lowering. Source syntax and the identity
profile's adaptive and bulk mutation paths stay unchanged.

Run the tests filtered by `FullyQualifiedName~IdentitySliceConcat` for
the heap, capability checks and compiled VM comparison.
