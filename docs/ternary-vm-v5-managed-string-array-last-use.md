# C4J-D7D closeout and D7E managed last-use reclamation

## D7D decision

Close the explicit-copy milestone at B2. B1 covers primitive arrays.
For [managed string arrays](arrays.md#managed-string-array-copies-d7d-b2),
`:=` and `.copy()` create a new parent with shared immutable children.
`::=` and `.deepCopy()` also clone each distinct nonempty child once.
The compiler evaluates the operand once and a direct binding does not
insert a redundant parent copy. Empty strings remain canonical.

The reconstructed B2 baseline passed 1,918 Release tests on Linux with
six skips for platform-specific native execution and an external simulator.
The generated C# example also ran as managed code. These results do not
establish macOS NativeAOT execution or a local Git commit or tag.

## D7E opt-in

The [D7A plan](ternary-vm-v5-managed-string-array-compiler-audit.md)
calls for comparing conservative ownership with last-use cleanup. Reuse
the scalar string compiler option. The normal default remains false.

```csharp
var artifact = TernaryVmBackend.Compile(validated, expandedV5: true,
    enableStringServices: true, enableStringOwnership: true,
    enableStringArrays: true, expandedStringLastUse: true);
var vm = new ExpandedVmMachine(artifact.Image, profileGrowth: true,
    enableStringServices: true, enableStringOwnership: true,
    enableStringArrays: true);
```

Adaptive growth and bulk mutation retain their separate gates. The compiler
emits existing HREF operations. The VM needs no last-use setting.

- Install each result before clearing dead inputs or an unused result.
  A selected alias is retained first. A load supplies an owner and a pop
  transfers one. A fresh array or deep copy arrives with its own owner.
- Each cleared stack slot releases one counted reference and becomes zero.
  Only the heap releases edges from an array to its children. A separate
  live reference to a child survives the parent's destruction.
- On the taken branch, finish the parallel transfer before clearing ending
  references. Exclude replaced parameter slots and clear unused incoming
  parameters. This preserves cycles, duplicates and direct uses across blocks.
- Literal cache roots survive until exit. Raw array reclamation is separate.
  Normal return still clears all managed slots. A terminal trap preserves
  the state at failure. Pausing the machine can interrupt bookkeeping and
  resume it without charging additional TIR steps.

## Bounded comparison

The 300-iteration overwrite test allocates a parent, stores a dynamic
two-character string, copies the parent and counts the loaded string.
Both variants return 600 and leave zero live heap words on normal exit.

| Single-page test | Conservative | Last use |
| --- | ---: | ---: |
| Peak logical heap words in the loop | 35 | 25 |
| Two successive 725-slot parents | MemoryLimitExceeded | Returns 725 |
| Copy or deep-copy a live 725-slot parent | MemoryLimitExceeded | MemoryLimitExceeded |

The initial conservative prediction of 30 words missed the previous
child still reachable through the old copy. At copy time, two literals,
two dynamic children and three parents occupy five words each. Early
cleanup removes the previous child and parent from this peak.

A 725-slot parent plus its four header words occupies the entire 729-word
page. The second allocation can reuse the page after the first length read.
A copy still needs the source during allocation. On failure the source
retains its single owner. These fixtures measure logical occupancy and
completion only. Extra HREF instructions can increase guest work and code
size. No throughput or general memory reduction is inferred.

## Automatic sharing decision for D7E

Last-use analysis answers when a reference can be dropped. The language
must separately specify what a surviving alias observes.

```triad
var a: [string] = ["A"];
var b: [string] = a;
b[0] = "B";
print(a[0]);
```

Today this prints A. Copy-on-write could preserve A by detaching before
mutation. Shared mutable assignment would print B. A compiler cannot
choose between these outcomes from reference counts. In particular, a
temporary stack owner is not necessarily a second source binding.

Before changing ordinary assignment, decide the mutable-to-mutable case,
how an immutable binding is protected, and whether growth through an alias
is visible. Test indexed writes, push, pop, snapshots and calls against
the same rules in the interpreter and VM. Keep explicit copies independent
in every mode. No transfer elision or default assignment change is included
in this increment. D7F cross-layer verification remains open.

See the [D7E-2 executable model](string-array-ownership-model.md) for the
proposed rules and comparison against an eager reference implementation.
