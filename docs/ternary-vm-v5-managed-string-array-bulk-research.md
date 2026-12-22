# C4J-D7C-2B-2D — paired source bulk-mutation experiment

Baseline: author-verified C4J-D7C-2B-2C2 plus fix1. All reported acceptance
gates passed; exact full-suite counts were not supplied.

## Hypotheses before measurement

Compare old copy-based bulk lowering against atomic bulk lowering with
the same source, growth policy, expanded heap geometry, instruction
budgets and string capabilities. The earlier fixed and adaptive compiler
modes are controls: only the new bulk option differs. Scalar growth,
last-use optimizations and other runtime modes are not changed.

For self-append/suffix-pop cycles, predict two fewer newly allocated
parents per iteration (no concat parent or shortened prefix parent).
For repeated append of a stable input segment followed by full removal,
predict one fewer parent per append and one fewer prefix parent. The
source-level assignment copies remain on both paths. Expect fewer
guest steps and lower cumulative newly allocated parent-word volume,
but geometric over-allocation and relocation may increase peak storage.
Neither the instruction reduction nor the peak/timing direction is an
acceptance requirement. Report regressions and ties too.

Profile counters (host diagnostics, not guest instructions):
- ManagedStringArrayParentAllocations: successful preflighted new parent
  reservations (including initial, copy, concat, slice and suffix parents).
- ManagedStringArrayParentInitialWords: sum of initial extent words
  (four protected header + capacity) at those reservations.
- ManagedStringArrayParentReleases: final parent extent releases, not
  reference decrements. At normal zero-live-heap exit, this equals
  allocations; failed preflight and relocation do not create a parent.
- ManagedStringArrayBulkRelocations / BulkReplacementWords: committed
  bulk growth events and sum of their new full extent sizes. This is
  separate from initial extent words; old scope relocation metrics
  are unchanged. These workloads have no scalar growth.
- ManagedStringArrayBulkPushSuccesses / BulkPopSuccesses: completed bulk
  operations including empty append or zero pop. Failed calls excluded.

Initial plus replacement words is cumulative gross parent extent
reservation volume for these workloads (not payload writes, peak
storage, physical residency, host bytes or simulated energy).
PeakLogicalHeapWords is the existing observed committed logical
heap high-water; PeakAllocatedFrames is existing whole-address-space
allocated frame high-water including image/stack and observed staging.
Do not infer exact simultaneous logical staging or traffic from these.
Parent allocation counts exclude children and the temporary host edge
multiplicity table. All new fields default to zero on a profiled run
that performs no corresponding operation; unprofiled values are absent.

## Matrix and checks

The pilot has 16 matched pairs / 32 profiles: two workloads (self-cycle,
accumulate), two input patterns (mixed duplicate strings/Unicode, sparse
canonical empty strings with one Unicode sentinel), and four growth
policies, with segment length eight and 20 rounds. Standard varies
segment size over 8, 64 and 243 for 48 matched pairs / 96 profiles.
Timing runs the pilot matrix, with two warmups and five measured fresh
unprofiled machines per variant. Alternating case and trial order reduces
systematic drift; all samples are retained. Compare medians within matched
pairs, not a pooled average. A first/last-half change above 10% is logged,
not used to discard trials.

Source verifies every seed, every removed element, and (self-cycle) the
remaining original contents on each cycle. The ordinary source interpreter,
the two selected-mode interpreters and the encoded expanded machines
must return the expected final count or reject content mismatches. Source
count is ti<40>; the runner applies only a checked ti<27> return conversion
to each return (success length or -1 error) before expanded lowering.
Original generated source TIR, source and encoded image are retained
and hashed; emitted assembly is retained as well. The added probe is identified in the manifest.
Profile/unprofiled runs must halt with identical expected result, machine
steps and empty heap, restored stack pointer and validated heap invariants.

Every matched pair must satisfy predicted parent-allocation savings
(40 for self-cycle and 21 for accumulate); this checks compiler/control
selection and instrumentation, not a performance threshold. Bulk success
counts reconcile with 20 pushes and 20 or 1 pops. Self-cycle grows once;
control bulk counts must be zero. No claim of total protected metadata
traffic, exact transient staging, or physical hardware speed. Timing
samples are host Run-only wall time and current-thread managed allocated
bytes, not host peak heap, cycles, energy or area.

## Run and retain

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test -c Release
python3 -B -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
python3 -B -m unittest discover -s scripts -p 'test_string_bulk_research.py' -v
python3 -B scripts/run_string_bulk_research.py --mode pilot --out /tmp/triad-string-bulk-pilot
```

Use a new path for every run. The wrapper records Git revision/status,
tracked diff (including staged patch), .NET environment, build/run logs,
source/image artifacts, profiles, paired deltas, and optional raw timing,
then independently audits keys, counts, checksums, hashes and arithmetic.
A separate wrapper status and summary identify complete versus failed
runs. A failure preserves raw partial logs and creates an archive, not
a completed research result. Untracked source content is not included
in the tracked diff; stage the experiment patch or use a clean revision
for reproducibility. Review the private archive for unrelated changes
before sharing. The pilot is the acceptance experiment; standard and
timing are optional subsequent runs with fresh output directories.

The patch workspace has no .NET SDK. The Python tests exercise synthetic
audit evidence, not actual VM execution or timings.

## Completed evidence

See the [D7C-2B-2D measured results](ternary-vm-v5-managed-string-array-bulk-results.md)
for the independently audited pilot, standard and timing experiments,
including exact tested provenance, negative results and timing drift.
