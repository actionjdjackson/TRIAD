# C4J-D7C-2B-2E — measured managed string-array pressure results

## Provenance and acceptance

The pilot and standard modes were executed by the author on Arm64 macOS
26.4.1 with .NET 10.0.15 and 14 reported logical processors on 2026-12-21.
Both archives reported HEAD `d8bce148ebab91526d4019814de558219770a404`,
32 staged modified and 31 staged added files, with identical tracked
source diffs and no reported untracked files. This is not a clean-HEAD
result. Preserve the private archives; they include the tested source
diff but are not embedded in this documentation patch.

| Private evidence archive | SHA-256 |
| --- | --- |
| TRIAD-string-bulk-pressure-pilot-20261221-174128.zip | `2eb0449ca1bf942b3413d1963dce035de7ffa463f601107292ba315a1ed4cd03` |
| TRIAD-string-bulk-pressure-standard-20261221-174550.zip | `95daabdba5abc654f7d838790f18a7fd981d5c8f5b79e9d9fe5b44cd9203fae0` |

Identical `source.diff` SHA-256:
`08a3c5f6f05ba44dcc140f6b64588fb6e58dce6885c75b1e855afcea65027d28`.

Both ZIP integrity checks passed. The independent Python audit was
rerun on fresh extracted experiment copies, reproducing both saved
summaries exactly. The pilot's 16 unrestricted control records and
176 probe records (including metrics, program hashes, stop state and
register snapshots) are exactly equal to their corresponding standard
records. Report 696 distinct standard probes, not 872 independent
probes. Each pressure probe compares profiled and unprofiled execution,
including successful teardown or the retained state of an expected
MemoryLimitExceeded trap. The audit does not itself rerun the VM.

| Matrix | Controls | Groups | Probe records | Halted | MemoryLimitExceeded |
| --- | ---: | ---: | ---: | ---: | ---: |
| Pilot | 16 | 2 | 176 | 108 | 68 |
| Standard | 64 | 8 | 696 | 432 | 264 |

All 64 standard roomy probes halt and reproduce the unrestricted
controls. Standard also includes 288 logical-only probes, 280
physical-only probes and 64 combined probes. All failed pressure cases
reported the expected memory-limit trap, not an unexpected stop.
Profiled/unprofiled recorded outcomes matched in every probe. No
success-then-failure holes were observed in the sampled single-axis
grids; this is not a proof of monotonicity outside these grids.

## Matched comparisons

Pair the copy and atomic variant at the same policy, workload,
pattern, size and budget. The following counts exclude roomy controls.

| Axis | Pairs | Both halt | Atomic only | Copy only | Both trap |
| --- | ---: | ---: | ---: | ---: | ---: |
| Logical | 144 | 44 | 12 | 56 | 32 |
| Physical | 140 | 68 | 8 | 32 | 32 |
| Combined | 32 | 4 | 12 | 16 | 0 |
| Total | 316 | 116 | 32 | 104 | 64 |

This aggregate is a descriptive count over control-derived, unequal
grids, not a population success probability or a weighting-independent
ranking. Workload stratification reverses the apparent preference:

| Workload | Axis | Probes per variant | Copy halted | Atomic halted |
| --- | --- | ---: | ---: | ---: |
| Self-cycle | Logical | 56 | 28 | 40 |
| Self-cycle | Physical | 56 | 32 | 40 |
| Self-cycle | Combined | 16 | 4 | 16 |
| Accumulate | Logical | 88 | 72 | 16 |
| Accumulate | Physical | 84 | 68 | 36 |
| Accumulate | Combined | 16 | 16 | 0 |

Self-cycle: atomic 96/128 versus copy 64/128. Accumulate: atomic
52/188 versus copy 156/188. All 16 atomic self-cycle combined probes
halt; all 16 atomic accumulate combined probes trap. The copy variant
halts in all 16 accumulate combined probes. Neither implementation
dominates the other across the sampled workloads.

## Growth-factor comparisons

Lowest tested logical pages / physical working frames yielding a halt
are shown below. A dash means no successful tested logical budget,
not that the policy cannot succeed at any logical budget. Each page
contains 729 words; working frames exclude padded image frames.

| Workload | Pattern | Size | Copy (all factors) | Atomic 1.5x | Atomic 2x | Atomic 3x | Atomic adaptive |
| --- | --- | ---: | --- | --- | --- | --- | --- |
| Self-cycle | mixed | 64 | 2 / 3 | 2 / 3 | 2 / 3 | 2 / 3 | 2 / 3 |
| Self-cycle | sparse | 64 | 2 / 2 | 1 / 2 | 1 / 2 | 1 / 2 | 1 / 2 |
| Self-cycle | mixed | 243 | 6 / 7 | 5 / 6 | 5 / 6 | 5 / 6 | 5 / 6 |
| Self-cycle | sparse | 243 | 4 / 5 | 3 / 4 | 3 / 4 | 3 / 4 | 3 / 4 |
| Accumulate | mixed | 64 | 6 / 7 | 7 / 8 | 8 / 9 | 8 / 9 | 8 / 9 |
| Accumulate | sparse | 64 | 6 / 7 | 7 / 8 | 8 / 9 | 8 / 9 | 8 / 9 |
| Accumulate | mixed | 243 | 23 / 24 | 26 / 27 | - / 27 | - / 27 | - / 27 |
| Accumulate | sparse | 243 | 21 / 22 | 24 / 24 | - / 24 | - / 23 | - / 23 |

All four atomic policies halt in 24/32 constrained self-cycle probes.
For accumulate, 1.5x halts in 20/47, 2x in 10/47, and 3x/adaptive in
11/47 each. Although 1.5x has the best aggregate accumulate count,
3x/adaptive succeeds with one fewer physical working frame in the
size-243 sparse accumulate case. This is a concrete counterexample
to always selecting 1.5x under pressure.

Adaptive versus 1.5x across the standard matrix: eight logical-only
and two physical-only probes halt only under 1.5x; one physical-only
probe halts only under adaptive. Adaptive versus 2x: one physical-only
probe halts only under adaptive. Adaptive versus 3x: every matched
completion outcome agrees. These are outcomes, not claims that
candidate choices or complete heap layouts were identical.

## Candidate-level and later-operation evidence

Across the 696 standard probe records (including roomy controls),
the instrumented bulk path reports 1,260 candidate attempts, 14
logical rejections, zero physical rejections, and two successful
fallback relocations. The accounting identity yields 1,246 committed
bulk relocations. Each fallback is a committed relocation after one
earlier distinct candidate rejection; both eventual programs trap.

| Workload | Pattern | Size | Logical pages | Fallback relocations | Terminal outcome |
| --- | --- | ---: | ---: | ---: | --- |
| Self-cycle | mixed | 64 | 1 | 1 | MemoryLimitExceeded |
| Self-cycle | sparse | 243 | 2 | 1 | MemoryLimitExceeded |

Neither fallback demonstrates a rescued complete program. In the 36
trapped adaptive/atomic accumulate probes, all 20 bulk pushes completed
in every case; 30 also completed the full bulk pop, while six did not.
The eight trapped adaptive/atomic self-cycle probes comprise six with
one completed bulk push and pop and two with neither completed.
In particular a completed bulk pop is not equivalent to success of the
source-level program, which still includes subsequent work.

Zero physical *candidate* rejections does not imply absent physical
pressure; 104 physical-only probes trap. The counters exclude later
allocations, other services, spare-capacity operations and failures
outside the bulk relocation callback. The present evidence establishes
a mismatch between immediate candidate feasibility and end-to-end
feasibility, not the exact allocation responsible for every trap.
Logical live-word peaks are not heap arena high-water or available
contiguous extents; a peak-derived rounded budget is not an allocator
feasibility guarantee. The missing logical successes in large
accumulate cases must not be reported as exact minimum budgets.

## Research handoff (proposal, not an implemented policy)

The next design decision is whether to evolve selection with
transaction-local resource costs, post-mutation memory headroom,
workload/call-site hints, or a combination. Distinguish temporary
staging, persistent spare capacity, page-rounded residency, logical
fragmentation, and costs of subsequent suffix/parent allocations.
First attribute failures to the actual service/phase (including after
a successful pop) and compare matched allocation snapshots or a
deterministic replay. A larger immediately feasible candidate may
reserve too much headroom for subsequent operations; a smaller
candidate may increase relocations. These are hypotheses to test.

Keep correctness and atomicity invariant; do not replace proven
candidate preflight or expand the ABI without separate design
approval. A capacity heuristic cannot know arbitrary future programs.
If proposing compiler-supplied hints, define soundness, conservative
fallback and separate hint-enabled/disabled baselines; avoid using
knowledge of the benchmark's future operations as an oracle.
Preserve the current fixed factors, adaptive fallback and copy path
as baselines. Pre-register held-out batch sizes, operation mixes and
pressure budgets before tuning. Require program-result and teardown
agreement, candidate reconciliation and no unexpected traps before
interpreting performance. Retain negative cases and distinguish
VM-observed memory behavior from native hardware or host timing.

This checkpoint is documentation only. It neither changes the
existing policy nor claims novelty, general optimality or native
ternary hardware performance.
