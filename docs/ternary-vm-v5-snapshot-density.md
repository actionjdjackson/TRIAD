# D7E-4D2 — String-array density and snapshot lifetimes

## Predictions before execution

The [D1 experiment](ternary-vm-v5-snapshot-cost.md) kept four snapshots
live until all writes finished. Here the source stays live until the end.
Create four snapshots in batches of B = 1, 2 or 4. Each batch completes
its writes and observations before the next creation. The first k of
the four snapshots receive one write each, in creation order.

For C slots let P = C + 4, the words in one array backing. Two cached
string literals occupy ten logical words in total. Conservative cleanup
retains all four distinct snapshot homes until exit. Last-use cleanup
can release each completed batch. Let L be four for conservative cleanup
and B for last-use cleanup. The first batch has the most writers.

| Representation | Predicted peak logical heap words |
| --- | --- |
| Eager | `10 + (1 + L) * P` |
| Identity | `10 + 2 * (1 + L) + (1 + min(k, L)) * P` |

Changing the number of populated slots should leave these logical peaks
unchanged. It may affect the number of resident frames and service work.
With 725 slots, serial snapshots and four writers, last-use cleanup
should reduce the eager peak from 3655 to 1468 words and the identity
peak from 3665 to 1472. For the same serial schedule with zero writers,
identity storage should fall from 749 to 743 words. The four-at-once
sparse cases should reproduce D1 logical peaks at matching capacities.
D1 remains an independent test with its original TIR.

## Controls and observations

Use 6, 100 and 725 slots. The same fill loop writes one slot for sparse
input or every slot for dense input. Each populated slot refers to the
same immutable "A" child. The remaining slots are canonical empty. A
writer replaces slot zero with "BB". This isolates the number of live
child edges while holding distinct child allocations constant.

Read the first and final slots of each snapshot in creation order, then
the source. Encode their string lengths as ten base-three digits. These
probes check isolation and the far end of the payload. They cannot detect
an isolated bad interior slot. The interpreter and both VM variants must
return the independently computed integer. Each image runs with profiling
off and on, with equal guest steps, normal exit and complete reclamation.
Compare the measured peaks with both formulas. The two representations
use identical TIR within each pair. Machine frames include image, stack
and heap. Dense setup performs C stores instead of one. Total guest steps
include that setup, and SYS calls hide internal service work. This test
makes no throughput claim.

## Reproduction

Use a fresh output directory. Run from the repository root with .NET 10.

```sh
out=$(mktemp -d "${TMPDIR:-/tmp}/triad-4d2.XXXXXX") &&
git rev-parse HEAD > "$out/revision.txt" &&
git write-tree > "$out/index-tree.txt" &&
git status --short > "$out/status.txt" &&
dotnet --info > "$out/dotnet.txt" &&
TRIAD_4D2_CSV="$out/density.csv" dotnet test tests/TernaryVm.Tests -c Release \
  --filter FullyQualifiedName~ExpandedVmManagedStringArraySnapshotDensity &&
wc -l "$out/density.csv"
```

With the CSV path set, the full matrix includes 90 TIR workloads, 360
configuration rows and 720 VM runs. Expect 361 lines including the header.
The output file must be new. Retain partial results for diagnosis. Without
the variable the regression suite exercises a smaller matrix at 100 slots
with zero and four writers, both densities and all three batch sizes.
The full run records both hashes, raw peaks and predicted peaks for each
row. Review the working tree and environment before comparing runs.

## Observed D2 results

The December 22, 2026 author-supplied `density.csv` contained 360 unique
configurations covering the complete matrix. All 360 length encodings
and logical heap peaks agreed with independent calculations. Reconstructing
the 90 TIR texts reproduced every recorded TIR digest. All 60 sparse
batch-four controls matched the corresponding D1 logical heap peaks.

### Snapshot overlap

For 725 slots and four writers, the two densities gave identical logical
peaks. The table reports peak live logical heap words.

| Cleanup | Batch | Eager | Identity |
| --- | ---: | ---: | ---: |
| Conservative | 1, 2 or 4 | 3655 | 3665 |
| Last use | 4 | 3655 | 3665 |
| Last use | 2 | 2197 | 2203 |
| Last use | 1 | 1468 | 1472 |

With serial lifetimes, last-use cleanup saved 59.84% in each representation
when all four snapshots changed. With zero writers, the same change saved
only six identity words (749 to 743) because all snapshots shared one
backing. The eager peak still fell from 3655 to 1468.

### Image size and whole-machine frames

Across 180 comparisons holding slots, density, batch, writers and
representation fixed, enabling last-use cleanup added 90 guest instructions
and 90 image words. Stack size remained 59 words. Conservative images
occupied 694 to 726 words. Last-use images occupied 784 to 816 words.
The VM maps every image page at startup, so each last-use image required
two 729-word frames and each conservative image required one. See
[expanded machine layout](../tools/TernaryVm.Core/ExpandedVmMachine.cs)
and [memory geometry](../src/TRIAD.Architecture/ExpandedMemoryGeometry.cs).

| Logical heap change with last use | Fewer peak machine frames | Equal | One more |
| --- | ---: | ---: | ---: |
| Lower | 27 | 6 | 87 |
| Equal | 0 | 0 | 60 |

All 27 reductions occurred at 725 slots. For example, with 725 dense
slots, serial lifetimes and four writers, both representations fell from
eight to six peak machine frames. With 100 slots, serial lifetimes and
four writers, the eager heap fell from 530 to 218 words while machine
frames rose from three to four. The code-size cost depends on the image's
position relative to a page boundary. These counts describe the chosen
matrix and cannot estimate how often a program benefits in production.

### Density and representation

Dense input left logical heap peaks unchanged in all 180 density pairs.
It increased peak machine frames by one in 49 pairs and left 131 unchanged.
Each additional filled slot added 29 guest steps in the setup loop.
The dense case repeats one immutable child, so it does not measure the cost
of allocating a distinct string per slot.

Across 180 matched representation pairs, identity storage reduced logical
peaks in 106, tied in eight and increased them in 66. It reduced peak
machine frames in 36 and tied in 144. Guest steps, stack and image word
counts matched within every pair. A SYS instruction can hide different
amounts of copying and reference-count work. Measure that service work
separately before drawing throughput conclusions.

The CSV SHA-256 was
`44129f41cbb3774e66d35f15beaea745e0458112385e8d77263c3db8696fed36`.
It contained 360 distinct image digests. Image bytes, local Git revision,
SDK details and the full Release test log were unavailable for this review.
