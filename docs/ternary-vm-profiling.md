# VM instruction and monitor profiling (Phase 3E.7A)

Run `ternaryvm run program.tvm --max-steps 30000000 --profile`.
Profiling is opt-in; existing images, compilation modes, output, exit status,
traps and budgets are unchanged. The CLI writes deterministic `PROFILE` lines
(sorted by enum or numeric key) to stderr, never guest stdout. No counts are
printed without the flag. Both orderings of the two options are accepted.

The API enables counters with `new TernaryVmMachine(image, enableProfiling: true)`.
`machine.Profile` returns null when disabled, otherwise a detached cumulative
read-only snapshot, including zero scalar counters and sparse histograms (absent
keys represent zero). No global state or counter sharing across VM instances.
Counts persist over Step/Run and instruction-limit suspension. Terminal Step
calls do not count. Reading a snapshot does not reset the counters.

## Counting contract

* MachineSteps is the original VM step count, including fetch/decode faults.
* Opcodes counts decoded dispatch attempts, including instructions that trap.
  Sum(Opcodes) + FetchFaults + DecodeFaults == MachineSteps.
* FieldFunctions and FloatFunctions count guest extension dispatches only.
* SystemCalls counts every dispatched SYS immediate, even invalid services.
* ExtendedSelectors counts selector reads upon entry to extended SYS 13 (v2+),
  even if the selector or operands are invalid. It is a subset of SYS 13,
  not an additional guest instruction. A v1 SYS 13 never enters the monitor.
* BranchTaken includes unconditional branches and true conditional decisions,
  even if the target subsequently traps. BranchNotTaken counts false
  conditional decisions. A branch to the next instruction is still taken.
* HandlePacks/HandleUnpacks count VM monitor codec invocation attempts,
  including null and malformed handles where the codec is actually invoked.
  They do not count guest field instructions, standalone codec tests, or
  preflight failures before the codec. Slot replacement can unpack twice.

Counters are host-side observations, not guest RAM or ISA changes. They add
host CPU and memory overhead when enabled, and a null check when disabled.
There is no timing or allocation-volume measurement in this phase. Existing
ALU metrics and heap diagnostics are unchanged. Do not add overlapping counters
(e.g. SYS, selectors, and opcode counts) as independent instruction totals.
Logical memory traffic and monitor work accounting are deferred to 3E.7B;
host timing and allocation profiling to 3E.7C. None of these measurements
alone establish native hardware cycles, circuit area, or energy efficiency.

## Validation

Run TernaryVmProfileTests and the full regression suite. Compare all seven
existing benchmark images with and without --profile; stdout, stop result,
steps and heap statistics must agree. The CLI output is intended to be
machine-readable for the future benchmark runner. Record raw stderr alongside
mode, workload, revision and image identity.
