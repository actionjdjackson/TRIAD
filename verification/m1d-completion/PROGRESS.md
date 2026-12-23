# D7E-4E4CD / M1D checkpoint journal

## Current checkpoint

**Phase 2 — live differential verification of protected primitive-array bulk operations**

Phase 1 heap-only implementation is complete. Phase 2 direct protected-heap
differential verification is complete and has been reported for review. Phase
3 compiler work and later M1D/OPT2/complex research phases have not started;
Phase 3 requires explicit approval.

## Baseline and preservation

- Branch: `feature/tvm-m1`
- Source revision at start: `675a2adc8c2473ec521027fc444f28fac4c1099e`
- The checkout initially had 17 pre-existing staged files: D7E-4E4A/B
  primitive/string identity implementation and tests, its protected-array
  documentation update, and the D7E-4E4CD independent verification package.
- No existing staged content was edited in the index. New implementation,
  tests, journal and the appended documentation section are working-tree
  changes only. Do not stage, reset, stash or overwrite the pre-existing work.

## Audit findings

- The protected identity is two words and the primitive backing has four
  header words; registered scalar tags are 1–31 and 81. Tags 30 and 31 remain
  one-word F27 formats; 32–80 remain reserved.
- The staged D7E-4E4A/B heap supports primitive single-element operations,
  but bulk append/pop, slice/concat and adaptive bulk capacity selection were
  absent.
- Existing managed-string identity contracts define bulk append/pop and
  identity slice/concat behavior. The independent
  `verification/d7e-4e4cd/model.py` separately models corresponding
  primitive semantics. String child-reference accounting remains specific to
  string arrays and was not changed.
- Existing adaptive growth candidates are 3x, 2x, and ceil(1.5x), in that
  order. The primitive bulk operation reuses this policy. Existing primitive
  scalar `PushPrimitiveArrayIdentity` remains exact-minimum growth per the
  D7E-4E4A/B contract.
- No new SYS 13 selector or guest dispatch was added. Existing string selectors
  remain string-specific. No source/compiler semantics or assignment behavior
  changed.

## Implemented files and behavior

- `tools/TernaryVm.Core/ExpandedVmHeap.PrimitiveArrayIdentityBulk.cs`
  - Adds bulk append with policies `-1` adaptive, `0` spare-only, `1` 1.5x,
    `2` 2x, and `3` 3x.
  - Adds PopMany, slice and concat with fresh growable exact-length results.
  - Supports self-append, self-concat and distinct identities sharing a
    backing; preserves typed validation, protected counts, sparse storage and
    transactional allocation preflight.
  - Does not perform child-object reference counting.
- `tests/TernaryVm.Tests/ExpandedVmPrimitiveArrayIdentityBulkTests.cs`
  - Exercises all 32 registered scalar tags, including both F27 formats,
    ownership/COW, aliases, snapshots, adaptive policy fallback, zero-length
    cases, exact storage copying, invalid backing words, logical/identifier/
    physical exhaustion, fragmentation, retry and reclamation.
- `docs/ternary-vm-v5-protected-arrays.md`
  - Adds the Phase 1 heap-only contract and explicitly records guest/compiler
    boundaries.
- `verification/m1d-completion/PROGRESS.md`
  - This resumable checkpoint record.

## Findings during implementation

- The first implementation probe showed that resolving the first spare slot
  is invalid when a full destination has no spare capacity. The code now only
  resolves that address when there is a slot to validate.
- The shared growth helper deduplicates equal candidate capacities. A fixed
  1.5x policy therefore must calculate its own candidate for small capacities
  where 1.5x and 2x round to the same value; the implementation now does this
  while retaining the shared adaptive candidate order for policy `-1`.
- Neither finding required a contract change. No unresolved Phase 1 semantic
  decision was discovered.

## Validation evidence

- Baseline before implementation:
  `dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmPrimitiveArrayIdentity|FullyQualifiedName~ExpandedVmManagedStringArray'`
  — passed 176, failed 0, skipped 0.
- Core build:
  `dotnet build tools/TernaryVm.Core/TernaryVm.Core.csproj -c Release --no-restore`
  — passed, 0 warnings and 0 errors.
- New focused tests:
  `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmPrimitiveArrayIdentityBulkTests`
  — passed 10, failed 0, skipped 0.
- Expanded VM regression:
  `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm`
  — passed 574, failed 0, skipped 0.
- Full Release solution suite:
  `dotnet test TRIAD.slnx -c Release`
  — passed 2,048, failed 0, skipped 1. The skipped test is
  `TIR.Tests.UnmodifiedSimulatorMatchesResultsAndExpectedTraps`.
- The full solution Release build completed as part of the test run with no
  build errors. A separate core Release build also passed with 0 warnings and
  0 errors.
- A report-logger run completed its tests but the HTML logger emitted errors
  for Text/TIR output containing an invalid NUL character. The plain full
  Release test run above passed with the same test counts.
- The Python model and its generated artifacts were not modified. No live
  production differential replay has been performed; that is Phase 2.

## Remaining work / boundaries

1. Review Phase 1 and obtain approval before Phase 2.
2. Phase 2 must add a separate VM adapter/differential harness without altering
   the independent Python oracle. Cover successful identifier budgets,
   logical fallback, fragmentation, transaction-stage allocation failure,
   repeated shared mutations, string multiplicity and complete reclamation.
3. Do not begin compiler integration (Phase 3) until Phase 2 results are
   reported and explicitly approved.
4. No release tag, commit, or external publication is authorized.

## Proposed commit message

`Add heap-only primitive array bulk operations`

## Phase 2 — live differential verification

### Scope and implementation

Added a deterministic exporter that invokes the independent
`verification/d7e-4e4cd/model.py:HeapModel`, a JSON fixture, and a separate
MSTest adapter that replays those operations against production protected-heap
methods. The Python semantic and architectural models were not modified. No
production VM/compiler implementation, selector, ABI, or source-language
semantics changed.

The fixture has 37 scenarios and 628 operations: all 32 registered scalar
types, plus logical-growth fallback, severe fragmentation/retry, identifier
exhaustion/retry, shared-pop identifier exhaustion/retry, and physical
payload-preflight exhaustion/retry. Each replay step checks visible values,
identity/backing groups, typed metadata, identity/backing counts, heap/page/
frame state, detachment counts, and allocation reclamation. Failed steps
compare pre/post architectural state.

A separate production test places a string array with duplicate references to
one managed child beside primitive COW/bulk operations. Child multiplicity
remains unchanged through primitive mutations; releasing the array's aliases
and snapshot releases child edges exactly at final backing reclamation, then
releasing the root reclaims the child and leaves no live heap allocation or
mapped/resident page.

### Files added or changed in Phase 2

- `verification/d7e-4e4cd/generate_live_differential.py` — deterministic
  `HeapModel` workload exporter.
- `verification/d7e-4e4cd/vm_differential_workloads.json` — generated
  37-scenario, 628-operation fixture.
- `tests/TernaryVm.Tests/ExpandedVmPrimitiveArrayIdentityDifferentialTests.cs`
  — direct production heap replay and string-child ownership test.
- `tests/TernaryVm.Tests/TernaryVm.Tests.csproj` — copies the fixture to test
  output.
- `verification/d7e-4e4cd/README.md` — documents the live replay and the
  boundary from direct heap testing to guest/compiler integration.
- `verification/m1d-completion/PROGRESS.md` — this checkpoint record.

### Validation evidence

- `python3 verification/d7e-4e4cd/generate_live_differential.py` — emitted
  37 scenarios / 628 operations for 32 types. Two successive generations
  produced identical fixture SHA-256:
  `6cccb836afd0a9a20e13e020cfb5508789e08e0ff5a17124a2650e09be03a848`.
- `python3 -m unittest discover -s verification/d7e-4e4cd -p 'test_*.py' -v`
  — 35 passed.
- `python3 verification/d7e-4e4cd/run_verification.py --scenarios 30000 --seed 20260622 --output-dir /tmp/triad-d7e-4e4cd-phase2`
  — 30,000 scenarios, 16,524 completed operations, 13,476 rejected
  operations, 3,803 fragmented initial layouts, allocation/reclamation
  balance true. Machine-readable output is in the given `/tmp` directory,
  kept outside the repository.
- `python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v`
  — 9 passed. The malformed-fixture test intentionally printed its expected
  reconciliation failure marker.
- `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmPrimitiveArrayIdentityDifferentialTests`
  — 2 passed, 0 failed, 0 skipped.
- `dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmPrimitiveArrayIdentity|FullyQualifiedName~ExpandedVmFloatArrayIdentity|FullyQualifiedName~ExpandedVmManagedStringArray|FullyQualifiedName~ExpandedVmStringArray'`
  — 227 passed, 0 failed, 0 skipped.
- `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm`
  — 576 passed, 0 failed, 0 skipped.
- `dotnet test TRIAD.slnx -c Release` — 2,050 passed, 0 failed, 1 skipped
  (2,051 total). The skipped test is
  `TIR.Tests.UnmodifiedSimulatorMatchesResultsAndExpectedTraps`.

### Findings and boundaries

No discrepancy was found across the 628 deterministic model-to-heap
operations, including all registered element types and the targeted
resource-failure/retry cases. The tests exercise protected heap methods
directly. They do not establish guest SYS-dispatch behavior, source-language
assignment semantics, TIR budget ordering, compiler lowering, native backend
execution, or cross-backend equivalence. No contract or architecture decision
was required.

Do not begin Phase 3 until these Phase 2 results are reviewed and explicitly
approved. No changes were staged or committed.

### Proposed commit message

`Add live differential replay for primitive array bulk operations`
