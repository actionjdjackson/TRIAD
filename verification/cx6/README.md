# CX6A candidate verification

Run from the repository root:

```sh
python3 -B -m unittest discover -s verification/cx6 -p 'test_*.py' -v
python3 -B -m unittest discover -s verification/d7e-4e4cd -p 'test_*.py' -v
```

The [candidate contract](../../docs/complex-cx6a-storage-proposal.md) uses
two independently checked F27 components per protected array element.
This model extends the D7E independent allocator/identity model locally;
candidate tags 32 and 33 do not modify the prior model's registry or
the production ABI. The eager list oracle independently checks the
observable values and alias/snapshot behavior of the operations.

11 CX6A tests pass, including 500 seeded trials (seed 20261227), 3,717
accepted and 2,223 rejected operations after initial creation; rejected
operations preserve the heap fingerprint. Five trials rejected initial
allocation before executing operations. Explicit pair stores crossing
two cold pages are tested at both scaled and 729-word page geometry
with insufficient frames, then retried with one more available frame.
Zero components, NaNs, infinities, subnormals, mismatched format, bad
register encoding, fixed capacity, self-append, bulk pop, snapshots,
copies, slice/concat and identifier exhaustion are included. Successful
trials reclaim their entire modeled heap.

The expanded sequences exposed an iteration-order bug in the old D7E
model's invariant checker: it compared backing owners before discovering
all identity links. The redundant partial check is removed; the complete
second-pass check remains unchanged. A focused snapshot-after-detachment
regression is included. The existing D7E suite now passes 36 tests. The
historical D7E generated reports are not rewritten.

Limits: this is an independent candidate heap/value model, not a live
VM differential or a production implementation. The inherited model's
allocator/growth policies are not proof of exact future guest fault
ordering, register behavior or production reserve behavior. All HIA
selectors and individual operations, including dedicated single-element
append/pop/reserve, require production guest/heap replay in CX6B–F.
No .NET production or test code is altered by CX6A.

## CX6B direct heap replay

The candidate model remains independent of production code. Tags 32–33
are approved and implemented in the internal heap-only capability; the
model registry remains isolated. Regenerate and compare the fixture:

```sh
python3 -B verification/cx6/generate_heap_vectors.py |
  diff -u verification/cx6/heap_vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVmComplexArrayIdentity'
```

The fixture (seed 20261228) contains 32 scenarios, 922 operations,
577 accepted and 345 rejected. Each expected hash covers scalar words,
identity and backing topology/counts, lengths, capacities, logical
allocation and mapped/resident pages. The C# direct heap replay verifies
it after every operation. Dedicated C# tests cover the resource failure
cases separately; no guest dispatch or source/compiler path is enabled.
See [CX6B](../../docs/complex-cx6b-protected-heap.md) for scope.

## CX6C independent mutation replay

```sh
python3 -B verification/cx6/generate_mutation_vectors.py |
  diff -u verification/cx6/mutation_vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVmComplexArrayIdentity'
```

The additional fixture (seed 20261229) includes 24 scenarios and 1,332
operations (1,201 accepted and 131 rejected). It checks both words of
single-pop results and includes the signed backing tag in each expected
state hash. The independent `MutationHeapModel` uses a complete
destination-image preflight before any exclusive old extent is released,
unlike the historical two-stage growth experiment in the D7E allocator
model. The original CX6B vectors reproduce byte for byte. Targeted C#
tests separately exercise resource pressure and transaction rollback.
See [CX6C](../../docs/complex-cx6c-mutations.md).


## CX6D independent guest replay

```sh
python3 -B verification/cx6/generate_mutation_vectors.py --guest |
  diff -u verification/cx6/guest_vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVmComplexArray|FullyQualifiedName~ExpandedVmComplexCliTests'
```

The guest-mode fixture (seed 20261230) comprises 24 scenarios, 1,491
operations, 1,329 successes and 162 expected terminal traps. It excludes
heap-only exact push, clear and shrink; adds guest info/load/deep-copy
and wrong-tag checks. Both previous fixture files reproduce unchanged.
Real assembled guest instructions execute the operations; every result
and protected-heap digest is checked against the independent model.
Each rejected call runs on a fresh replay of its successful prefix,
rather than resuming a trapped guest. See [CX6D](../../docs/complex-cx6d-guest.md)
for register and capability tests and the remaining CX6E/F boundary.

## CX6F independent source replay and acceptance

The source fixture uses a separate Python list/identity model and exact
small-integer pair addition and multiplication, not the heap implementation
or reference arithmetic library. Seed 20261231 produces 40 programs: 24
successes (six per type/profile combination) and 16 intentional bounds
traps (four per combination). Positive programs contain 336 modeled
mutations/operations and 1,277 inline assertions, plus independent final
pair checksums. They cover mutable aliasing, immutable snapshots, copies,
self-append, pop-many, slices/concat, multiplication, function boundaries
and iteration. The successful corpus runs through both interpreter IR
representations, exported code, and serialized expanded-v6 guest images
with last-use enabled and disabled. Traps are terminal; successful guest
runs must reclaim all stack frames and heap allocations.

```sh
python3 -B verification/cx6/generate_source_vectors.py |
  diff -u verification/cx6/source_vectors.json -
python3 -B -m unittest discover -s verification/cx6 -p 'test_*.py' -v
dotnet test tests/TIR.Tests -c Release \
  --filter 'FullyQualifiedName~ComplexArrayAcceptanceTests|FullyQualifiedName~ComplexNativeAotTests'
dotnet test tests/TernaryVm.Tests -c Release \
  --filter FullyQualifiedName~ExpandedVmComplexArrayAcceptanceTests
dotnet test TRIAD.slnx -c Release
```

The [acceptance report](../../docs/complex-cx6f-acceptance.md) separates
source and numerical oracle evidence, protected fault transactions,
logical heap pressure, host logical-cell budgets, and platform limits.
