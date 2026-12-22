# C4J-D7C-2B-2D — measured managed string-array bulk results

## Provenance and acceptance

The author executed the pilot, standard and timing modes on Arm64 macOS
26.4.1 with .NET 10.0.15 and 14 reported logical processors on
2026-12-21. The archived HEAD was
`d8bce148ebab91526d4019814de558219770a404`; the tested tree also
contained 32 staged modified and 26 staged added files. This is not
a clean-HEAD result. The identical tracked diff is archived in each
archive (SHA-256 below); no untracked paths were reported.

| Private evidence archive | SHA-256 |
| --- | --- |
| TRIAD-string-bulk-pilot-20261221-171630.zip | `f92cf958a9206edf8993390af028738e707d3c6e1205bce7cbe19dac5f4e7e97` |
| TRIAD-string-bulk-standard-20261221-172035.zip | `79279a58f1e86b7cf1f3cca483bc0c56fa9a05437d1c86a0f4a4be26cf642e16` |
| TRIAD-string-bulk-timing-20261221-172059.zip | `5f44564cf4aa2292cc0c62e0ee08b3b465e933520eeeac95d2a70779bb0fe402` |

Identical `source.diff` SHA-256: `36c2d524d74c1b12a5565e6ba438e18c2c23c32d4d6f15ed8ecf1185c8b6d6d2`.

All three archives passed ZIP integrity checks. The independent Python
audit was rerun on fresh extracted experiment copies; all three summaries
matched their saved originals. Pilot 16 pairs / 32 profiles; standard
48 pairs / 96 profiles; timing 16 pairs / 32 profiles / 160 measured
samples (2 warmups and 5 samples per configuration). All 32 size-eight
profile records (including source, TIR and encoded image hashes, steps,
actual and unprofiled results, and heap metrics) were exactly equal across
the three experiments. These are 48 distinct structural pairs, not 80
distinct pairs. Timing repeated only the size-eight matrix. All profiled
and unprofiled executions passed the expected result and heap teardown
checks. No benchmark archive is embedded in this documentation patch.

## Standard measurements

The standard matrix has 20 rounds and segment sizes 8, 64 and 243;
two workloads (self-cycle and accumulate), two patterns (mixed and sparse),
four policies and matched copy-based/atomic variants. The pre-registered
parent-allocation predictions held in every pair: 83 -> 43 (40 fewer,
48.19%) in self-cycle, 27 -> 6 (21 fewer, 77.78%) in accumulate. Each
self-cycle atomic variant grew once; accumulating variants relocated
8, 6 and 4 times for 1.5x, 2x and 3x/adaptive respectively.

All 48 pairs reduced guest steps and cumulative gross parent extent words.
Peak logical heap improved in 24 self-cycle pairs and regressed in all
24 accumulate pairs. Whole-address-space peak allocated frames improved
in 9, tied in 23, and regressed in 16 (worst +3 frames). This metric is
not heap-only and includes image, stack and observed staging.
Each self-cycle saved exactly 772 steps and 54 encoded image words;
each accumulate saved 464 steps and 69 image words. Relative step
savings decline because the validation/traversal work grows with size.
Here, gross parent words include initial parent extents plus new full
bulk replacement extents; they are not actual memory transfer counts.
Percentage savings below use (copy - atomic) / copy; negative is worse.

| Segment size | Workload | Steps saved (%) | Gross parent words saved (%) | Peak logical words saved (%) |
| ---: | --- | ---: | ---: | ---: |
| 8 | self-cycle | 2.05 to 2.11 | 52.94 to 53.63 | 16.37 to 28.57 |
| 8 | accumulate | 1.75 to 1.82 | 56.87 to 67.23 | -16.36 to -2.57 |
| 64 | self-cycle | 0.29 to 0.30 | 54.94 to 55.86 | 13.85 to 29.74 |
| 64 | accumulate | 0.24 to 0.25 | 57.34 to 67.43 | -18.95 to -3.92 |
| 243 | self-cycle | 0.08 to 0.08 | 55.23 to 56.19 | 13.47 to 29.93 |
| 243 | accumulate | 0.06 to 0.07 | 57.37 to 67.45 | -19.25 to -4.12 |

### Policy trade-off, accumulate / mixed / size 243

| Variant | Gross parent words | Peak logical heap words | Peak allocated frames | Bulk relocations |
| --- | ---: | ---: | ---: | ---: |
| Copy-based | 61344 | 16328 | 38 | 0 |
| 1.5x | 26150 | 17000 | 41 | 8 |
| 2x | 25563 | 19236 | 41 | 6 |
| 3x | 19966 | 18021 | 41 | 4 |
| Adaptive | 19966 | 18021 | 41 | 4 |

1.5x minimizes peak logical heap for accumulated batches across all
three tested sizes and both patterns; 3x and adaptive minimize
gross parent-word volume and relocation count. 2x has the highest peak
logical heap in these accumulation cases (phase-dependent growth). Relative
to 1.5x, adaptive trades a higher peak for fewer relocations. For
self-cycle, 1.5x and 2x select the same required 2x capacity (the
required length exceeds the geometric 1.5x candidate); 3x/adaptive
retain more spare space. Adaptive and triple had identical measured
allocation/growth behavior in this roomy matrix: no evidence of pressure
fallback or a universally optimal factor. The first-principles
candidate policy is resource-aware, not a performance predictor.

## Host timing (size eight only)

Matched median Run-only time and managed bytes allocated on the current
thread are computed from all five raw samples per variant in the timing
archive. No trial was dropped. Percentage is elapsed-time reduction,
not throughput speedup. The drift column marks a first-/last-two median
change >10% for either variant using the runner's definition (median of
two values is their mean).

| Workload | Pattern | Policy | Copy ms | Atomic ms | Time saved (%) | Managed bytes saved (%) | Drift |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| self-cycle | mixed | 1.5x | 14.7426 | 32.0740 | -117.56 | 5.62 | both |
| self-cycle | mixed | 2x | 9.2501 | 8.7680 | 5.21 | 5.62 | atomic |
| self-cycle | mixed | 3x | 7.7031 | 6.9470 | 9.82 | 5.62 | - |
| self-cycle | mixed | Adaptive | 7.3979 | 6.6925 | 9.54 | 5.62 | - |
| self-cycle | sparse | 1.5x | 5.7485 | 5.3891 | 6.25 | 3.31 | - |
| self-cycle | sparse | 2x | 5.6104 | 5.4907 | 2.13 | 3.29 | - |
| self-cycle | sparse | 3x | 5.8325 | 5.3870 | 7.64 | 3.31 | - |
| self-cycle | sparse | Adaptive | 5.7603 | 5.8030 | -0.74 | 3.24 | - |
| accumulate | mixed | 1.5x | 5.3525 | 4.5037 | 15.86 | 3.16 | - |
| accumulate | mixed | 2x | 5.3238 | 4.5459 | 14.61 | 3.12 | - |
| accumulate | mixed | 3x | 5.5536 | 4.7822 | 13.89 | 3.13 | - |
| accumulate | mixed | Adaptive | 5.4162 | 4.6016 | 15.04 | 3.13 | - |
| accumulate | sparse | 1.5x | 4.1022 | 3.8930 | 5.10 | 2.24 | - |
| accumulate | sparse | 2x | 4.0793 | 3.8658 | 5.23 | 2.26 | - |
| accumulate | sparse | 3x | 4.0234 | 3.7935 | 5.71 | 2.28 | - |
| accumulate | sparse | Adaptive | 3.9717 | 3.7827 | 4.76 | 2.28 | - |

14/16 median time comparisons favored atomic (2 did not). All 16
median managed-byte comparisons favored atomic (2.24-5.62% less).
All eight accumulate pairs had 4.76-15.86% lower median Run-only
time, with no drift flags. For self-cycle the strongest unflagged
reduction was 9.82%; sparse/adaptive was 0.74% slower. There were
three flagged variant series across two pairs. Mixed self-cycle
1.5x had copy median 14.7426 ms and atomic 32.0740 ms (117.56%
longer despite atomic winning four of five aligned trials); both
series changed by approximately -76% between the first and last halves.
Mixed self-cycle 2x atomic drifted -14.7%. These are retained negative
or unstable evidence, not excluded outliers; they warrant replication.
13 of 14 pairs without drift flags favored atomic, a descriptive subset
not a separate acceptance test. Five measured trials and two warmups,
one recorded timing run, and no size-64/243 timing data do not support
a definitive speedup estimate. Tiering was not explicitly configured
(manifest null); JIT/thermal/power effects cannot be separated here.
Host allocation counts are cumulative current-thread bytes, not peak
host storage. None of these measurements estimates native ternary
hardware cycles, energy, timing or area.

## Conclusion and next experiment

Verified source bulk mutation reduces managed parent churn independent
of the tested fixed/adaptive factor. The cost is workload-dependent
spare capacity and observed peak frame demand, especially for accumulated
batches. The copy path remains a valid comparison baseline, not a
generally inferior strategy under memory pressure. Before changing
adaptive candidate selection, execute a matched logical-page and
physical-working-frame pressure matrix, including traps as explicit
outcomes. Replicate host timing with longer warmups and larger segments
if host performance is a research question. No change to the source
or guest ABI is implied by these findings.
