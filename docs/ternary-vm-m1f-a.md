# M1F-A · Private context paging and atomic cross-page operations

December 27, 2026. The author authorized resuming M1F after the
[M1E-C checkpoint](ternary-vm-m1e-c.md); its Mac acceptance was not
separately reported. This checkpoint implements the private page core
of the [frozen M1A P1/P3/P4 contract](ternary-vm-m1a/contract.md).
It remains in the isolated M1 host-reference assembly. Existing v1–v6
execution paths, compiler, source/TIR and selector bindings are unchanged.

## Address geometry and context isolation

One word is 27 balanced trits. Use the approved unsigned logical range
0 through 387,420,488, with an exclusive top of 387,420,489.
Two divisions by 729 yield the region, page and word offset (6/6/6 trits).
Use a checked larger intermediate for base plus displacement, with no
wrapping, masking or negative-to-high reinterpretation. A nonzero access
to the exclusive top fails.

Each context has its own 729-entry root and lazily instantiated 729-entry
second-level tables. Drop a leaf when its final mapping disappears.
There is no translation cache. Equal numeric logical addresses in two
contexts refer to distinct private backing pages; a PID reused after
exit gets a fresh protected incarnation. Context operations are trusted
serialized host methods, not guest instructions or an identity selector.

A trusted extent reservation declares a page-aligned base, positive page
count and data rights. Validate range and rights before checking the
complete extent for collisions and capacity. The returned extent receipt
must be a member of the context's live protected set; equal fields,
foreign receipts, stale receipts and fabricated receipts confer no
release authority. Release removes the entire raw extent, including its
rights and backing. Context teardown removes all extents and rejects
subsequent use. The reference is not yet a VM grant token.

## Commitments and residency

The global installed capacity defaults to 531,441 words (729 pages).
The trusted constructor accepts positive whole page multiples up to the
logical word count; there is no runtime resize. This is not yet the
M1-only command-line option. With private pages only, a unique backing
has one mapping, so the sum of local mapped pages equals global
commitments. Different contexts contend for that same global capacity.
No delegation/assigned subquota or shared mapping is implied.

| Operation | Committed pages | Attached resident frames |
|---|---:|---:|
| Reserve one page | +1 | 0 |
| Read untouched authorized page | unchanged | unchanged |
| First write, even zero | unchanged | +1 |
| Further read/write | unchanged | unchanged |
| Release materialized page | −1 | −1 |
| Release untouched page | −1 | 0 |

The reference frame provider is bounded by installed pages, allocates
or reuses a zeroed host array of 729 signed words, and scrubs returned
frames before reuse. It can deny an allocation on an injected one-shot
failure after a specified number of successful rentals. On denial,
staged frames are returned before reporting failure, and no existing
frame is changed. A free host array can be retained in the provider
pool; the resident ledger counts **attached modeled payload frames**,
not host process RAM or physically measured memory. Metadata, staging
arrays and spare pooled frame storage are not measured as physical
ternary costs. Host metadata-allocation exceptions and fatal host
termination are outside the simulated payload-failure boundary.

## Rights and fetch

| Page kind | Numeric read | Numeric write | Fetch | Raw extent release |
|---|---|---|---|---|
| Raw, no data rights | denied | denied | denied | allowed with receipt |
| Raw, read-only | allowed | denied | denied | allowed with receipt |
| Raw, read/write | allowed | allowed | denied | allowed with receipt |
| Managed reservation | denied | denied | denied | denied |
| Code | allowed | denied | within declared instruction extent | denied |

The code test hook accepts a trusted, already decoded 27-trit word
sequence at zero, validates its word bounds, page-rounds storage,
materializes the code and records the exact instruction extent.
Padding is zero-readable but cannot be fetched. No writable-executable
mapping is created. A denied late frame rental rolls back the whole
code mapping. This is **not** the image parser, activation protocol,
instruction decoder or M1 stack loader. Data-only fixtures may map the
final logical page; code itself leaves room for the future guard page.
Code and managed reservations can only be removed by whole-context
teardown in this checkpoint.

Managed reservations are placeholders for the later protected object
arena connection. No typed managed payload access is added here:
the M1E-C backing arena is still a separate isolated host-reference
model, not yet connected to this page root. Do not treat the two models
as a combined memory authority or count their separate ledgers as one.
[M1F-B1](ternary-vm-m1f-b1.md) subsequently unifies them and protects live
extent and pin lifetimes; no integrated executable path is enabled yet.

## Cross-page copy and failure ordering

A nonzero raw span uses the complete numeric range check
`start <= top`, `count >= 0`, `count <= top - start`.
The copy validates the entire source first, then the entire destination,
in ascending page order. Nonzero copies may span contiguous separate
raw extents. Check each mapping and its rights. Managed pages are
never implicitly deputized as raw memory.

For a zero-length raw copy, require explicit live source and
destination extent receipts so a one-past address is meaningful
within its corresponding validated container, including the exclusive
logical top. Both receipts must carry the required rights. No frame
is materialized by an empty authorized copy.

After complete permission preflight, stage the complete source
payload, then stage all missing destination frames. Publish frames
only after every rental succeeds and copy the staged words. This
implements overlap-safe semantics in either direction, including
cross-page copies. The copy buffer is a host allocation bounded by
the validated logical span; an allocation denial returns
`MemoryLimitExceeded` before mutation. No issue is raised as a guest
fault or PC update in this standalone core.

The host result statuses follow the approved contract where applicable:
`MemoryBounds`, `UnmappedAddress`, `AccessDenied`,
`MemoryLimitExceeded`, `InvalidProgramCounter`, `InvalidHandle`,
`InvalidSystemCall` and `ObjectBusy` (occupied trusted placement).
No selector or trap number is assigned. The provider's injected fault
counter is diagnostic test state, not an architectural ledger.
The invariant checker reconciles extents with their local roots,
last-level table counts, local mapping and residency counts, and the
global commitment/residency totals.

## Verification

The independent [flat-page model](../verification/m1f/generate.py) uses
dense Python word arrays and dictionaries keyed by flat page number,
rather than the two-level C# root, extent objects or frame recycler.
It checks every copy word's permission individually and constructs
source values before committing. Seed 20261227, eight independent
200-operation scenarios, two contexts per scenario, six installed
pages, addresses around both a page and region boundary and the
highest logical page. It compares the complete accessible payload of
every mapped page, rights, residency, region/extent and global ledgers
after each operation. Protected/no-access pages are also checked as
nonresident and unreadable. All generated denials preserve the model
fingerprint.

| Outcome | Count |
|---|---:|
| Success | 655 |
| AccessDenied | 389 |
| UnmappedAddress | 228 |
| ObjectBusy | 129 |
| MemoryLimitExceeded | 84 |
| MemoryBounds | 60 |
| InvalidHandle | 55 |
| Total | 1,600 |

The mandatory prefix contains a two-frame copy denied on the final
rental followed by a successful retry, a denied final destination word,
foreign extent release and zeroed reuse. Seven deterministic tests
add exact architectural geometry, overflow, exclusive top, installed
memory validation, two-context global accounting, first zero writes,
source-first failure precedence, preservation of a preexisting
destination on late failure, overlap in both directions, zero-span
authority, guarded code fetch limits, managed-raw exclusion, code
load rollback, forged receipts, actual PID reuse and total cleanup.

```sh
python3 -B verification/m1f/generate.py |
  diff -u verification/m1f/vectors.tsv -
python3 -B -m unittest discover -s verification/m1f -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1ContextMemory|FullyQualifiedName~M1Ownership|FullyQualifiedName~M1Backing|FullyQualifiedName~M1LocalHandle|FullyQualifiedName~ExpandedVmHandleTests'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance evidence

Linux x64 .NET 10: the isolated M1 core Release build passed with
zero warnings and errors. An initial test build encountered missing
cached NuGet dependencies; a full solution restore resolved it.
All four M1E-A/B/C and M1F Python fixtures reproduced byte-for-byte and
their model tests passed. All 33 focused .NET tests passed (eight new
M1F tests plus 25 previous M1E/expanded-handle regressions).
The full serialized Release regression
(`-m:1 -nodeReuse:false -p:UseSharedCompilation=false`) passed:

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| TernaryAlu | 30 | 0 | 0 |
| TernaryVm | 1,009 | 0 | 1 |
| TIR | 1,074 | 0 | 7 |
| TRIAD.Float | 55 | 0 | 0 |
| TRIAD.Text | 13 | 0 | 0 |
| Total | 2,181 | 0 | 8 |

Seven platform-dependent native-build/AOT tests and the configured
external simulator test were skipped (simulator unavailable).
The author subsequently reported Mac-side acceptance. No commit or tag was made here.

## Next checkpoint

[M1F-B1](ternary-vm-m1f-b1.md) connects protected M1E-C object lifetimes
to actual private managed page reservations and a single context identity
and prevents raw decommit underneath live or pinned objects.
[M1F-B2](ternary-vm-m1f-b2.md) adds stack growth/shrink and moving guard transactions and strict loader
activation. Preserve scalar/ref exclusion and tagged storage
authority. M1G privilege/fault frames, M1H quota/delegation, M1I
shared grants and M1J modeled metadata and P5 remain separate.
