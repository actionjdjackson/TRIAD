# D7E-4D4A — Snapshot crossover experiment

This extends D3 without changing guest semantics, selectors or defaults.
The original D3 generator delegates to the integer-population overload;
its generated text is unchanged. Population is a contiguous prefix, not
random placement. All four snapshots share a live original source in the
identity mode. Each writer changes slot zero exactly once.

Predictions: for capacity C, populated count N, and k writers, eager
construction writes 4N slots and identity construction writes kN slots.
Cumulative allocated words are 10+5(C+4) and 20+(1+k)(C+4), respectively.
Peak occupancy uses the D3 formula unchanged. Intermediate density scan
traffic is measured rather than extrapolated from dense scan counts.

The matrix has 480 work rows. Timing uses 725 slots, both batches and
cleanup settings, all populations for one and three writers, and endpoint
populations for zero, two and four writers: 56 pairs of configurations,
2464 timing rows including 672 warmups. Timing uses the D3 alternating
order, six warmup and sixteen measured rounds, with observers disabled.
Smaller capacities are work-only; do not infer their host timing crossover.

Run from the repository root in a fresh directory:

```sh
out=$(mktemp -d "${TMPDIR:-/tmp}/triad-4d4a.XXXXXX") &&
git rev-parse HEAD > "$out/revision.txt" &&
git write-tree > "$out/index-tree.txt" &&
git status --short > "$out/status.txt" &&
dotnet --info > "$out/dotnet.txt" &&
TRIAD_4D4A_DIR="$out" dotnet test tests/TernaryVm.Tests -c Release \
  --filter FullyQualifiedName~ExpandedVmManagedStringArrayCrossover &&
python3 -B scripts/check_snapshot_crossover.py "$out"
```

Check for unstaged/untracked source. Optional `--control` takes the original
D3 work.csv and compares the 240 overlapping work rows, including hashes
and all counters. Preserve raw samples and drift warnings.


## Observed results (December 22, 2026)

The supplied reports passed the D4A checker: 480 work rows, 2,464 timing
rows and 56 paired summaries. Regeneration reproduced summary.csv byte
for byte. The optional D3 control also matched all 240 overlapping rows,
including hashes and protected-work counters.

| Writers | COW faster | Comparisons |
| --- | ---: | ---: |
| 0 | 8 | 8 |
| 1 | 16 | 16 |
| 2 | 8 | 8 |
| 3 | 12 | 16 |
| 4 | 0 | 8 |

COW won 679 of 896 measured pairs. Median paired ratios ranged from
0.682253 to 1.124204. Four comparisons exceeded the 10% drift threshold;
all samples are retained. For three writers, mean paired ratios across
four lifetime configurations were 0.988451, 0.900199, 1.013387 and
0.957608 at populations 1, 182, 363 and 725 respectively. This is not a
monotonic timing trend and does not justify a density-only threshold.

At capacity 725, batch four, conservative cleanup, protected reads for
three writers were 12585/9720, 20920/17156, 29246/24577 and 46003/39514
(eager/identity in increasing population order). All four favor COW in
protected reads even though host timing can favor eager copying.

Host timings are not native ternary cycle estimates. Timing covers only
725-slot arrays, contiguous populations and a live source. No compiler
policy is changed. D4B should isolate early source reclamation and repeated
writes, distinguishing distinct writers from actual backing detachments.

Report SHA-256 fingerprints (original report names):

- `work.csv`: `c24daea6dec3b6df7e0dce6addc15f1ad6c42e670752ad047a149051490b7c82`
- `timing.csv`: `502263e4b3b93e9c60ee7ad753263ab5711c4e9fa5eeca52c2b79c9381a1ead7`
- `summary.csv`: `898932025e6796f9572355747bd67de6edc696874eee99725227ed8923a855aa`
