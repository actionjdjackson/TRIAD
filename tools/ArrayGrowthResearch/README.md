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
