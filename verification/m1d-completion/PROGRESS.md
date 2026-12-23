# D7E-4E4CD / M1D checkpoint journal

## Current checkpoint

**Phase 4 — M1D consolidation and verification complete; awaiting review**

Phase 1 and Phase 2 are complete. Phase 3 was committed as
`d61c600b1980ec8244d7740c0e31df7c87a85793` (`Generalize opt-in array
identities to primitive types`). Phase 4 used that commit as its source
baseline and made no production changes. The consolidated audit, acceptance
matrix, test evidence, roadmap recovery, gaps, and proposed release tag are in
[REPORT.md](REPORT.md). Phase 4 does not claim that M1A–M1J or a production OS
is complete; no release tag was created.

## Phase 1 initial baseline and preservation

- Branch: `feature/tvm-m1`
- Phase 4 baseline: `d61c600b1980ec8244d7740c0e31df7c87a85793`
- Phase 3 parent baseline: `675a2adc8c2473ec521027fc444f28fac4c1099e`
- Worktree was clean at Phase 4 start.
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

## Phase 3 — compiler integration (committed; provisionally accepted)

### Current behavior verified in source and contracts

- The default source compiler lowers arrays to typed TIR buffers and applies
  `mem.copy` at local binding, assignment, argument, return, and iteration
  copy boundaries. Explicit primitive copy methods are independent copies.
  `let` prevents reassignment and element mutation. This is the documented
  source contract in `docs/arrays.md` and `docs/language-spec.md`.
- The existing opt-in `CompileWithStringArrayIdentities` profile is limited
  to named `[string]` bindings. Within it, mutable named aliases may share an
  SSA handle; immutable bindings and `~=` create snapshots; explicit copy
  operations stay independent; function/return/struct/iteration boundaries
  remain value copies. No primitive-array ownership change is documented.
- TIR `BufferSnapshotOp` currently validates only `buf<string>`. The reference
  interpreter and NativeAOT use eager copies for it. Expanded VM lowering uses
  selector 3690 only under the string identity profile. The target contract
  rejects snapshot on RV32I/R2R and direct native REBEL6.
- D7E-4E2B/3D/4E4CD primitive identity methods, including bulk/COW, are
  internal protected-heap APIs. `ExpandedVmMachine` has no primitive identity
  selector dispatch, and `TernaryVmBackend` does not lower primitive TIR
  buffers to those APIs. The 3690-series identity services and their feature
  flags are string-array-specific. Phase 2's production replay directly calls
  protected heap methods; it is not guest execution evidence.
- The target matrix distinguishes interpreter, NativeAOT, RV32I/R2R, C11 and
  direct REBEL6 support. Existing source float arrays and the protected F27
  identity tags are not evidence of expanded-VM primitive identity support.

### Baseline tests run during the Phase 3 audit

- `dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~TriadArrayTests|FullyQualifiedName~StringArraySnapshotTests'`
  — 68 passed, 0 failed, 0 skipped.
- `dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmManagedStringArraySnapshotCompilerTests|FullyQualifiedName~ExpandedVmPrimitiveArrayIdentity'`
  — 38 passed, 0 failed, 0 skipped.

### Source-policy decision recorded

The author selected: preserve default source-language array assignment
semantics for now and extend the existing opt-in identity/snapshot profile to
primitive arrays. This is an incremental research boundary, not a final
decision that default assignment must remain value-copying. The longer-term
design direction is reference-sharing where mutability permits, independent
copies through `:=`/`.copy()`, mutable identity aliases, and immutable
snapshot protection. Preserve managed-string behavior and explicitly test
independent copies. Do not silently use eager value copies for a mutable alias
in the identity-enabled profile.

### Proposed guest/TIR contract for author review (not implemented)

- Reuse existing SYS 13 identity service numbers 3680–3694 and HREF 3663;
  assign no new selector. Extend their capability from managed string arrays
  to the 32 registered primitive tags (1–31 and 81), retaining existing
  string tag 82. HIANEW already receives length in r0, capacity in r2, and
  signed type/policy tag in r3; add primitive tags to its accepted set.
- Keep current register inputs/outputs, r1 success status, clobbers, selector
  values, and image format. For primitive identity operations, use preserved
  r4 as an expected absolute element tag; the string path ignores r4 so
  existing string-profile images retain their current convention. Proposed
  calls use the protected backing tag to validate descriptors, values, and
  matching operands before mutation. This is a backward-compatible **ABI
  capability/register-input extension**, not a new selector family, and needs
  explicit approval. Existing operation register shapes are documented in
  `docs/ternary-vm-v5-string-array-services.md` and the identity compiler
  contract.
- Generalize TIR `mem.snapshot` validation from only `buf<string>` to
  supported typed scalar buffers while preserving string support. Its
  observable contract remains an independent snapshot with preserved shape
  and value; the expanded VM may share the protected backing until COW, while
  the interpreter and NativeAOT may eagerly materialize it.
- Generalize TIR `mem.push.many`/`mem.pop.many` validation from string-only
  buffers to the 32 registered primitive types plus strings, matching the
  already implemented heap bulk semantics. Keep `mem.copy`, slice, concat,
  scalar load/store, reserve, scalar push/pop semantics unchanged. Primitive
  deep-copy source methods remain equivalent to independent `mem.copy`.
- Generalize the existing compiler profile (no second source mode): mutable
  named `var` bindings copied from another mutable named `var` via `=` retain
  the same identity; immutable bindings and `~=` receive independent
  snapshots; explicit copy forms remain independent; function arguments,
  returns, struct fields, and iteration retain current copy boundaries. The
  default compiler remains unchanged. Keep existing string API entry points
  working; any generic-named API would be additive and retain old wrappers.
- Route typed primitive allocation, reads/writes, copy, snapshot, mutation,
  bulk operations, slice/concat, identity retain/release through the existing
  HIA family and generalized protected heap methods. Preserve failure
  atomicity and `r1`/trap conventions. A primitive independent-copy heap
  operation preserving capacity/fixed policy is still needed; Phase 1 exposed
  snapshots, not this guest-level copy.
- Candidate supported execution paths are the TIR interpreter and NativeAOT
  (eager snapshots), plus expanded VM v5 with the protected identity profile
  (COW). R2R/RV32I, C11, and direct native REBEL6 must reject unsupported
  snapshot/bulk combinations rather than silently substitute assignment
  copies. Validate exact target gates before claiming support.
- Compare semantic values/traps separately from architectural COW metrics.
  Run enough-resource cross-path comparisons and separately test VM
  allocation failures, transactional preservation, ownership/lifetime,
  reclamation, and explicit copies. Preserve both default-copy and
  identity-enabled workloads for later comparison of modeled words allocated
  and copied, peak live memory, reference adjustments, detachments,
  reclamation, VM instructions, and host time.

No compiler, TIR, backend, VM dispatch, or source-contract code was changed
during this audit. Await author approval or corrections to the guest ABI and
TIR proposal before modifying production files.

## Phase 3 — primitive identity compiler integration (committed)

### Approved scope and decisions

- The author approved Phase 3 after Phase 2 verification. Preserve default
  source array value-copy semantics; generalize only the opt-in identity
  profile. Mutable named aliases share identity, immutable bindings and
  `~=` snapshot, and explicit copies remain independent.
- Reuse HIA selectors 3680–3694 and HREF 3663. HIANEW retains its signed tag
  in r3; typed primitive operations use preserved r4 for the expected
  absolute element tag. Managed-string operations ignore r4.
- Keep protected layouts and assignments unchanged: two-word identity,
  four-word backing header, primitive tags 1–31 and 81, string tag 82, and
  reserved tags 32–80. Primitive scalar arrays do not count child objects.
- The legacy source API `CompileWithStringArrayIdentities` remains as a
  compatibility entry point; `CompileWithArrayIdentities` is the general
  API. No new selector, language syntax, assignment default, or backend
  capability was introduced.
- Commit: `d61c600b1980ec8244d7740c0e31df7c87a85793`.

### Implemented in this increment

- Generalized HIA kind dispatch and primitive typed operation routing in
  `ExpandedVmMachine`, including tag checks for allocate/access/copy/snapshot/
  mutations/bulk/slice/concat and capacity operations.
- Added primitive identity copying that preserves capacity and signed
  fixed/growable mode. The typed guest adaptive-push selector reuses the
  shared 3x, 2x, ceil(1.5x) growth candidates, while the established
  heap-only `PushPrimitiveArrayIdentity` exact-minimum API is unchanged.
- Generalized the TIR validator, interpreter and NativeAOT emitter for
  primitive snapshots and mutation/bulk operations. Snapshots remain eager
  in the interpreter and NativeAOT; expanded-v5 uses protected backing COW.
- Extended source lowering and tests across all 32 primitive types. The
  VM source test covers assignment aliases, snapshots, explicit copies,
  scalar/bulk push/pop, slice, concat, expected-tag rejection and final
  heap reclamation. A direct guest test checks primitive reserve and r4.
- NativeAOT's generated standalone project now embeds the existing shared
  `ExpandedMemoryGeometry` and `AdaptiveArrayGrowth` sources needed by the
  newly supported runtime operations. The native execution corpus includes
  alias/snapshot cases for every registered primitive type.
- Updated the protected-array/HIA ABI, array, TIR, target and identity-profile
  documentation. The earlier Phase 1 notes that HIA bulk/slice/concat remain
  string-only are historical and superseded by this phase.

### Verification evidence for this increment

- `dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmPrimitiveArrayIdentityCompilerTests|FullyQualifiedName~ExpandedVmPrimitiveArrayIdentityMutationTests'`
  — 13 passed, 0 failed, 0 skipped.
- `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmPrimitiveArrayIdentityCompilerTests`
  — 4 passed, 0 failed, 0 skipped. The guest suite runs scalar/bulk
  mutation, slice, concat, copy, snapshot and reclamation through all 32
  registered primitive types.
- `dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~StringArraySnapshotTests|FullyQualifiedName~StringArrayBulkMutationTests|FullyQualifiedName~AdaptivePushTests|FullyQualifiedName~FloatArrayGrowthTests'`
  — 23 passed, 0 failed, 0 skipped.
- `dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~NativeAotBackendTests.NativeCorpusMatchesInterpreterIncludingSpecialsLoopsMemoryAndTraps`
  — 1 passed, 0 failed, 0 skipped. The first run exposed missing shared architecture helper sources in the generated standalone project; embedding those existing sources fixed the build and execution.
- `dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmPrimitiveArrayIdentity|FullyQualifiedName~ExpandedVmManagedStringArray'`
  — 193 passed, 0 failed, 0 skipped.
- `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm`
  — 581 passed, 0 failed, 0 skipped after updating tests that expected NativeAOT to reject reserve/push/pop, which NativeAOT now supports.
- `dotnet test TRIAD.slnx -c Release`
  — 2,057 passed, 0 failed, 1 skipped (2,058 total). The skipped test is
  `TIR.Tests.UnmodifiedSimulatorMatchesResultsAndExpectedTraps`.
- `dotnet build TRIAD.slnx -c Release` — succeeded, 0 warnings and 0 errors.

No Python oracle or Phase 2 differential fixture was modified. Existing live
heap differential replay remains the independent architectural comparison;
the new source-level VM and NativeAOT cases add execution coverage. Full
Release validation was green at the Phase 3 handoff. The changes were
subsequently committed as `d61c600b1980ec8244d7740c0e31df7c87a85793`; that
commit is the Phase 4 source baseline below. No Phase 4 commit was created.

### Phase 3 boundaries recorded at handoff

- Phase 4 reviewed the committed branch baseline and reconciled the feature
  list and target documentation; see [REPORT.md](REPORT.md).
- There is no source-level `.capacity` member; capacity is exercised through
  typed TIR/HIA reserve/info tests instead.
- NativeAOT semantics are execution-tested on the current macOS ARM64 host;
  this does not establish physical ternary execution or broader target parity.
- The independent model replay is at the protected-heap API boundary; it is
  not randomized or operation-by-operation replay through guest SYS dispatch.

### Proposed commit message

`Extend opt-in array identities to primitive types`

## Phase 4 — M1D consolidation and verification

### Baseline and scope

- Phase 3 source baseline: `d61c600b1980ec8244d7740c0e31df7c87a85793`.
- Branch: `feature/tvm-m1`; worktree was clean before Phase 4 documentation
  edits.
- No production code, compiler behavior, selector, ABI, or architecture
  contract was changed. No tag or commit was created.
- The actual M1A–M1J acceptance structure was recovered from
  `docs/ternary-vm-m1a/contract.md`, `docs/ternary-vm-m1b.md`,
  `docs/ternary-vm-v5-execution-proposal.md`, the M1D protected-array
  extensions, and the shared roadmap. The reviewed matrix and distinction
  between repository plans and new recommendations are in [REPORT.md](REPORT.md).

### Audit conclusions

- The 32 registered primitive types remain tags 1–31 and 81; tags 32–80
  remain reserved and managed strings remain tag 82. Primitive identities use
  the two-word identity and four-word backing headers. Protected words remain
  authoritative for identity/backing counts and links; primitive payloads do
  not create managed-child reference edges.
- HIA dispatch reuses selectors 3680–3694. HIANEW takes the signed tag in r3;
  typed primitive operations compare r4 with the protected absolute tag before
  access/mutation; managed-string HIA continues to ignore r4. Existing
  service output registers are the only successful outputs; failure paths
  retain inputs. The generic compiler API is additive and the legacy compiler
  API remains a wrapper.
- Default source array assignment remains value-copying. The opt-in profile
  shares mutable named identities, snapshots immutable bindings and `~=`,
  and keeps explicit copies independent. Interpreter and NativeAOT execute
  eager snapshots; expanded-v5 uses protected backing COW. This is observable
  semantic agreement, not identical allocation or resource behavior.
- `GrowthMetrics` intentionally excludes primitive HIARESERVE to preserve
  the historical counter schema. This means those legacy counters cannot
  compare primitive reserve request/failure/no-op/relocation work; exclusion
  is not evidence that primitive reserve was not exercised.
- No dedicated all-operations randomized source/TIR/guest differential
  harness exists. The independent model replay covers production heap methods;
  guest/compiler coverage is deterministic and materially narrower.
- The sole simulator skip remains the external RV32I-to-REBEL6 differential
  test because `TRIAD_R2R_SIMULATOR` was unset. Its acceptance criteria were
  not weakened and no simulator execution is claimed.

### Phase 4 validation

- Python unit suites: 23 (`d7e-4e2b`) + 19 (`d7e-4e3`) + 35
  (`d7e-4e4cd`) + 22 (`scripts`) = **99 passed**, zero failures.
- Independent randomized model:
  `python3 verification/d7e-4e4cd/run_verification.py --scenarios 30000 --seed 20260622 --output-dir /tmp/triad-m1d-phase4-d7e4e4cd-20261223`
  — 30,000 scenarios; 16,524 completed operations; 13,476 expected
  rejections; 3,803 fragmented layouts; allocation/reclamation balance true.
- Focused .NET:
  - Expanded-v5 suite: 581 passed, 0 failed, 0 skipped.
  - TIR arrays, snapshots, growth, floats, and NativeAOT tests: 91 passed,
    0 failed, 0 skipped.
- Clean Release sequence:
  `dotnet clean TRIAD.slnx -c Release && dotnet build TRIAD.slnx -c Release && dotnet test TRIAD.slnx -c Release`
  — clean succeeded; Release build succeeded with 0 warnings and 0 errors;
  full solution tests passed **2,057**, failed 0, skipped 1 (2,058 total).
  The skip is `TIR.Tests.UnmodifiedSimulatorMatchesResultsAndExpectedTraps`.
- `git diff --check` and final worktree review are recorded in the handoff.

### Remaining work and release gate

- M1D's documented single-machine v5 subset and the D7E primitive identity
  profile are verified within their stated boundaries. This does not satisfy
  the unimplemented M1A privilege, multi-context quota/grant, sharing, and
  complete compatibility acceptance probes; see [REPORT.md](REPORT.md).
- Add independent source-to-TIR-to-guest replay for sequences of HIA
  operations, checking traps, values, topology, reference counts, heap
  accounting, and pre/post state on rejected operations.
- If comparative primitive reserve or COW cost research is authorized, add a
  separately versioned metric group; do not reinterpret existing
  `GrowthMetrics`.
- Configure the compatible simulator and rerun
  `UnmodifiedSimulatorMatchesResultsAndExpectedTraps` before claiming that
  external differential gate.
- Proposed tag, not created: `research-m1d-d7e-4e4e-verified`, scoped to the
  audited protected-array profile only; it must not imply completion of all
  M1 requirements.
