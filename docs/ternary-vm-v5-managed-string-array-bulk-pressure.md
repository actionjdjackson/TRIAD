# C4J-D7C-2B-2E — matched bulk source pressure pilot

Baseline: author-verified D7C-2B-2D results; all 48 matched standard
pairs and 16 timing pairs passed their verification gates. The results
documentation records the exact tested staged diff, timing drift and
peak-memory regressions. Do not modify those artifacts.

## Hypotheses before execution

Reuse the *identical* D2D source generator, four policies, checked return
probe, copy/atomic paths, and workload validation. Under scarce heap
space, the large spare capacity of fixed 3x may prevent a relocation
or a later allocation that succeeds under a smaller candidate. Adaptive
can reject a larger candidate within a transaction and succeed at a
smaller one. This need not imply ultimate success: a later suffix or
source-level copy can still fail. The 1.5x and copy-based paths may win
at some budgets, and adaptive is not necessarily monotonic as budget
increases because accepted candidates change the future layout.

Separate logical-page pressure from physical working-frame pressure.
For each workload/pattern/size, first execute all eight unrestricted
profiled/unprofiled controls and obtain their observed peaks. Use a
common, finite, inclusive grid of logical budgets from one page below
the smallest rounded logical-peak count through one page above the
largest rounded peak count, bounded below by zero. Use a common working
frame grid from one below the smallest unrestricted peak minus its
image frames through one above the largest such working peak (bounded
below by zero). These are sampled budgets near the measured peaks,
not proven minima, exact required capacities, or monotone thresholds.

Logical-only probes keep the original encoded image and all installed
frames, with heap end set at the chosen page-aligned guard. The working
frame count may differ by code size but is ample; it must not be the
mechanism imposed by this axis. Physical-only probes retain a generous
128-page logical heap and limit available working frames using the
previous research suite's unreachable HALT image-padding technique.
A padded image reserves (729 - working budget) frames before entry
and shifts the page-aligned heap base; the original executable prefix
is unchanged. Image padding is not part of stack+heap demand. Physical
and logical axes must not be pooled as the same budget. A separate
single combined probe uses the smallest rounded logical peak and
smallest working peak for the group. Run a 128-page unpadded roomy
control and require identical D2D per-image outcomes/parent metrics.

Pilot: size 64, accumulate, both patterns, four policies, copy and
atomic. Standard: sizes 64 and 243, two workloads, both patterns, four
policies, copy and atomic. Counts depend on the actual control-derived
grids; retain each grid and every attempted budget. No timing claims
or growth policy changes are made in this experiment.

## Additional diagnostics (profiled only)

Existing D2D counters and definitions are unchanged. Add separate bulk
candidate attempts, logical rejects (allocator could not reserve
destination), physical rejects (prepare callback reached, staging or
post-detach append residency preflight failed), and fallback relocations
(successful relocation after at least one earlier distinct candidate
rejected within the same push). These describe the existing candidate
enumeration, which clamps to required length and deduplicates. They
do not classify fragmentation vs shortage, distinguish staging from
append within physical rejects, count spare-capacity appends, or count
failed suffix/parent allocations. Reconcile attempts = logical rejects
+ physical rejects + committed bulk relocations. A fallback relocation
is a successful lower distinct candidate, not a guarantee of overall
program success or evidence of which nominal factor produced it.
Instrumentation does not alter the selected candidates or transaction
commit. Prior timing samples are from the prior instrumentation version.

## Evidence and acceptance

Record every original source/TIR/image hash and unrestricted control,
the derived grids, the padding count (reconstructible from HALT word
and original image), all profiled and unprofiled outcome fields (stop,
trap, register words, program counter, steps, stack pointer, page/frame
counts and live logical storage), and profiled counters. Both executions
must agree on the recorded state. A completed case must return exactly
the expected length, pass all source content checks, restore the stack
pointer, have zero live heap blocks/words/pages, and reconcile parent
creations/releases. A resource-failed case must trap
MemoryLimitExceeded, retain its actual terminal heap/root state, and
pass heap allocation invariants. Other traps and instruction limits
fail the experiment. No output length is invented for trapped cases.
Working peak frames = observed total allocated frames minus the
initial image frames; includes stack, heap and observed staging.
Logical peaks remain observed committed live words, not peak reserved
arena high-water. The roomy probe must reproduce the D2D unrestricted
control outcomes and relevant metrics exactly.

The audit recomputes the full expected matrix and derived grids,
validates original source/TIR/image hashes, verifies frame/heap and
candidate reconciliation and profile/plain equality. It records
atomic-vs-copy (same policy) and adaptive-vs-fixed (all atomic)
success/trap comparisons at identical axis and budget:
firstOnly means only the first variant halted; secondOnly means
only the comparator halted; bothTrap is a valid pressure result.
Report cross-axis candidate rejections if observed, not as a new
type of allocation failure inferred from a trap. Lowest tested
successful budget and tested success-then-failure holes are descriptive
within this finite grid; do not infer global minimum or monotonicity.
Result archives retain all pressure attempts, including failed programs,
but incomplete/mismatching runs fail the wrapper audit.

Existing deterministic heap tests are extended to reconcile the
known 3x/2x/1.5x logical fallback and all-candidates failure,
and the known physical preflight rejection followed by successful
double growth. Run the independent audit's synthetic fixtures for
complete/mismatched matrices and the previous research runner tests.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayBulkTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test -c Release
python3 -B -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
python3 -B -m unittest discover -s scripts -p 'test_string_bulk_research.py' -v
python3 -B -m unittest discover -s scripts -p 'test_string_bulk_pressure.py' -v
python3 -B scripts/run_string_bulk_research.py --mode pressure-pilot --out /tmp/triad-string-bulk-pressure-pilot
```

The C# runner's unrestricted and roomy controls must pass before
interpretation of pressure outcomes. The wrapper retains revision,
staged/tracked source diff, logs, raw evidence and separate completion
status in a private ZIP. Inspect it before sharing. Use fresh output
paths. The larger pressure-standard matrix is a subsequent experiment;
physical image padding and profile/plain runs can make pressure tests
substantially longer than D2D. This workspace lacks .NET; Python
audit fixtures and Git patch checks are not live VM evidence.
