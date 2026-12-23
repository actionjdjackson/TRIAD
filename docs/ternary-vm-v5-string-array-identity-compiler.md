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

## D7E-4B3d source syntax verification

The new range and concatenation syntax lowers to existing TIR operations.
Direct slice and concat results own independent parent storage.
Array `+=` uses the existing bulk push semantics. In the experimental
identity profile it mutates through the shared identity. See
[arrays and output](arrays.md) for the ten forms and endpoint rules.

The author's macOS Release run, following clean indexed patch application
and the Python ownership check, reported these overlapping suites:

| Suite | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| TIR SliceConcat | 26 | 0 | 0 |
| VM IdentitySliceConcat | 7 | 0 | 0 |
| Managed string arrays | 134 | 0 | 0 |
| Expanded VM | 516 | 0 | 0 |
| Full solution | 1985 | 0 | 1 |

The Python model matched its previous 100,000-case run. The source
changes add no selectors and do not extend VM support to other array
element types.

## D7E-4C independent differential verification

Hypothesis: given adequate execution and memory budgets, the reference
interpreter, eager managed string-array VM and identity-backed VM produce
the same observable array contents, exact lengths and bounds traps as an
independent eager model of source bindings. Last-use reclamation must
preserve those observations and all successful runs must reclaim managed
heap objects and stack frames.

The model in `ExpandedVmManagedStringArrayDifferentialTests` uses ordinary
lists. Mutable aliases share one list, independent bindings receive a copy,
and the saved immutable binding receives its own initial copy. It does
not model VM handles, capacities, backing ownership, heap layout, growth
or reclamation. Comparisons are generated from its expected state, not from
the interpreter or either VM. Each trace uses the experimental source
profile and an identical validated TIR program across execution targets.

Eight seeds (71202 through 71209) permute 21 operation families once each,
for 168 scheduled operations plus any bounded setup operations. Each
trace covers binding, copying, branch rebinding, element replacement,
push, bulk append, scalar and bulk pop, all six slice forms and
concatenation. After the initial state and each scheduled operation,
source checks compare the exact length and every live element of all four
bindings. A unique character lookup indexed by the count verifies length
without requiring general VM ti<40> comparisons. The model includes
empty strings, repeated values, supplementary Unicode, combining
characters and embedded zero. Maximum modeled array length is 12.

For every generated trace, verify the interpreter and both VM
representations with last-use off and on. Half the seeds enable growth
profiling, half disable it. Machine execution uses serialized and
reparsed images. The successful VM runs must return zero and restore
heap and stack occupancy, with allocation invariants checked afterward.
The source and seed are included in mismatch diagnostics. A separate
12-case bounds matrix checks negative, reversed, excessive and post-pop
access traps, including both VM representations and both reclamation
settings. On a terminal trap check allocation invariants without
requiring successful-exit cleanup.

This is a bounded correctness experiment. It does not compare all
possible workloads, deep-copy handle topology (covered by the existing
heap tests), physical storage exhaustion or host timings. It introduces
no compiler, ABI, allocator, default profile or counter change. Performance
comparisons and array-type generalization remain separate D7E-4D work.

Verification commands:

```sh
python3 -B scripts/check_string_array_ownership.py
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayDifferential
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

After the MSTEST0037 assertion fix, the author reported all D7E-4C Release gates passing. See [D7E-4D1](ternary-vm-v5-snapshot-cost.md) for the follow-up comparison.

## D7E-4E4E typed primitive arrays

The opt-in identity profile now applies to the 32 registered primitive
array element types as well as managed strings. `CompileWithArrayIdentities`
is the general API; `CompileWithStringArrayIdentities` remains as a
compatibility entry point. The default compiler still performs value copies.
The source binding rules described above are unchanged: mutable named
bindings may share an identity, immutable bindings and `~=` create snapshots,
and `:=`, `.copy()` and `.deepCopy()` remain independent copies. Function,
return, struct and iteration boundaries retain their existing copy rules.

The protected tags are `ti<1..27>` = 1–27, `trit` = 28, `bool` = 29,
`tf<18,9>` = 30, `tf<21,6>` = 31, and `char` = 81; 32–80 remain reserved.
Tag 82 and managed string behavior are unchanged. Existing HIA selectors
3680–3694 are reused. HIANEW uses its existing signed tag input in r3;
typed primitive operations use r4 for the expected absolute tag, while
managed-string operations continue to ignore r4. See the [guest ABI
extension](ternary-vm-v5-string-array-services.md#d7e-4e4e-typed-primitive-identity-extension).

TIR validation now admits matching snapshots, adaptive scalar writes and
bulk push/pop for registered primitive arrays. The interpreter and NativeAOT
preserve observable semantics with eager snapshot copies. The expanded-v5
identity profile uses protected backing sharing and copy-on-write. Primitive
arrays have no child-object reference counts; strings retain their established
ownership behavior. Shared successful writes detach, including same-value
writes. For a full growable primitive array, guest adaptive push follows the
existing 3x, 2x, then ceil(1.5x) policy and preserves state on failure.

The default language assignment contract is not changed. The profile does
not add syntax, selectors, tags, storage layouts or compiler defaults. RV32I,
R2R, direct native REBEL6 and C11 do not gain support for operations they
already reject.
