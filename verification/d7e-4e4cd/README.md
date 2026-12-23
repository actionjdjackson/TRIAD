# D7E-4E4CD independent verification

This directory is an isolated, standard-library Python verification package
for review of generalized protected-array bulk operations and adaptive growth.
It changes no production behavior, compiler behavior, selector, ABI, or
contract. The independent Python model remains separate from the C# test
adapter, which replays deterministic heap workloads against the protected
array implementation without exercising guest dispatch or compiler lowering.

## Architecture audit

The current protected scalar-element registry has 32 entries:

| Protected tag | Element type | Element words |
|---:|---|---:|
| 1–27 | `ti<1>` through `ti<27>` | 1 each |
| 28 | `trit` | 1 |
| 29 | `bool` | 1 |
| 30 | `tf<18,9>` | 1 |
| 31 | `tf<21,6>` | 1 |
| 81 | `char` | 1 |

`trit`, `bool`, and `ti<1>` have separate descriptors and value checks.
Boolean payloads are 0/1; trits are -1/0/1; `ti<1>` retains the signed
balanced-integer domain. Tags 32–80 remain reserved. The float formats at
tags 30 and 31 are one-word F27 values; this suite does not infer a production
multiword float format. `test-only opaque/2-word` and `/3-word` are synthetic
cells with no protected tag and no production type assignment.

The model preserves the two-word identity header and four-word backing
header. The signed backing tag is read from the modeled words and determines
the element type and fixed/growable mode; the side metadata is checked against
that authoritative tag. Inactive capacity and float zero use demand-zero
storage. Managed string arrays use tag 82 and string objects tag 83; each
nonempty live array slot owns one child reference, including repeated handles.
Identity links and managed-string slots store packed one-word handles, not
host `Handle` objects; packing follows the current
[handle representation](../../tools/TernaryVm.Core/ExpandedVmHandles.cs).
String content is decoded from modeled UTF-9T payload words rather than a host
payload mirror.

Existing string bulk selectors are 3676/3677. Existing string-identity slice
and concat selectors are 3693/3694. These assignments are read-only context;
the model defines no selectors for primitive bulk operations. Existing
HIASLICE/HIACAT contracts produce independent identities, fresh growable
backing, and capacity equal to result length. Shallow string copies retain
shared immutable children; deep copies clone child objects and preserve
per-slot multiplicity.

Audit sources: the [protected-array contract](../../docs/ternary-vm-v5-protected-arrays.md),
[adaptive push policy](../../docs/ternary-vm-v5-adaptive-push.md),
[managed-string bulk contract](../../docs/ternary-vm-v5-managed-string-array-bulk-mutation.md),
[string identity slice/concat contract](../../docs/ternary-vm-v5-string-array-identity-compiler.md),
and [UTF-9T implementation](../../src/TRIAD.Text/Utf9TEncoding.cs). The
adaptive candidate order is also present in
[`AdaptiveArrayGrowth`](../../src/TRIAD.Architecture/AdaptiveArrayGrowth.cs).

Source-language array assignment remains value-copying under the current
source contract. The model's assignment aliases represent protected identity
handles only; they do not imply source-language aliasing, compiler lowering,
or support on every backend.

## Model boundaries and separation

`model.py` contains two intentionally separate oracles:

* `EagerSemantics` compares visible values, alias-visible mutations, snapshots,
  push/pop, slice, concat, and copy without modeling heap layout.
* `HeapModel` models protected words, typed headers, identity and backing
  reference counts, immutable snapshots, COW, signed tags, word extents,
  first-fit fragmentation, page residency, frame limits, handle generations,
  string-child multiplicity, transaction preflight, and reclamation.

Successful writes to shared backing detach even when the value is unchanged.
Ordinary aliases share an identity; snapshots have separate identities and
initially share backing. Repeated changes after detachment do not detach again.
Bulk operations capture source values before writing, so self-append and
overlapping identity/backing cases have deterministic semantics. Rejected
operations are checked against a fingerprint of all modeled architectural
state; metrics are excluded from that fingerprint.

The model is independently implemented and does not call production C# or
translate its implementation line by line. It is not yet differential evidence
for a live VM. Synthetic opaque elements exercise width-dependent allocation,
copy, and transaction logic only; no multiword encoding or type semantics are
proposed.

## Growth comparison

`growth_analysis.py` compares:

* exact-fit as an explicitly research-only analytical comparator;
* the existing 2x candidate;
* the existing ordered adaptive 3x, 2x, ceil(1.5x) candidates.

The model charges the old and staged backing simultaneously during replacement,
counts modeled architectural words copied, gross allocated/reclaimed words,
final unused capacity, and peak live words. The CSV includes all 32 registered
scalar types, the managed string-array width, and both unregistered synthetic
widths. String child-object costs are covered by the heap model and tests, but
are excluded from this capacity-only policy comparison. It does not report
host time, and it does not claim that either policy is universally superior.
The randomized heap scenarios and deterministic retry test exercise logical
fallback, allocator fragmentation, physical frames, identifiers and
transactional preservation separately.

The recorded 315-row table demonstrates workload dependence. For one-word
elements and 96 single appends, adaptive growth modeled 3 relocations, 52
payload words copied, 8 unused capacity words and a 154-word peak; 2x modeled
5 relocations, 124 copied words, 28 unused words and a 202-word peak. For the
short-tail workload (nine single appends from length/capacity 4), adaptive
modeled 16 copied words, 23 unused words and a 58-word peak, while 2x modeled
12 copied words, 3 unused words and a 34-word peak. These are analytical
architectural costs under the stated model, not measurements of VM execution.

## Live protected-heap differential replay

`generate_live_differential.py` exports deterministic expected steps directly
from the independent `HeapModel`. The checked-in
`vm_differential_workloads.json` contains 37 scenarios and 628 operations:
all 32 registered scalar types plus logical-growth fallback, severe
fragmentation/retry, identifier exhaustion/retry, shared-pop identifier
exhaustion/retry, and physical payload-preflight exhaustion/retry.

The MSTest adapter in
`tests/TernaryVm.Tests/ExpandedVmPrimitiveArrayIdentityDifferentialTests.cs`
replays each operation against production protected-heap methods and compares
visible payloads, identity and backing groups, typed metadata, ownership
counts, allocator state, detachment counts, and final reclamation. Failed
operations are checked for transactional state preservation. This is
heap-level evidence only; it does not validate SYS dispatch, compiler
integration, TIR budget ordering, or source-language assignment behavior.
Managed string-child multiplicity is checked separately in that test class:
the test keeps duplicate child references alive while primitive COW/bulk
operations run, then verifies child and heap reclamation after the final
string-array snapshot is released.

Regenerate the fixture and run its replay from the repository root:

```sh
python3 verification/d7e-4e4cd/generate_live_differential.py
dotnet test tests/TernaryVm.Tests -c Release \
  --filter FullyQualifiedName~ExpandedVmPrimitiveArrayIdentityDifferentialTests
```

The exporter uses the model's deterministic operation list and does not
consume randomness. It writes the named fixture, so review its diff after
regeneration.

## Verification commands

From the repository root:

```sh
python3 -m unittest discover -s verification/d7e-4e4cd -p 'test_*.py' -v
python3 verification/d7e-4e4cd/run_verification.py \
  --scenarios 30000 --seed 20260622
```

The runner writes `results.json` and `growth_policy_comparison.csv` in this
directory by default. Override the destination with `--output-dir`. Each
random scenario is generated deterministically from the seed and index and
includes element type, logical words, page size, frame and identifier limits,
lengths/capacities, operation, and whether the initial logical layout is
fragmented. Every scenario checks invariants and verifies that all modeled
allocations are reclaimed at teardown.

### Recorded run

The generated artifacts were produced with seed `20260622`:

* 35 deterministic model tests passed.
* 30,000 randomized scenarios ran; all 35 modeled types were represented
  857–858 times, and all seven operation kinds were generated 4,207–4,371
  times each.
* 3,803 scenarios used fragmented initial layouts. There were 16,524
  completed target operations and 13,476 expected modeled rejections under
  constrained resources or invalid bounds. The 3,648 rejected operation
  attempts with explicit transactional checks preserved their complete model
  fingerprints.
* Rejection reasons were bounds 247, fragmentation 85, identifier exhaustion
  10,074, logical exhaustion 177, and physical-frame exhaustion 2,893.
* Across setup, operations, candidate attempts, and teardown, 1,765,317 words
  were allocated and reclaimed. Every scenario ended with no live allocations.
  Maximum modeled peak live storage was 930 words and maximum resident frames
  was 12. These totals are model counters, not production VM results.
* The growth comparison contains 315 rows: 35 element categories/types, three
  strategies, and three deterministic append workloads.

The existing research-runner regression command also passed all 9 tests. Its
negative-fixture test intentionally printed a reconciliation failure marker
while verifying that malformed evidence is rejected.

For the repository's existing Python research-runner regression suite, also
run:

```sh
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
```

## Further integration boundaries

1. Keep the semantic value oracle and architectural heap oracle separate.
   The production adapter currently covers the heap operations exposed by the
   Phase 1 implementation; it must not be treated as evidence for unrelated
   guest services or backends.
2. Extend the adapter only when an approved production operation surface
   exists; do not guess method signatures or add a SYS selector.
3. Keep comparing visible values/traps separately from identity groups,
   backing-sharing groups, reference counts, detachment counts, and allocator
   state. Review discrepancies against approved contracts before changing
   either oracle or production behavior.
4. Do not equate TIR budgets with VM steps or infer support across backends
   from this direct heap replay.

## Limitations

The direct differential replay does not validate production dispatch, syscall
register behavior, compiler lowering, TIR budget ordering, native backend
execution, or cross-backend resource equivalence. The randomized model is
independently verified but is not a substitute for guest-level differential
testing. The growth-policy cost table is analytical, and modeled word/frame
counts are not host timings, physical cycles, energy, or area.
