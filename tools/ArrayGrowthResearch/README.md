# C3B interleaved frame pressure

Hypothesis before measurement — tripling should reduce cumulative relocation
work, but concurrent growth can change the minimum frame ranking through
placement, shared pages and simultaneous source/destination residency.

Run the Release build with arguments `interleaved FRESH_DIRECTORY REVISION`.
Like C3A, count stack plus heap frames, excluding the padded image. Sweep
every budget from zero to first success. Compare with a fresh unpadded control.
No timings or default policy selection. These tests measure physical pressure,
not contiguous logical exhaustion. A smaller request need not save frames.

Each round appends i+1 to A. B gets 2*(i+1) every round (equal), every third
round starting at zero (asymmetric), or zero every round (mixed). Triple-array
runs add C with 3*(i+1). Phased runs replace B every ceil(n/3) rounds, keeping
A throughout. Static reclamation is off, so old B arrays and empty literal
handles remain live. Target counts rounds, not aggregate appends.

attempts.jsonl includes controls, traps and first successes. Lengths and
capacities follow declaration order, excluding literal handles. Missing
copies have zero entries. LiveCount includes literals and partial initialization.
A failed payload store may follow a committed reserve. PeakWorkingFrames
subtracts image frames from the absolute peak. Only complete.json indicates
a finished sweep. The previous pilot, standard and pressure schemas are unchanged.

# C3C logical heap pressure

Hypothesis before VM measurement — first-fit placement and the requirement
to stage a new extent while the source remains live will sometimes make
a reserve fail despite enough aggregate free words. The C3B trace model
predicts 82 fragmented and 8 total-space failures one page below threshold.

Run with arguments `logical FRESH_DIRECTORY REVISION`. Reuse C3B's 90
programs, policies, static reclamation setting and payload checks. Each
program runs with the default layout, one page below the predicted minimum,
and at the predicted minimum. Only StackLimit moves. The stack base, guard
width, image and physical frame supply stay fixed. Check free frame headroom
against even a fully resident constrained heap. No timing measurements.

Replay the allocation order with the VM logical allocator in a separate
arena. Take the highest exclusive end ever allocated, including staging.
First fit chooses the same addresses until the first extent that cannot fit:
truncating the tail cannot introduce an earlier gap. Thus this high-water
mark is the exact word threshold for this trace. Recheck at that size and
one word below. Guest layouts are page aligned, so only the rounded threshold
and its page predecessor are measured by guest execution.

thresholds.csv reports replay word minima and guest page minima. The failing
request includes the three header words. FreeWords and LargestGap are replay
values before that request. Fragmentation means aggregate free space suffices
but no single gap fits. Shortage means even the aggregate is insufficient.
attempts.jsonl records the control and both probes per configuration. Check
the failed guest's handle, requested capacity, completed prefix, live words
and peak against replay. Only complete.json marks a completed run.

# C3D paired static reclamation

Hypothesis before measurement — releasing empty literals can alter placement
without freeing a physical frame. Loop-local arrays with a proven last use
should show a clearer reduction. Conservative loop-carried lifetimes may
remain live. Report regressions as well as savings.

Run with arguments `reclamation FRESH_DIRECTORY REVISION`. Recompile the
same validated TIR with expanded static reclamation off and on. Reuse all
90 C3B/C3C cases and add a separate 243-iteration loop-local positive control
per policy. Keep these three pairs separate when summarizing the matrix.

For each image run a default control and probe physical working frames at
the measured peak and one frame below via C3B padding. Separately bound
the logical heap using C3C's stack limit. Start at the rounded peak live
words including staging, grow the upper bound until success, then bisect.
First fit preserves the same execution prefix until a request fails.
Both adjacent logical budgets are executed, including zero if necessary.
A zero-page heap can reject the initial allocation. Traps must be memory
limits. No fragmentation attribution is inferred from the trap itself.

attempts.jsonl records every guest run. Successful probes must reproduce
their control's checksum, steps, live heap, relocation work and normalized
peaks. Pairs must agree on the expected checksum and relocation work.
Handle IDs can be reused, so C3D does not inspect released payloads.
thresholds.csv reports absolute values, one row per setting. Compare
MinimumFrames (stack plus heap) and MinimumPages (logical heap only)
separately. ImageFrames and Steps expose code costs. No timings.
Only complete.json marks a finished experiment.

# C4G adaptive integer-array pressure and timing

Run the Release project with `adaptive-pilot`, `adaptive-expanded`,
`adaptive-legacy`, or `adaptive-timing`, followed by a fresh output
directory and source revision. The first two compare host-only candidate
filters on the fused transaction. The latter two also compile original
fixed-factor reserve/push paths, matching logical pages and working frames.
Timing adds two warmups and seven measured unprofiled Run-only samples
per successful case. See the [C4G research report](../../docs/ternary-vm-v5-adaptive-results.md)
for the completed evidence, exact archive names, checksum audit,
manifest caveat and replication protocol.

# C4H-D paired float-array growth

Use the separate `float-adaptive-pilot` and `float-adaptive-timing` modes
with a fresh directory and clean Git revision. The [float-growth research
protocol](../../docs/ternary-vm-v5-float-growth-research.md) defines the 512
matched profiles, exact fractional/sentinel workloads, audit and
interleaved unprofiled timing. The C4G modes and evidence are unchanged.

# C4J-D7C-2B-2D paired managed string-array bulk mutation

See the [bulk source research protocol](../../docs/ternary-vm-v5-managed-string-array-bulk-research.md).
Run the private wrapper with `--mode pilot` first. It pairs the old
copy-based bulk lowering with the atomic bulk option under the same
fixed/adaptive policy. It preserves the previous research modes and
reports new parent creations, releases, cumulative initial/replacement
extent words, machine steps and observed peaks separately. Optional
standard and timing modes require independent fresh output directories.

# C4J-D7C-2B-2E managed string-array bulk pressure

See the [pressure protocol](../../docs/ternary-vm-v5-managed-string-array-bulk-pressure.md).
The same private wrapper accepts `--mode pressure-pilot` (size 64,
accumulation, both patterns) or `--mode pressure-standard` (sizes 64 and
243, both workloads and patterns). All policies and both source modes
share each group-derived budget. Probes separately constrain logical
pages and working frames using established unreachable HALT padding,
and include a combined probe and roomy control. The audit retains traps,
fallback counters, sampled-budget comparisons and possible nonmonotonic
holes. No global minimum, timing or hardware performance is inferred.
