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
