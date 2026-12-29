# M1J-D differential measurements

The [M1A stage J](ternary-vm-m1a/contract.md) vector crosses a region
boundary and fills all 35 installed pages. All four configurations
produce 8,192 words of 8,191 and a sum of 67,100,672. The modeled
implementation transfers 2,506,921 protected words during execution.
Of these, 1,917,033 (76.47%) access processor state. That category
includes instruction admission, counters, PC, stack checks, registers
and halt checks. This result alone cannot isolate register traffic or
predict a cache speedup.

## Reproduce

From the repository root with .NET 10 and Python 3.9 or newer, build
the test project first. Choose a new output directory for each run.

```sh
dotnet build tests/TernaryVm.Tests -c Release &&
python3 -B verification/m1j-d/measure.py --rounds 8 --out ../TRIAD-M1J-D-results
```

The [script](../verification/m1j-d/measure.py) runs only the
[measurement fixture](../tests/TernaryVm.Tests/M1DifferentialMeasurementTests.cs)
with the Release binaries. It verifies 128 samples by default. The
normal solution test uses one measured round to keep regressions fast.
The script exports raw samples, a summary with medians and local
environment details. The environment file may include local paths.
Keep it private or review it before sharing.

## What is compared

Each guest runs on host and modeled metadata with the kernel profiling
flag off and on. The host flag is a control. The host has no modeled
counters and its CLI still disallows metadata profiling. Blank CSV
fields mean unavailable. A measured zero means no accesses.

The untimed replay checks each expected PC and step count and compares
all nine registers including tag and owner flags, credentials, mode,
SP, budget, fault and halt state at every instruction boundary. A denied
attempt has no fetch. Each subsequent run checks its final state against
that replay, verifies every vector output and reconciles kernel invariants
before and after exit. The handle guest creates and releases an object.
The shared guest creates a mapping, publishes, acquires and releases it.
The budget guest traps at PC 1 before HALT.

| Guest | Steps | Result in r0 | Walks | Handle checks | Metadata words |
|---|---:|---:|---:|---:|---:|
| Vector | 81,925 | 67,100,672 | 114,692 | 0 | 2,506,921 |
| Handle | 9 | 42 | 20 | 3 | 691 |
| Shared | 12 | 1 | 26 | 5 | 1,412 |
| Budget | 1 | -42 | 1 | 0 | 44 |

Guest transfers are derived from the checked opcode path. The vector
executes 81,925 instruction fetches, 16,384 explicit payload loads and
8,192 stores. The additional 8,191 taken branches check their target
addresses. The other guests have no explicit payload loads or stores.
Internal service work and branch checks are excluded from guest transfers.
Walks and handle checks describe operations and are never added to word
totals.

| Vector store | Reads | Writes | Peak active words | Peak block words |
|---|---:|---:|---:|---:|
| Page map | 344,076 | 0 | 72 | 2,916 |
| Backing | 245,790 | 22 | 70 | 729 |
| Handles | 0 | 0 | 0 | 0 |
| Control | 0 | 0 | 7 | 729 |
| Sequence | 0 | 0 | 0 | 0 |
| Execution | 1,540,178 | 376,855 | 25 | 729 |

The [traffic baseline](../verification/m1j-d/traffic.csv) records measured
regression values for all six stores, including logical reservations.
Python separately derives the vector page traffic from the J-B address
replay and counts execution accesses from the loop, including 21 register
pair reads per iteration. It checks guest outcomes, geometry, budget
denial, missing and duplicate samples, repeatability and agreement of
storage peaks with profiling disabled. Other service traffic counts are
regression checks against the captured baseline.

## Measurement boundaries

Each sample uses a fresh serialized kernel, reference frame provider,
one context, 35 pages of 729 words, the default local quota, 531,440
handle slots, 531,441 logical pages, one possible stack tag per logical
word and one non-nested frame. No peer links or outstanding grants are
needed. The budget is 100,000 attempts except for the one-step trap.
The vector starts at 530,712, crosses 531,441 and uses 34 contiguous
data pages. Code and initialized inputs occupy 24 resident pages.
First stores materialize the remaining 11. Each other guest starts and
ends with one resident code page.

Traffic is the difference across TryRun. Storage peaks include setup
through return. Logical reservations consume no guest frames. Individual
store peaks need not coincide. The CLI probes include admission and
observation, so their totals cover a longer interval.

One warm-up per configuration precedes measured rounds. Each round
rotates the configuration order. Stopwatch ticks and current-thread
managed allocation deltas bracket synchronous execution. These metrics
exclude setup, trace replay, final observation, output checks and
teardown. Timer overhead, JIT activity, garbage collection and machine
load can influence results, especially the short probes. Managed bytes
exclude native allocations and do not estimate physical ternary memory.
No hardware cycle costs, cache behavior or P5 compatibility claims follow
from these runs.
