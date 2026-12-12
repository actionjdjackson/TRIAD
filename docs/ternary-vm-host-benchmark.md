# Host performance measurements (Phase 3E.7C)

`ternaryvm benchmark <image.tvm> --warmup 2 --trials 5 --max-steps 30000000`
measures the synchronous C# simulator. The normal `run` command is unchanged.
The default mode is unprofiled; `--profile` measures only instrumented trials;
`--compare-profile` runs both modes, alternating their order on each round.
Warmups and trial counts are per mode (0..1000 warmups, 1..1000 trials).
Input is empty unless `--input <file>` is supplied; each run replays the same
text independently. No interactive input or terminal output is used.

## Measurement boundary

Each run constructs a fresh machine and input/output streams before measuring.
The timed interval includes the entire synchronous `Run` call, including its
existing per-step snapshots, guest output formatting and in-memory StringWriter
writes. It excludes compilation, parsing, machine construction, process startup,
terminal rendering, post-run profile extraction, final full RAM snapshot and
output materialization/comparison. Warmups run the same path and are discarded
from statistics. No forced garbage collection occurs. Allocation volume is the
current thread's `GC.GetAllocatedBytesForCurrentThread` delta, not peak resident
memory. GC collection deltas are process-wide; run in an otherwise idle process.
Setup and validation allocations outside the timed region can affect later GC.
Elapsed time includes GC pauses and scheduling noise. No clock-cycle or energy
inference about native ternary hardware follows from these host timings.

Each warmup and measured run must halt or exit with code zero. Trap, nonzero
exit and instruction limit are errors, not performance samples. Every run is
compared to the first for stop reason, exit code, PC, SP, steps, all registers,
ALU metrics, full logical RAM, heap diagnostics and exact output text. The CLI
emits the SHA-256 of UTF-8 output and output character count for cross-image
comparisons; those do not substitute for exact within-image comparison.

Reports go to stderr, including per-trial stopwatch ticks, milliseconds,
allocated bytes and GC counts, runtime/architecture/OS/GC mode, and per-mode
median time, nearest-rank P95, median allocation bytes and steps per second
(steps divided by median time). A zero median time has no throughput estimate.
Comparison mode also reports `(profiled median / plain median - 1) * 100` when
plain median is positive. Five trials are a smoke-test default, not sufficient
for a stable tail estimate. Use more trials for publishable measurements and
record CPU, .NET version, OS, build configuration and power/thermal conditions.

## Suggested experiment

Build Release once, then use `dotnet run --no-build --project tools/TernaryVm
-c Release -- benchmark /tmp/buffer-copy-stress-compact-buffer.tvm
--max-steps 30000000 --warmup 2 --trials 5 --compare-profile`.
Compare each of the paired, compact-text and compact-buffer images independently
with profiling disabled. Compare result/output hashes and heap semantics, not
identical guest RAM across different compiled images. Repeat with reversed
architecture order to assess bias. Compare profiling overhead within an image.
Do not sum or average throughput across workloads of very different sizes.

Dedicated tests cover fresh runs, alternating order, warmup exclusion, exact
statistics, unsuccessful execution and CLI validation. Timing tests assert
nonnegative counters only; no performance threshold is imposed in CI.
