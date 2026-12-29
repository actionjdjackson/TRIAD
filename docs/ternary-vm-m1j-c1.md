# M1J-C1 · Live handle and ownership metadata

A slot can be reused while a kernel pin still holds its former object.
This checkpoint tests whether independent protected records preserve
that lifetime, including the object's outgoing references. It uses the
[J-A codec](ternary-vm-m1j-a.md) and the [J-B mode switch](ternary-vm-m1j-b.md).
The host implementation remains the default. No guest instruction,
selector, register binding, image or packed handle changes.

## Storage

Each modeled context has one additional sparse J-A store. The following
layout uses whole 27-trit words except for the approved packed descriptor
and handle. The ranges are contiguous in the order shown.

| Record | Number of positions | Words per position | Contents |
|---|---:|---:|---|
| Local slot | 531,440 | 3 | Generation, owner count, target |
| Managed backing | 387,420,489 | 4 | Three descriptor words, pin count |
| Owning field | 387,420,489 | 2 | Layout marker and child handle |

The reservation is 2,326,117,254 logical words per context. It is separate
from both page metadata and guest payload. No block is allocated for a
hole. Each populated block has 729 words. On a live context the number
of active words is the sum of issued slots, twice the live slots, four
times the unreclaimed backings and twice the declared owning fields.

Slots and backing IDs start at one. Slot target values are a positive
backing ID, −1 for a raw receipt or −2 for a shared receipt. A released
slot retains just its generation. A slot at the generation limit retires.
Context exit clears the issued range, including generation history.
A new incarnation cannot use a capability from the previous one.

Each managed object occupies at least one disjoint logical word, even
when pinned after its last local release. The logical word count therefore
bounds the required backing IDs. Allocation probes all four words at a
candidate ID. A released ID can be reused only after the last pin and
local slot are gone. Relocation updates one descriptor without changing
the backing ID. It leaves the old descriptor and edge records in place
on a modeled allocation denial.

The field index is the logical address of the owning cell. A pair of
zeros denotes scalar storage. A marker of one and a zero child word
denote a null owning cell. For an overlapping move the kernel stages
all outgoing edges, clears the source records, then writes the destination.
Multiple fields naming the same child retain separate owners.

## Accounting and limits

The runner appends handleChecks, handleReads, handleWrites, handlePeak
and handleReserved to the existing METADATA line with
`--metadata modeled --profile-metadata`. Checks count protected slot
validations reached after host capability screening. Numeric rejects
that never reach the store add no check. The counters include all
protected accesses up through observation, before context exit.
Harness invariant checks also perform reads when explicitly requested.
Keep those outside measurement windows.

With a fresh context, an object with no owning fields takes seven reads
(three candidate slot words and four candidate backing words) and seven
writes. Inspecting it adds seven reads (three slot words, three descriptor
words and one count). Releasing it leaves only one active generation word.
These counts exclude page and payload accesses.

The trusted host still holds capability identities, token sets, layout
keys, receipt objects, indexing and free-slot structures, aggregate
ledgers and transient staging. The modeled path checks protected words
against host witnesses. A disagreement raises an invariant error.
This does not detect every possible corruption. Register and stack tags,
saved frames, quotas, grants and shared sequences still require separate
accounting. This checkpoint cannot establish total kernel metadata cost,
compatibility or performance.

## Verification

The existing Python fixtures supply expected states for 1,760 graph
transactions and 3,440 encoded service attempts. Each replay runs on
the host reference and on modeled storage with profiling off and on.
Additional tests exercise a two-pin orphan, duplicate child references,
overlapping relocation, retirement, malformed records and teardown.

```sh
python3 -B -m unittest discover -s verification/m1f-b1 -p 'test_*.py'
python3 -B -m unittest discover -s verification/m1g-b2b -p 'test_*.py'
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1'
python3 -B verification/m1j-c1/check_guest.py
dotnet test TRIAD.slnx -c Release
```

The nine-instruction CLI probe creates a one-word object at 729, releases
it and returns 42. It checks three slot validations, 25 handle-store reads,
14 writes and seven peak active words. Release resolves the slot for
borrow, extent exclusion and consumption. Two descriptor reads cover
the release result and backing cleanup. The 14 writes include seven
initial words, the owner decrement, two cleared slot words and four
cleared backing words. These counts belong to this probe only.
