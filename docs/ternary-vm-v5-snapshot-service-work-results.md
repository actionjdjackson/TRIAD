# D7E-4D3-R — Observed snapshot service work

Companion to [D7E-4D3 methodology](ternary-vm-v5-snapshot-service-work.md).

## Verification (2026-12-22)

The supplied reports contain 360 unique work configurations, 1,056 timing
samples (288 warmups), and 24 paired summaries. Independent CSV checks
reproduced the expected result, peak logical occupancy, cumulative allocation
and release volume, construction counts, guest steps, copy/snapshot/detach
counts, allocation/release counts, payload and header writes, and dense scan
counts. Timing samples match work-row image hashes, results and guest steps.
All 24 paired medians, individual medians, allocation medians, drift values
and faster-round counts were independently reconstructed. No drift warning
was triggered. These checks do not constitute a fresh VM execution or a
comparison against the original D2 control report.

## Host execution time

725-slot arrays; four snapshots. Each row summarizes four combinations of
batch size (1 or 4) and last-use cleanup (off or on). Reduction is one minus
median paired identity/eager time ratio, expressed as a percentage. The mean
is an unweighted mean of the four workload-level reductions.

| Density | Writers | Min reduction | Mean reduction | Max reduction |
| --- | ---: | ---: | ---: | ---: |
| Dense | 0 | 22.05% | 24.89% | 27.78% |
| Dense | 2 | 7.55% | 9.63% | 10.36% |
| Dense | 4 | -2.16% | -0.61% | 2.14% |
| Sparse | 0 | 34.66% | 36.27% | 37.90% |
| Sparse | 2 | 10.86% | 13.97% | 15.52% |
| Sparse | 4 | -10.47% | -5.91% | -1.76% |

Identity wins 17 of 24 workload-level comparisons and 277 of 384 measured
paired rounds. The strongest observed reduction corresponds to about 1.61x
host speedup. These are host VM measurements, not native ternary cycle counts.
Paired rounds are repeated observations, not independent workload samples.

## Protected reads

725 slots, batch four, last-use cleanup off. Reads sum count, header,
payload, copy-scan and release-scan reads under the D3 observer definition.

| Density | Writers | Eager | Identity |
| --- | ---: | ---: | ---: |
| Dense | 0 | 45949 | 13351 |
| Dense | 2 | 45985 | 30793 |
| Dense | 4 | 46021 | 48235 |
| Sparse | 0 | 12540 | 968 |
| Sparse | 2 | 12570 | 6796 |
| Sparse | 4 | 12600 | 12644 |

The sparse zero-writer case reduces observed reads by 92.28%. The dense
zero-writer case reduces them by 70.94%. At four writers, identity incurs
more observed reads in both selected workloads. These counters measure
covered protected word accesses, not all host operations or native cycles.

## Implications and limitations

Sharing is advantageous for the tested read-mostly snapshots. Eager copying
remains a candidate for mutation-heavy workloads. No default, ABI, selector,
or representation change is justified by this experiment alone. The source
remains live in these workloads; early source death, intermediate densities,
repeated writes, and constrained memory require separate experiments.
Allocation failure timing must be treated as observable unless the language
specification explicitly permits a difference.

## Input fingerprints

SHA-256 of the supplied CSV bytes (original local run metadata not supplied):

- `summary.csv`: `b9297c5f90414d368ae881bb48621475f9806615a65ee5fd282afe132ecb121a`
- `timing.csv`: `f6dd1beda7a5369a4548e730d1fa339e0e0ef6fd88b4711563204a790183045b`
- `work.csv`: `b34f3de6ee122a8c37451949cd68ebd9658a5b7ec141ff933c16eb7657fb38c8`
