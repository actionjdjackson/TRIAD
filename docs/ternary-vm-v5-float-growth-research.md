# C4H-D — paired float-array growth pilot and timing protocol

Status: experiment implementation, not measured results. The author verified
C4H-C on macOS ARM64: 1,662 tests, 1,661 passed, one existing skip, no failures;
the specific float, adaptive and expanded suites passed 79, 27 and 265 tests
respectively (overlapping subsets). The historical C4G integer evidence is
unchanged.

## Hypotheses registered before measuring

1. At a matched growth factor and sufficient memory, fused HPUSHADAPT should
   retain the same capacities, live-element relocation count and nonzero
   payload-copy count as the old HRESERVE + bounded-push source path, while
   reducing guest steps. Strict float validation has a host cost, so the
   integer timing reduction is not an assumed result for either F27 format.
2. The same word-based allocator should have the same placement/preflight
   behavior for the two supported float formats when execution geometry is
   matched. Source code size, stack usage, and different lifetimes may still
   affect resource budgets. An all-zero float payload is a raw zero sentinel;
   explicit append still needs a frame. Sparse/nonzero distributions can
   affect relocation demand, even under identical length/capacity sequences.
3. Adaptive fallback may complete a different subset of pressure cases
   than a fixed policy; there is no claim of universal superiority. The
   original fixed-factor path can publish reserve before a failing append;
   do not assert failure-state equivalence to the fused transaction.

## Matrix

Separate runner modes `float-adaptive-pilot` (profiles only) and
`float-adaptive-timing` (repeat the same profiles, plus timing). The workload
has two arrays and 726 append rounds. Both data values are exact nonintegral
ternary fractions, +1/3 and −2/3; the typed comparisons happen after all
growth, checking every cell, not just the last appended value or a total sum.
The source returns an independently specified integer checksum weighted by
position, or a different error result for a mismatch. The two F27 source
aliases compile with their exact formats.

| Workload | A | B |
|---|---|---|
| Dense | +1/3 | −2/3 |
| Mixed | +1/3 | 0 |
| Zero | 0 | 0 |
| Sparse | +1/3 every 243 indices, beginning 0 | −2/3 every 243 indices, beginning 121 |

Run both formats (float and floatp), both static reclamation settings, four
matched (logical heap pages, stack-plus-heap working frames) budgets
(2,3), (3,4), (4,5), (16,16), and eight policies: adaptive 3→2→1.5,
fused fixed 3×/2×/1.5×, fused direct 3→1.5, original fixed
3×/2×/1.5×. This is 2 × 4 × 2 × 4 × 8 = **512 profiles**, including
128 generously provisioned controls that must halt. These are four selected
budget pairs, not a full cross-product or a minimum-budget sweep. All other
resource outcomes are recorded; predictions are not success requirements.
The fixed factor filters are host-only and reuse the actual fused path;
the original fixed factor modes compile the actual reserve/push sequence.
The padded image controls working frames and the stack limit controls
logical pages; neither is a performance metric.

Each source is archived. Run the independent TIR reference once per compiler
mode with sufficient resources, compare the expected integer result, and
compile each image once per source/policy/reclamation setting. Every profile
must halt with the expected result or trap with MemoryLimitExceeded.
Check exact budgets, page accounting, allocator invariants and original/fused
counter reconciliation. With reclamation off, inspect all four retained
literal/array headers, capacities, raw canonical nonzero payload encodings
and zero sentinels. Reclamation may release/reuse identities, so those cases
instead rely on the guest's exhaustive typed value checks and allocator
invariants.

The guest verification loop is included in the step and timing measurements.
This benchmark deliberately includes float value validation and typed loads,
not float-heavy arithmetic applications. It cannot measure a general floating
point compute speedup, physical processor cycles, area or energy.

## Timing and evidence boundaries

First run the pilot and audit the complete archive. Only then run timing in
a new directory, on a clean checkout with the same runner. Time only Run()
in a fresh machine with optional heap diagnostics disabled; compile, build
padded images, construct each VM, and validate results outside the timed
interval. For each group of formats/workloads/reclamation/budgets, rotate
policy order across groups, interleave the successful policies per trial,
and alternate traversal direction. Two warmups per successful case precede
seven recorded trials. All samples are retained. Require result, steps,
final frame counts, live heap words/count, and retained payloads to agree
with the profile. Float instruction work counters still follow the existing
VM contract. Timing covers successful executions only; no failure-latency
claim.

`attempts.jsonl` includes each profile and diagnostics; `timing.jsonl` exists
only in timing mode. `manifest.json` states the actual mode, matrix, revision,
runtime, OS, architecture and timing settings. `complete.json` is written
only after all required cases finish. The Python audit checks exact matrix,
checksums, counters, outcome pairs, complete markers, timing trials and
medians; the optional `--pilot` check requires repeated profile rows and
source text to match the earlier pilot. It records disagreement in completion
between the matched factor policies rather than silently dropping the
disagreements. Within matched successful pairs it requires equal relocated
element and nonzero-copy counts and computes guest step reductions and, for
timing runs, sums of per-case medians and median paired speedups separately
for each format and factor. The audit is not a VM execution or benchmark.

Use a verified clean commit, fresh directories, and retain raw logs. Record
host thermal/power/load context separately. Subsequent larger experiments
should vary lengths, distributions, resource budgets and host/runtime before
generalizing. Do not compare whole-workload float timing directly with the
different C4G integer source workloads.

## Reproduction

From the repository root, after the runner build and tests pass:

```sh
dotnet run --project tools/ArrayGrowthResearch -c Release -- \
  float-adaptive-pilot "$HOME/Downloads/TRIAD-C4H-D-pilot" "$(git rev-parse HEAD)"
python3 -B scripts/check_c4h_float_evidence.py \
  "$HOME/Downloads/TRIAD-C4H-D-pilot" > "$HOME/Downloads/TRIAD-C4H-D-pilot/summary.json"
```

When pilot evidence is verified, execute the same matrix with fresh
`float-adaptive-timing` output and use the optional pilot comparison.

```sh
dotnet run --project tools/ArrayGrowthResearch -c Release -- \
  float-adaptive-timing "$HOME/Downloads/TRIAD-C4H-D-timing" "$(git rev-parse HEAD)"
python3 -B scripts/check_c4h_float_evidence.py \
  "$HOME/Downloads/TRIAD-C4H-D-timing" --pilot "$HOME/Downloads/TRIAD-C4H-D-pilot" \
  > "$HOME/Downloads/TRIAD-C4H-D-timing/summary.json"
```
