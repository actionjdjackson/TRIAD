# D7E-4D1 — Cost of four live string-array snapshots

The author reported all D7E-4C Release gates passing after the MSTEST0037
assertion fix. The reported run did not include exact totals. This follow-up
uses the same opt-in interpreter and VM comparison with a bounded TIR
workload. It changes no production behavior or counters.

## Prediction before measurement

Keep one source and four snapshots live. Allocate exactly C slots, store
"A" at index zero and leave the rest canonical empty. Change index zero
to "BB" on the first k distinct snapshots, then read all five arrays.
The eager VM allocates five arrays of C + 4 protected words. The identity
VM uses five two-word identities and k + 1 backings of C + 4 words.
The source keeps its backing through the last write. Both variants use
the same string literals. Predicted eager minus identity peak logical
heap words are therefore `(4 - k) * (C + 4) - 10`.

| Slots | 0 writers | 1 writer | 2 writers | 3 writers | 4 writers |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 10 | 5 | 0 | -5 | -10 |
| 6 | 30 | 20 | 10 | 0 | -10 |
| 100 | 406 | 302 | 198 | 94 | -10 |
| 725 | 2906 | 2177 | 1448 | 719 | -10 |

Positive numbers predict savings for the identity representation. Zero
means equal peaks. Negative numbers favor the eager representation.
These are predictions for this sparse allocation pattern. Changing a
slot to its existing handle can avoid detachment and is outside this test.

## Method

Run 20 TIR programs, each with conservative and last-use cleanup and both
representations. Reparse each compiled image and run it with growth
profiling disabled and enabled. Require both runs to match the expected
base-three encoding of the five string lengths, the interpreter result and
each other's machine steps. Require stack restoration and full managed
heap reclamation. The last-use setting may affect instruction counts.
All five arrays must still be available when the writes finish.

The CSV contains 80 rows on success. Each pair shares a TIR digest.
The image digest identifies serialized VM code. Peak frames cover the
whole machine including the image and stack. Machine steps count guest
instructions, including a system call as a single instruction regardless
of its internal work. Neither metric establishes host speed, hardware
latency, total allocation traffic or the benefit of changing other array
types. No host timing or legacy-only parent allocation counter is used.

## Reproduce from the repository root

```sh
out=$(mktemp -d "${TMPDIR:-/tmp}/triad-4d1.XXXXXX") &&
git rev-parse HEAD > "$out/revision.txt" &&
git write-tree > "$out/index-tree.txt" &&
git status --short > "$out/status.txt" &&
dotnet --info > "$out/dotnet.txt" &&
TRIAD_4D1_CSV="$out/snapshots.csv" dotnet test tests/TernaryVm.Tests -c Release \
  --filter FullyQualifiedName~ExpandedVmManagedStringArraySnapshotCost &&
wc -l "$out/snapshots.csv"
```

The file is created exclusively. Use a fresh directory on each attempt.
Keep partial results on failure. The index tree describes the staged
files. Check for unstaged or untracked source before treating a run as
reproducible. Without the environment variable the test writes no report.

## Observed results from the author-supplied CSV

The December 22, 2026 report contained all 80 configurations exactly once.
All 80 encoded results matched the expected five string lengths. Rebuilding
the 20 TIR texts independently reproduced the TIR digest on every row.
All 40 eager/identity pairs matched the predicted peak differences exactly.
Both cleanup settings yielded the same peaks, so the table shows each
workload once. Each writer changes one slot in a different snapshot.

| Slots | Eager peak, all cases | Identity, 0 writers | 1 writer | 2 writers | 3 writers | 4 writers |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 35 | 25 | 30 | 35 | 40 | 45 |
| 6 | 60 | 30 | 40 | 50 | 60 | 70 |
| 100 | 530 | 124 | 228 | 332 | 436 | 540 |
| 725 | 3655 | 749 | 1478 | 2207 | 2936 | 3665 |

All counts above are peak logical heap words, including ten words common
to both representations. Across 20 workloads, identity storage used fewer
words in 13, tied in two and used more in five. The exact break-even
condition is `(4 - k) * (C + 4) = 10`. With all four snapshots changed,
all five backings were needed and the five identities added ten words.
With 725 slots and no writers, the reduction was 2,906 words (79.51%).

Peak whole-machine frames were three for both modes at 1, 6 and 100 slots.
At 725 slots, eager execution peaked at seven frames. Identity execution
peaked at 4, 4, 5, 6 and 7 frames in order of increasing writer count.
The first additional backing increased logical occupancy by 729 words
without changing the observed frame peak. Sparse occupancy and page
boundaries limit extrapolation to densely populated arrays.

For a fixed cleanup setting, each pair had equal guest steps, image size
and stack size. Conservative execution took `378 + 7k` guest steps and
used `413 + 8k` image words. Last-use cleanup added 60 steps and 60 image
words in every case. Stack size was always 32 words. The forced overlap of
all five array lifetimes leaves little opportunity for early reclamation.
This experiment cannot establish equal service costs or host execution
times. A follow-up could vary snapshot lifetimes and populated-slot density
independently before using these measurements to guide array policy.

The reviewed file was `snapshots.csv`, SHA-256
`c44a8a8fd0def40ec3ac9b478243e62969bb88efca377d10b15371bd8ba1b7fe`.
The report contained 80 distinct image digests. Image bytes, Git provenance,
SDK details and the full Release test log were unavailable for this review.
