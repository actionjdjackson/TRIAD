# C4J-D7C-2B-2A — protected bulk string-array heap transactions

Baseline: author-verified D7C-2B-1 plus fix1. The author approved
HSAPUSHMANY 3676 (r0 receiver, r2 incoming array, r3 signed policy)
and HSAPOPMANY 3677 (r0 receiver, r2 signed count, r3 new owning suffix),
with r1 status. This increment implements heap-only transactions; both
selectors remain invalid until the separately gated guest increment.

## Hypothesis and contract

Bulk push should preserve the destination identity, original live
prefix, fixed tag and parent count while acquiring one child edge for
each appended nonempty slot. Bulk pop should retain source capacity
and parent identity while moving suffix child obligations into one
new count-one exact-length growable parent. Neither operation makes
intermediate changes observable, and all modeled rejection paths
should preserve extents, identifiers, words, pages and counts. These
are predictions pending execution.

Policy -1 is adaptive (3, 2, ceil(1.5)), 0 spare-only, 1 ceil(1.5),
2 double, 3 triple. Validate the complete signed policy; invalid
values trap InvalidSystemCall. No growth is needed if the batch fits.
A batch of zero length is a validated no-op. A fixed or spare-only
receiver with insufficient capacity traps IndexOutOfBounds.
Otherwise required length above the four-word-header ceiling traps
MemoryLimitExceeded. A candidate is max(required, ceil(factor*capacity)),
clamped to the managed ceiling, with equal capacities attempted once.
Fixed-factor modes try exactly one candidate. Old capacity zero uses
required as the initial capacity. No repeated scalar append loop.

## Preflight and commit

Both operations validate parent descriptors and full signed inputs
before touching modeled state. Group touched nonzero children by
full handle identity in an ephemeral table bounded by distinct live
strings and installed nonzero slots. Check aggregate multiplicity
against authoritative positive child counts; push additionally checks
aggregate retain overflow. The table records multiplicities, not a
persistent count mirror. The bulk-specific scratch high-water counts
entries only. As in D4C, relocation trusts the existing typed prefix
invariant rather than revalidating unrelated old destination edges.
Old spare slots that a push would overwrite must be zero.

For spare append, preflight backing for the length word and every
nonzero new slot. For growth, the existing disjoint first-fit allocator
stages the four header words and nonzero old prefix, without issuing
an identifier. Count distinct cold staging pages in increasing
destination order. A second pass counts additional cold append pages,
excluding the last staged page when shared. Staging cannot borrow an
old page. Append can spend the remaining frames plus resident old
source pages with exactly one owner outside the entire new extent.
Attach the new range before detaching the old so a shared page cannot
be incorrectly credited. On success relocate the prefix without
retaining its existing edges, re-resolve the incoming span for
self-append, retain the new child edges once, write nonzero appended
slots and publish new length last. Zero slots never need backing.
An invalid candidate has no modeled side effects; try the next
deduplicated adaptive candidate. The scalar adaptive counter schema
is untouched; existing optional general heap high-water can observe
the transient staged extent and resident frames. No new bulk timing
or physical hardware claim.

For pop, the exact-length growable suffix requires a new identifier
and extent even when count is zero. Preflight the header and every
nonzero suffix destination using currently free frames only. Clearing
slots does not release the old parent extent or its page ownership, so
no old source frame is credited. After allocating, move each nonzero
slot and clear it without ownership arithmetic, set the source length
and publish the new typed parent. Preserve source capacity/tag and
count; child counts remain unchanged, including saturated counts.
Only the moved suffix is validated; unrelated prefix edges retain
the existing trusted typed-slot invariant.

## Acceptance

Ten grouped heap tests cover candidate clamping/deduplication,
fixed spare append and exact duplicate-edge transfers, self-growth
with exhausted identifiers, adaptive logical fallback, multi-page
spare backing, post-detach exclusive-frame credit versus shared
pages, physical candidate fallback, pop preflight/identifier preservation, aggregate overflow and
fault-injected slot validation, and a deterministic 200-step
list/capacity/reference-count differential with profile on/off.

The independent Python page-set oracle in
scripts/check_bulk_string_preflight.py matched 40,000 abstract
layouts. This validates the mathematical page-accounting rule, not
the C# code's execution. The .NET SDK is absent from the patch
workspace; the following Release gates must run on the author's
machine:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayBulkTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

D7C-2B-2B will expose the approved SYS 13 selectors with an explicit
default-off bulk gate and independent adaptive gate. TIR and compiler
integration remain deferred to the next increment.

### D7C-2B-2B — guest binding (author-verified heap baseline)

The author reported all 2A gates passed. This increment exposes only
the already approved selectors, without changing heap or compiler
semantics. The appended default-false ExpandedVmMachine constructor
flag enableStringArrayBulkMutation requires enableStringArrays, and
therefore existing ownership and string-service capabilities.
Policy -1 also requires enableAdaptivePush, including a zero-length or
spare-capacity operation. Other signed policies and pop do not.
No image format change, default change or new CLI option. The old
profile still rejects both selectors; 3678 remains unassigned.

| Selector | Inputs | Success outputs |
| --- | --- | --- |
| 3676 HSAPUSHMANY | r0 borrowed destination, r2 borrowed incoming array, r3 full signed policy (-1/0/1/2/3) | r1 = 0, all other registers preserved |
| 3677 HSAPOPMANY | r0 borrowed source, r2 full signed count | r1 = 0, r3 owning new suffix; all other registers preserved |

Read full signed register words; no narrowing in the wrapper. Each
successful operation advances PC once and consumes one VM instruction
attempt. On trap, PC, SP, all registers and modeled heap stay unchanged;
terminal resume is inert, and no instruction-budget stop is possible
within the synchronous SYS transaction. Pop creates a fresh owning
parent, never an additional reference to the source. The caller must
release the suffix using HREF (-1). Predicted guest equivalence holds
with profiling on/off; prior scalar and managed growth counters are
not reinterpreted as bulk counters.

Seven grouped guest tests check all five policies and exact register
preservation, suffix ownership including a saturated count, zero/full
pop and fixed-policy retention, constructor and selector gates, wide
and wrong-kind operands, aggregate retain failure, logical exhaustion,
and an assembled Unicode self-append/pop/read/release lifecycle under
one-instruction budget/resume with profiling on and off. The lifecycle
should halt with U+1F600 and zero live heap objects. The .NET SDK is absent
from the patch workspace; no new guest execution is claimed.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmStringArrayServiceTests.GuestBulk'
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmStringArrayServiceTests|FullyQualifiedName~ExpandedVmManagedStringArrayBulkTests'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

### Subsequent typed lowering

[C4J-D7C-2B-2C1](ternary-vm-v5-managed-string-array-bulk-tir.md)
routes validated bulk TIR to these existing services. Source compiler
integration remains separate.
