# M1J-B · Live protected page metadata

Hypothesis — a one-word region entry, two-word page entry and two-word
backing record can reproduce the reference kernel across 729-word page
and region boundaries. A shared first write should publish one resident
frame, and only the final unmap should clear the backing record.

The author reported J-A passing and approved the region and backing
sizes and the three J-B checkpoints. This patch combines B1 translation,
B2 page lifetime and sharing, and B3 differential checks.

## Selection

The M1 runner defaults to host page tables. Select modeled pages with
`--metadata modeled`, or request the reference explicitly with
`--metadata host`. Only modeled pages accept `--profile-metadata`.
The switch adds one METADATA line after the normal result or trap for
an admitted context. It covers load through observation, before teardown.
For example, from the repository root with a supported M1 image, run

```sh
dotnet run -c Release --project tools/TernaryVm.M1 -- run "$IMAGE" --metadata modeled --profile-metadata
```

The kernel constructor also accepts M1PageMode and a profiling flag.
There is no guest-controlled switch or new image field. Page metadata
lives outside the installed payload budget. The two modes use the same
physical capacity, local quotas, guard and frame provider.

## B1 · Translation and accounting

A modeled root logically reserves 729 region words followed by 729
fixed slots of 1,458 words each, totaling 1,063,611 words per context.
The J-A store allocates blocks sparsely. For region r, zero is absent.
The live root word is 729*r + n with n in 1 through 729. The quotient
of (word − 1) divided by 729 must equal r. This validates the slot and
the remaining value gives occupancy. Each new mapping updates that
count. The last removal clears the root word. The entry for virtual
page p begins at 729 + 2*p. A zero pair is absent. Every lookup decodes
the [J-A entry](ternary-vm-m1j-a.md) without a translation cache.
The host root array has length zero in modeled mode.

The kernel reserves two words per installed backing slot. IDs are
one-based and implicit in the record address 2*(id − 1). A zero pair
is free. For positive mapping count m and frame f, the two words are

- f + 3^13 × floor(m / 3^25)
- 3^25 + (m modulo 3^25)

These are nonnegative whole-word integers. The encoding covers up to
Int32.MaxValue × 531,441 mappings, including repeated aliases within
a process. Frame zero means demand zero. A resident slot uses its own
ID as the payload frame key. This works because commitments already
bound the number of frames. No physical array is rented until a write.
The rotating free-slot hint is host state. Each candidate requires a
protected read and cannot be reused while live.

## B2 · Lifetime and scope

The global protected count determines final release. A first write
stages a scrubbed frame before publishing the residency change. Shared
aliases resolve one backing ID. Failed staged copies return rented
frames and do not publish residency. Reclamation clears both backing
words and returns resident payload to the existing scrubbed pool.

Payload arrays and the frame pool remain host resources. Host receipts
retain extent membership, bounds and grant authority. The decoded page
must agree with the receipt on start, kind and rights. Shared buffer
records retain their ordered backing IDs to provision aliases. Conflicts
raise an internal invariant error. These checks are not a general memory
corruption detector. There is no second persistent decoded page table.
The host context directory, ownership, pins, quota and grant records,
sequence state and saved frames are outside J-B's word counts. J-C and
later checkpoints cover the remaining protected state and comparisons.

## B3 · Evidence

The vector fixture initializes A[i] = i and B[i] = 8191 − i in the
trusted harness. The guest adds and sums them using encoded instructions.
The contiguous span starts at 530,712 and crosses 531,441. The fixture
uses 34 data pages plus one code page. The input and output arrays share
a boundary page. Each of the 8,192 outputs was 8,191 and r0 was
67,100,672 after 81,925 instructions in all four configurations.
Host mode has no modeled transfer counters. The harness compares all
registers, checks every output and reconciles the ledgers.

The following transfer deltas cover TryRun only, excluding setup, output
checks and invariant validation. Storage peaks include setup. The CLI
covers a different interval. The raw line is in
[vector-traffic.txt](../verification/m1j-b/vector-traffic.txt).

| Quantity | Modeled result |
|---|---:|
| Translation walks | 114,692 |
| Region and page words read | 344,076 |
| Region and page words written | 0 |
| Backing words read | 245,790 |
| Backing words written | 22 |
| Peak active region and page words | 72 |
| Peak active backing words | 70 |

Each walk reads a region word and two page words on this mapped trace.
Walks include 81,925 fetches, 8,191 taken-branch target checks and
24,576 data translations. Stores check residency before accessing the
frame. Eleven newly materialized output pages each require a second
backing check and a two-word publication. Counts describe this reference
implementation. They exclude host allocation, physical latency, hardware
costs and still-unmodeled records. The three-vector test is an early
page-path check. The complete J-D guest comparison remains open.

Other tests cover the last region, malformed protected records, managed
relocation, stack growth, both shared exit orders, failed copies and
load rollback. A 2,000-operation seeded trace compares three stores
against independently tracked occupancy, values and resident counts.

## Reproduction

Run with .NET 10 and Python 3. Capture the detailed log at a fresh path.

```sh
log=$(mktemp)
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~VectorGuestAgreesAcrossModesAndProfiling' --logger 'console;verbosity=detailed' > "$log" &&
python3 -B verification/m1j-b/check_traffic.py "$log"
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1'
dotnet test TRIAD.slnx -c Release
```

Without an argument the Python checker verifies the archived line.
