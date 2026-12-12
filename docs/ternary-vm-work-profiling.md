# Phase 3E.7B — logical memory traffic and field routing

`run ... --profile` retains the Phase 3E.7A output and adds four PROFILE lines:
`memory`, `memorySubset`, `routing` and `allocator`. The C# API exposes a detached
`machine.Profile!.Work` record. No new image version, ISA, compiler flag or guest
state is introduced. All counters are cumulative across Step/Run suspensions.

## Accounting contract

- Fetch: one logical word per in-range fetch, including invalid encodings.
  Out-of-range fetches do not read RAM. `fetch = steps - fetchFaults`.
- Guest read/write: completed LD/ST transfers, regardless of address region.
- Stack read/write: completed LDSP/STSP transfers only.
- Monitor read/write: completed explicit VM RAM word accesses made by services,
  including owner slot accesses, descriptor/payload reads, and bulk operations.
  UTF-9T traversal counts each span index access, including repeated accesses to
  the same word; a local word's repeated GetDigit calls are not RAM reads.
  Bulk transfers count their length, not one per host Array.Copy/Fill invocation.
- Total read = fetch + guestRead + stackRead + monitorRead.
  Total write = guestWrite + stackWrite + monitorWrite.
- Initialization, copied, reclaimed are subsets, not extra traffic. Initialization
  counts managed allocation zeroing plus canonical F27 fill (including overwrites).
  Copied counts compact buffer-copy payload words, included once in monitorRead
  and once in monitorWrite. Reclaimed counts zeroing on actual reclamation.
  Legacy guest-generated buffer initialization/copy loops are counted as guest
  reads/writes, not in these monitor subsets. Text allocation payload writes are
  monitor writes but not compact buffer-copy payload words.
- Failed accesses do not count transfers that never occurred; descriptor reads
  that precede a later trap still count. Counters exclude constructor image
  loading/zeroing, snapshots, host output buffers, host allocator metadata,
  register accesses, and host array/reference/object traffic.

Routing counters count field widths of successful guest Extract/Insert and
27 trits for each successfully returned compact codec Pack/Unpack. They are
useful selected-digit counts, not total ALU digit operations: insertion range
checks, padding, copying preserved digits, scalar conversion, UTF-9T digit
processing, and failed codec calls are not included. Existing Phase 3E.7A
attempt counters remain available; arithmetic ALU metrics remain unchanged.

Allocator counters count calls at the VM-to-allocator boundary (init,
TryAllocate, GetSize, Retain, Release, Diagnostics, Snapshot, ValidateInvariants),
including calls that fail. Internal list searches, splitting, coalescing and
metadata operations are not measured. Host observers are excluded.

## Predictions for the 1000-copy compact buffer workload

With the recorded Phase 3E.7A profile, expect 65062 fetches, 17007 stack reads,
8008 stack writes, 64000 copied payload words, 66066 initialized words and
66066 reclaimed words. The latter two include the two descriptor words in each
of the 1001 allocations. Monitor reads are predicted to be 75003 (8002 descriptor
reads, 64000 copy reads, 2000 indexed reads, 1001 slot reads); monitor writes
200136 (66066 initialization, 2002 descriptor writes, 64000 copy writes, 1001
indexed writes, 1001 slot writes, 66066 reclamation). This predicts 157072 total
reads and 208144 total writes. These are analytical expectations, not executions.

Compare all seven established images with and without profiling; preserve output,
HALT and HEAP diagnostics, and run the full regression suite. Record paired,
compact-text and compact-buffer variants separately. These counters quantify the
logical operations of this software model, not hardware bus transactions, cycles,
latency, or energy. Use a separate uninstrumented timing experiment in 3E.7C.
