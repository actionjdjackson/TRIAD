# C4J-D2A — compiler-owned scalar strings

Baseline: C4J-D1B, including B2 and the corrected D1A ownership-word
tests. This implements the previously approved automatic-sharing model
for the scalar-string subset. No new guest ABI or source syntax;
HREF 3663 is the D1B reference-count service. At D2A, explicit copy
syntax, managed array edges, returned strings and typed entry were
deferred. [C4J-D3A](ternary-vm-v5-string-copy.md) adds the scalar copy
syntax; the other extensions remain separate work.

Opt in to both compiler and runtime:
```csharp
var artifact = TernaryVmBackend.Compile(validated,
    expandedV5: true, enableStringServices: true,
    enableStringOwnership: true, expandedStringLastUse: true);
var vm = new ExpandedVmMachine(artifact.Image,
    enableStringServices: true, enableStringOwnership: true);
```
The last-use flag is optional and defaults to false. It requires
ownership. The compiler's ownership flag requires string services,
which require expanded v5. All defaults, unowned string compilation and
legacy targets are unchanged. Numeric-only programs do not get any
string setup, frame scratch or cleanup. An owned-string image probes
HREF on null before allocating a frame or charging a TIR step so the
wrong runtime profile traps immediately.

## Counted roots and borrowing

Every nonzero string spill home owns one counted reference. Newly
allocated stack homes are demand-zero. String literal homes remain
separate execution-lifetime cache roots, initialized lazily on first
execution and reused even on a backedge. Observations (count, index,
compare) and concat/slice inputs borrow from their existing live roots
for the duration of the operation.

Concat and slice return a fresh owning obligation. Store it into the
result home, transferring this obligation, but release the previous
occupant first. The fresh reference is preserved in r6 across the HREF
call (expanded ownership is incompatible with the legacy r6 heap-limit
profile). For string tselect3 the selected input is borrowed, so retain
it before releasing an existing destination owner; this ordering also
handles identical incoming/displaced references. Empty handles are no-op
owners. A literal cache hit keeps its existing ownership without an
adjustment; its first construction transfers the fresh owner into the
cache home.

## Parallel edges and loops

On each taken edge, load and retain all nonidentity string arguments
into temporary staging before replacing any successor homes. Each such
stage word now owns one obligation. Release the old destination owner,
transfer the staged owner into that home, then clear the stage word
without releasing it. This handles a swap, cyclic parallel copy,
duplicate references, or forwarding a reference shared with a
previously occupied home. Exact identity string edges do nothing;
the existing counted root remains live. Nonstring edges are unchanged.

Each dynamic execution of an SSA definition can create a new object.
Overwriting the same home correctly releases the old obligation even
without the optional last-use pass. At normal scalar/void return save
the return word, release every remaining string home (including the
literal caches), zero the homes, restore the return word and pop the
permanent stack frame. One extra scratch word is included in StackWords
when string homes exist; edge staging and literal payload staging each
retain their established bounds. No string can escape this admitted
return/entry subset, and no string can be stored inside a raw array.

## Optional last-use proof

With expandedStringLastUse: true, use the existing validated SSA
OwnershipAnalysis. After an instruction installs its result owner,
release and zero nonliteral string homes in the last-use/dead-definition
set. Each such home holds its own counted obligation even if another
live home aliases the same object. Never clear a literal cache before
normal exit.

For each taken edge, first complete the parallel copy. Drop string
homes that end on this particular edge, except overwritten successor
parameters (which now hold incoming references); also clear newly
installed but unused successor parameters. This respects direct
cross-block uses, loops, untaken arms, self-edges and duplicate arguments.
Dead homes are zeroed so later cleanup is a no-op. This is a conservative
liveness proof, not an alias equality inference or permission to free
a live object. More general borrowed slots, transfer/permutation
elision and may-occupancy optimizations remain separate research work.

## Budgets, faults and evidence

HREF setup and compiler bookkeeping do not charge extra TIR steps.
They are ordinary VM instructions, which can be paused/resumed by the
machine-instruction limit, and the transient roots survive those
pauses. A terminal trap stops execution with existing heap and stack
state, as before; explicit unwinding on traps is not implemented.
The complete exit-reclamation guarantee applies to normal termination.
A program which keeps growing a live string can still exhaust memory;
no garbage collector for general cyclic graphs is claimed.

Hypothesis: for a loop with fixed-size temporary strings and finitely
many SSA homes, the tracked live string extent is bounded across
iterations. Last-use clearing can reduce the high-water logical heap
words when a temporary is dead before the next iteration. The 300-visit
fixture has two literal sites (6+5 managed words), a concat (6 words)
and a slice (5 words); conservative replacement predicts a peak of
28 logical words (overlap with the next concat) and last-use predicts
22. Both should finish with zero live managed words in one logical
heap page; the old execution-lifetime string profile should exhaust
the same page. These are test predictions, not measured results until
the .NET execution gate passes. No physical hardware speed claim.

Eight regression tests cover source operations, exact scalar/float/void
return cleanup, cyclic and duplicate edges, selected fresh allocations,
branch-specific last use, mixed primitive arrays, the one-page loop,
instruction-budget/resume behavior and profile mismatch.
```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmStringOwnershipCompilerTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```
