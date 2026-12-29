# Expanded v5 integer-array growth: C4G research results

**C4G-E evidence consolidation — December 19, 2026.** Source snapshot:
`9f56c4a1b0c465905cd09d53a88877f9dc56c4e0` (C4G-D verified archive).
This report covers the opt-in integer-array transaction, not the default
compiler or a physical ternary processor. It preserves the earlier Phase 4E
baseline separately. See the [transaction contract](ternary-vm-v5-adaptive-push.md)
and [protected array representation](ternary-vm-v5-protected-arrays.md).

## Findings at a glance

![Completion counts and matched fused-versus-original reductions](research-figures/c4g-integer-array-results.svg)

- **Instruction fusion:** for 434 matched successful fixed-factor pairs,
  the fused transaction performs 31.61% fewer guest instructions in aggregate
  and takes 30.42% less aggregate host execution time (sums of per-case
  medians). All 434 have a lower fused median; median paired speedup is 1.447×.
- **Adaptive selection:** 203/360 selected resource configurations finish
  with 3→2→1.5 fallback, versus 202/360 with fixed 2×. These policies succeed
  on substantially different configurations. No universally best policy
  or monotonic success threshold was established.
- **Reclamation:** freeing proven-dead allocations may change first-fit
  placement and contiguity, not merely the total free space. Both positive
  and negative completion changes were measured.

## Protocol and provenance

A profile is a deterministic guest execution with optional allocator counters;
a timing sample is a separate fresh-machine, unprofiled Run-only execution
after compilation, image construction and machine initialization. Every
profile must halt with its expected checksum or trap with MemoryLimitExceeded.
The latter is an intentional experimental outcome, not a regression-test
failure. Heap invariants and accounting are checked by the runner.

A 27-trit word, 729 words per page, 729 physical frames, padded program image,
controlled stack-plus-heap working-frame budget and independently constrained
logical heap are used. The padded image excludes the varied working-frame
budget. The expanded workloads cover equal, three-array, asymmetric, mixed
zero/nonzero, and phased array lifetimes at 243, 486, 726, and 972 rounds.
For each workload and length, cross two reclamation settings with three logical
page budgets and three working-frame budgets (360 configurations). C4G-A
is a smaller pilot. Candidate restrictions for fixed and direct policies
are host-only controls applied to the same fused operation; they are not guest
compiler modes or new public semantics.

| Stage | Profiled cases | Halts | Controlled memory traps |
|---|---:|---:|---:|
| A — pilot | 180 | 26 | 154 |
| B — expanded | 1,800 | 826 | 974 |
| C — fused vs original fixed | 2,880 | 1,260 | 1,620 |
| D — repeat + unprofiled timing | 2,880 | 1,260 | 1,620 |

D logs 1,260 timing series of seven trials, for 8,820 recorded timing samples.
The runner also specifies two unrecorded warmups per successful case (2,520
runs). Thus A–D log 7,740 deterministic cases and 8,820 measured timing
executions, plus 2,520 inferred warmups: 19,080 executions including repetition
and warmups. These are not 19,080 unique programs or independent observations.

| Archive | Recorded source revision |
|---|---|
| TRIAD-C4G-A-pilot.zip | `96cb05a01802b7a427df4d7f11d226be1d158ee8` |
| TRIAD-C4G-B-expanded.zip | `4d8837524cdbd54d7b9586fc991f37df883f9228` |
| TRIAD-C4G-C-comparison.zip | `9540a3d015f62f7a28c784fb568e28d1d614bdae` |
| TRIAD-C4G-D-timing.zip | `4944550d9e7526d7896e00df3071edecf7264403` |

These are the revision strings supplied to the runners, not an independent
attestation of clean source. The final D source archive is the snapshot
identified above. Its experiment code contains the timing harness. The
main D manifest retains the C mode/method text ("adaptive-legacy", "no timing");
the separate timing manifest, timing records, and runner establish the
additional experiment. Do not overwrite or retroactively edit raw manifests.

The [machine-readable summary](research-data/c4g-summary.json) records
SHA-256 of each exact ZIP, reported revisions, and derived results. The raw ZIPs
are retained externally by the author; this patch does not import them into Git.

## A/B: policy selection under pressure

Both pre-registered C4C predictions reproduce in the pilot and in the expanded
matrix with reclamation enabled:

| Workload | Rounds | Logical heap pages | Working frames | Successful fused policy |
|---|---:|---:|---:|---|
| Equal, two arrays | 726 | 3 | 4 | Adaptive 3→2→1.5 |
| Three arrays | 726 | 4 | 5 | Direct 3→1.5 |

In each of these configurations the other four policies trap. Adaptive
chooses the first feasible candidate *now*, not the best future sequence.

| Fused policy | Successful cases | Controlled traps |
|---|---:|---:|
| Adaptive 3→2→1.5 | 203 | 157 |
| Fixed 3× | 141 | 219 |
| Fixed 2× | 202 | 158 |
| Fixed 1.5× | 91 | 269 |
| Direct 3→1.5 | 189 | 171 |

Adaptive and fixed doubling both succeed in 150 cases, adaptive alone in 53,
doubling alone in 52, and neither in 105. A retrospective oracle selecting any
of the five policies would complete 259/360; this oracle is not an implementable
online selection policy. Across all 1,800 B cases, candidate rejections total
1,892: 1,582 logical, 298 staging-frame and 12 post-detach append-frame.
The counts are rejected candidates, not distinct failed executions.

Reclamation-off versus reclamation-on across 900 paired cases: both succeed
393, only off succeeds 11, only on succeeds 29, neither succeeds 467.
The final counts are 404 off and 422 on. Reclamation is not guaranteed to
improve a contiguous first-fit heap's future placement even when it lowers
live memory. Do not choose a default solely from these pressure-selected cases.

The preceding C4F-D3C source test demonstrated the mechanism on a single
729-word logical heap: an array of length/capacity 250 plus its three header
words occupied an extent at offset 253. Reclaiming the preceding 253-word
literal increased free space from 223 to 476 words, but the largest contiguous
gap was only 253 words. No 1.5× or larger destination could fit while the
old extent remained live. Both reclamation settings trapped; all three rejected
candidates were logical, not physical. These diagnostics motivate separately
reviewed compaction or compiler ownership-transfer research, not an immediate
change to the allocator.

## C/D: isolate fused operation cost

Compare only identical growth factors, workload, length, reclamation setting
and logical/physical budgets. There are 1,080 such fixed-policy outcome pairs.
All agree on halt versus memory-limit trap. Among 434 pairs where both
halt, checksums and live-element relocation counts also agree. These are the
denominators for the following step and timing comparisons.

| Factor | Matched successful pairs | Median per-pair step reduction | Median paired host speedup |
|---|---:|---:|---:|
| 3× | 141 | 29.47% | 1.382× |
| 2× | 202 | 34.54% | 1.497× |
| 1.5× | 91 | 34.78% | 1.477× |

Aggregate guest steps fall from 70,467,404 to 48,194,163 (22,273,241 fewer,
31.61%). Across all 1,080 matched fixed-policy configurations, including
traps, median code-word reduction is 43.18%; restricting to the 434 successful
pairs gives 39.31%. These are configuration-weighted code-size statistics: the
same executable may occur at multiple budgets.

D uses .NET 10.0.15 on macOS 26.4.1 Arm64. Every recorded timing series has
seven positive samples; all medians and step counts reconcile with the
baseline profile. The runner checks the final checksum, halt, step count
and allocator invariants after each timed run. Comparing the per-case
medians, the original aggregate is 11,548.2628 ms versus 8,035.7164 ms
fused (30.42% less), a ratio of 1.437×. The median of the individual
original/fused ratios is 1.447×; these are different statistics.

C/D demonstrates the benefit of the fused transaction at matched growth
factors. It does not show that adaptive candidate selection itself makes
programs 30% faster than a fixed factor, or that the same magnitude applies
to unrelated workloads.

## Limits and threats to validity

- The workload and resource grid deliberately emphasize memory pressure; it
  is not a sample of real application prevalence.
- Timing covers successful cases only; both failed and successful cases
  inform outcome equivalence. No latency result for failed executions.
- Timing samples are grouped per policy/configuration even though policy
  order rotates between configurations. JIT, GC, thermal/load state and
  ordering could influence timings. Median within-series range divided by
  median is 18.01%; this is spread, not a confidence interval or drift test.
  Replicate on other hosts, vary order and increase trials before stronger claims.
- The VM instruction metric counts bulk heap services as individual guest
  instructions; internal probing, metadata and copying still cost work.
  Identical relocation counts do not establish identical internal work.
- Counter reconciliations are archive checks, not a proof of VM correctness.
  The successful C4F-D3C regression reported by the author was 1,632 passes,
  zero failures and one skip (25/25 adaptive, 239/239 ExpandedVm).
  This documentation patch does not claim a new .NET regression run.
- None of the above measures native ternary hardware latency, energy, area,
  or performance relative to a physical binary processor.

## Reproduce the archive analysis

Run from the repository root, with the exact four evidence ZIPs in Downloads:

```sh
python3 -B scripts/check_c4g_evidence.py \
  "$HOME/Downloads/TRIAD-C4G-A-pilot.zip" \
  "$HOME/Downloads/TRIAD-C4G-B-expanded.zip" \
  "$HOME/Downloads/TRIAD-C4G-C-comparison.zip" \
  "$HOME/Downloads/TRIAD-C4G-D-timing.zip" \
  --figure /tmp/c4g-results.svg > /tmp/c4g-summary.json
diff -u docs/research-data/c4g-summary.json /tmp/c4g-summary.json
diff -u docs/research-figures/c4g-integer-array-results.svg /tmp/c4g-results.svg
```

The audit independently enumerates the full expected matrices, recomputes
checksums from workload parameters, verifies complete markers, frame and
counter accounting, compares repeated deterministic rows across stages,
reconciles timing keys, samples and medians, and computes the matched
statistics. It executes no VM instructions. Archive hashes identify the
original inputs; a fresh timing replication will naturally produce different
hashes and timings.

For a new run, check out the appropriate source revision in a separate
worktree and use .NET 10. The final D snapshot supports
`adaptive-pilot`, `adaptive-expanded`, `adaptive-legacy`, and
`adaptive-timing` runner modes; preserve the original experiment archives.

```sh
dotnet run --project tools/ArrayGrowthResearch -c Release -- \
  adaptive-timing "$HOME/Downloads/TRIAD-C4G-D-replication" "$(git rev-parse HEAD)"
```

Use a fresh output directory. The archive audit is pinned to the historical
manifest revisions; a replication needs a separately recorded comparison
rather than replacing the historical inputs.

## Next milestone: typed arrays (proposed scope)

The integer transaction's placement and page preflight are concerned with
word counts, not integer arithmetic. A single-word floating-point element
or character could reuse much of that mechanism, but the current
`mem.push.adaptive` verifier and heap service only accept integer widths
1–27. Expanded v5 also rejects float/text operations through its limited
target gate. Earlier source/TIR or legacy VM support is not expanded v5 support.

Start with the existing default `tf<18,9>` single-word format, using the
reserved tag namespace in the [protected-array contract](ternary-vm-v5-protected-arrays.md).
Preserve the signed tag’s meaning (positive growable / negative fixed);
the integer width check must not be applied to packed float bits. Reuse the
established float encoding and validation, including zero, nonfinite values,
rounding and checked conversion. No new tag assignment or encoding is made
in C4G-E. Verify scalar lowering/execution before enabling float-array
allocation, loads/stores, copy, reserve, push/pop and adaptive transactions.
Confirm both available formats and unsupported-format diagnostics rather
than treating every proposed alias as implemented.

Characters should follow after their scalar representation and validated
single-word layout are agreed. String arrays require ownership of managed
references, not simply treating a text handle as an integer. Struct arrays
require a reviewed fixed-stride layout or indirection and, for fields
containing references, lifetime-aware copy and destruction. Array-of-struct
support also requires source and TIR validation. Preserve source value-copy
semantics and TIR aliases, stale-handle rejection, atomic failed push, and
page ownership invariants across all stages.

A hypothesis for each new type: at matched growth factors, the fused
single-word transaction should reduce guest steps without changing results
or growth feasibility. This is a hypothesis, not a measured transfer of
the integer results. Repeat matched pressure and timing tests for each type;
measure relocated words, not just elements, when introducing multiword
elements. Keep typed work opt-in until its tests and contracts are verified.

The next implementation checkpoint is [C4H-A scalar floating point](ternary-vm-v5-scalar-floats.md);
it does not change these archived integer-array results.
