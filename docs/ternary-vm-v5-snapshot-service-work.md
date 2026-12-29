# D7E-4D3 — Protected work and host time for string-array snapshots

## Predictions before running

Use the [D2 programs](ternary-vm-v5-snapshot-density.md) unchanged. Let C be
capacity, N the number of populated slots (one or C), and k the number of
distinct writers. Four eager copies should write 4N child handles before
mutation. Four shared snapshots should initially write zero child handles.
The k subsequent detachments should populate kN slots including k new
values. Thus replacement construction copies k(N - 1) existing nonempty
handles. This prediction holds for all three lifetime schedules because
the source stays live. Total allocated logical words should be
`10 + 5(C + 4)` for eager execution and `20 + (1 + k)(C + 4)` for identities.
Cumulative volume can remain constant even if earlier cleanup lowers the peak.

For dense inputs we predict three full resident scan passes per eager
copy and three scans excluding the changed slot per detach. Cold demand-zero
pages can reduce sparse scan counts. The eager and identity paths may
favor different workloads. Avoid inferring timing ratios from word counts.

## Scope of the observer

The internal per-heap observer is null by default. Only the D3 test
attaches it between machine construction and the end of Run. The
instrumented run also enables existing growth diagnostics. The same
image must pass with both observers off. Counts cover setup, snapshots,
writes, observations and exit cleanup. Machine initialization and the
post-run allocation invariant walk are excluded. No guest operation,
selector, representation or existing growth metric changes.

D3 schema version 1 separates the following work in `work.csv`.

| Columns | Counting rule for these workloads |
| --- | --- |
| count_reads, count_writes | Successful accesses at offset zero, including validation, initialization and aggregated reference-count updates. These count word accesses. A single write can retain many edges. |
| header_reads, header_writes | Successful accesses at offsets 1 through 3, including the backing pointer at identity offset 1 and each detach publication. |
| payload_reads, payload_writes | Successful handle-based accesses at offsets 4 and above, including packed string contents and array slots. |
| copy_scan_reads, release_scan_reads | Additional direct resident slot reads during sparse projection passes and final release. Repeated passes count each read. Skipped cold pages contribute zero. |
| clear_writes | Additional direct zero writes when releasing part of a resident page. Whole-page unmapping contributes zero. |
| allocations, releases, allocated_words, released_words | Successful extents and cumulative logical words, including identities, backings and both literals. |
| eager_copies, snapshots, detachments | Successful eager copies, identity snapshots and changes of backing, respectively. |
| constructed_slots | Nonzero slots written when constructing a new parent or backing. Included in payload_writes. Detachments include the new value. |

For covered operations, sum the three handle-based read columns and
both scan columns to get observed protected word reads. Sum the three
handle-based write columns and clear_writes for observed writes. Keep
the two totals distinct from allocations, slot construction and guest
steps. Offset classification relies on the managed layout used here.
The observer does not cover arbitrary raw buffers, growth, deep-copy or
bulk transactions, page lookup, allocator search, host scratch structures
or implicit clearing on unmap. No hardware cost weights are assumed.

## Protocol

Run the service-work test alone in Release on an otherwise idle host.
Record power mode and thermal conditions separately. Without TRIAD_4D3_DIR,
the test runs a 32-configuration regression subset with no timing or files.
A fresh directory selects the full D2 matrix. Each image is compiled once,
serialized and reparsed. Require matching interpreter and VM results,
guest steps with profiling off and on, D2 heap peaks and full reclamation.
The extra failed-store test checks that a rejected write and a same-value
write leave a shared backing attached.

Host timing uses only 725 slots, both densities, batches 1 and 4, writers
0, 2 and 4, and both cleanup settings. For each of 24 matched comparisons,
alternate first position across six warmup and 16 measured pairs.
Negative round indices are warmups. Each sample uses a fresh machine,
growth profiling disabled and no observer. Only Run is timed. Managed
allocations are current-thread byte deltas around Run and timestamp reads.
The build still contains inactive observer checks. Results describe this
instrumented build and the complete workload, including fill and exit.
They cannot isolate SYS latency. The shared test process permits JIT,
GC and thermal carryover. Preserve all trials. Treat these times as
exploratory and replicate before making performance claims.

From the repository root, use a fresh directory for each attempt.

```sh
out=$(mktemp -d "${TMPDIR:-/tmp}/triad-4d3.XXXXXX") &&
git rev-parse HEAD > "$out/revision.txt" &&
git write-tree > "$out/index-tree.txt" &&
git status --short > "$out/status.txt" &&
dotnet --info > "$out/dotnet.txt" &&
TRIAD_4D3_DIR="$out" dotnet test tests/TernaryVm.Tests -c Release \
  --filter FullyQualifiedName~ExpandedVmManagedStringArrayServiceWork &&
python3 -B scripts/check_snapshot_service_work.py "$out"
```

Check for unstaged source and untracked files before relying on the
index tree. Optionally pass `--control /path/to/density.csv` to the
checker on its first run to compare D2 results, steps, occupancy,
sizes and hashes. Output files use exclusive creation. Keep partial
reports on failure. Expect 360 work rows, 1,056 timing rows including
288 warmups and 24 summary rows, excluding headers. The summary reports
the median of paired identity/eager times. Values below one favor identity.
Flag an absolute change above 10% between the first and second eight-round
medians of either mode. A warning never discards samples. D3 execution
and host measurements are pending.
