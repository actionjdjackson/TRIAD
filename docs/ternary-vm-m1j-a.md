# M1J-A · Protected metadata storage and record codecs

Hypothesis — the approved sparse protected store can round-trip page
entries and object descriptors at the full M1 limits without changing
guest handles or consuming guest payload pages. Rejected operations
should leave stored words and completed transfer counts unchanged.

## Scope and review

The author reported M1I-B passing and approved the M1J checkpoints,
sparse 729-word blocks, two-word page entries and the new three-word
descriptor layout. J-A implements these formats and an isolated store.
The executing M1 kernel still uses the host reference. J-B will connect
page translation and backing records. J-C covers handles, ownership,
quotas and grants. J-D compares guest traces and measurements. J-E covers
legacy compatibility and final validation. No image flag, selector,
guest handle, legacy allocator or compiler behavior changes here.

## Field convention

The tables list fields from low to high. Every unsigned field is centered
independently. For radix R = 3^width, store x when x is at most floor(R/2)
and x − R otherwise. Decoding splits signed balanced fields before taking
residues. Each word must fit ±3,812,798,742,493. Reject unknown markers
and invalid domains. An all-zero record is never a valid live entry.

### Page entry

| Word | Trit positions | Field |
|---|---|---|
| 0 | 0–26 | Positive backing ID |
| 1 | 0–11 | First logical page of extent, 0 through 531,440 |
| 1 | 12–18 | Managed users, 0 through 729 |
| 1 | 19–20 | Kind, raw 0, managed 1, code 2, stack 3, shared 4 |
| 1 | 21 | Signed data rights, none −1, read 0, read/write +1 |
| 1 | 22–26 | Format marker 1 |

Code starts at page zero and is read-only. Stack is read/write. Shared
pages require read or read/write. Positive user counts require read/write
managed pages. Manually reserved managed placeholders may have zero users.
Residency belongs to backing state. The codec cannot check a backing ID
against a live table or prove that a page belongs to an extent. Those
checks require the corresponding J-B records.

### Object descriptor

| Word | Low 18 trits | Remaining nine trits |
|---|---|---|
| 0 | Logical base | Low nine type trits |
| 1 | Extent in words minus one | Middle nine type trits |
| 2 | Logical length modulo 3^18 | Two high type trits followed by a seven-trit marker |

Recombine the three unsigned type limbs with weights 1, 3^9 and 3^18.
The resulting type must be in 1 through Int32.MaxValue. Marker 1 gives
the ordinary length. Marker 2 means exactly 387,420,489 words and requires
a zero low field, full extent and zero base. All other markers fail.
For example, a type-27 full-space object with length zero encodes as
(10460353203, −1, 3486784401). Changing only its length to the full
extent changes the final word to 6973568802. The full length therefore
cannot alias zero. The interval must fit the logical space and the
length cannot exceed the extent. This layout is independent of legacy
packed descriptors. Generation, pins and reference counts are separate
from the four fields in M1ObjectDescriptor.

## Accounting and boundaries

A store reserves a logical interval of 1 through 3,812,798,742,493 words,
indexed from zero. No guest frame is rented. Read holes return zero and
allocate nothing. A successful write activates every addressed word,
including explicit zeros. Clear deactivates words and releases empty blocks.
Active and peak active count individual words. Allocated and peak block
words count full 729-word blocks, including unused tail space. They can
exceed the logical reservation when the last block is partial.

Counters measure requested protected word transfers. Completed reads
include holes and records subsequently rejected by decoding. Completed
writes include overwrites and every word of a clear, even across holes.
Empty or out-of-range spans, malformed source words and failed semantic
encoding transfer nothing. A failed read span leaves its destination
unchanged. Profiling off returns null transfer counts. Occupancy stays
available in both modes.

Typed reads always decode the stored words, with no decoded object cache.
The host dictionary, nullable occupancy markers, block counts and temporary
allocation list model sparse storage and accounting. They do not implement
guest allocation authority. Host allocation exceptions propagate separately.
No claims are made here about full kernel metadata traffic, latency, host
allocation totals, device area or parallel operation.

## Reproduction

Run from the repository root with Python 3 and .NET 10.

```sh
python3 -B -m unittest discover -s verification/m1j-a -p 'test_*.py' -v
python3 -B verification/m1j-a/generate.py | diff -u verification/m1j-a/vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1Metadata'
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1'
dotnet test TRIAD.slnx -c Release
```

The Python oracle constructs balanced digits by repeated division and
checks the frozen TSV. The C# tests use both encoding and decoding against
73 page and 192 object vectors, 20,000 seeded descriptor round trips,
malformed records, cross-block storage and 2,000 operations against a
dense reference in both profiling modes. These are component tests.
The final three-vector guest workload remains part of J-D.
