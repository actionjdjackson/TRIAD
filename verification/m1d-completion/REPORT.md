# M1D consolidation and verification report

**Date:** 2026-12-23
**Phase 4 source baseline:** `d61c600b1980ec8244d7740c0e31df7c87a85793`
**Branch:** `feature/tvm-m1`
**Disposition:** Phase 4 audit and verification completed for the documented
single-machine M1D and opt-in primitive-array identity scope. This report does
not claim completion of M1A–M1J, the whole M1 milestone, an operating system,
or physical ternary hardware. No production changes, commit, or tag were made.

## Executive result

The committed Phase 3 implementation builds and passes the full Release test
suite. The 32-type opt-in identity profile preserves the default source
value-copy contract, uses the existing HIA selectors and protected layouts,
and passes the focused guest, interpreter, NativeAOT, and heap-level
verification available in the repository.

The strongest independent architectural replay remains at the protected-heap
API boundary. The source/compiler tests add deterministic cross-path coverage,
but there is no randomized operation-by-operation replay of the independent
model through guest SYS dispatch and compiled source. This remains an
above-heap differential verification gap.

The simulator compatibility test was skipped because
`TRIAD_R2R_SIMULATOR` was unset. Its external execution requirement remains
open; the skip is not a pass and no acceptance condition was relaxed.

## Baseline and scope

Phase 3 was committed, not amended or recreated, as
`d61c600b1980ec8244d7740c0e31df7c87a85793`:

```text
Generalize opt-in array identities to primitive types
```

The worktree was clean at Phase 4 start. Phase 4 used that commit as its
source baseline. Only this report and the [checkpoint journal](PROGRESS.md)
are Phase 4 deliverables; the code under audit is the committed baseline.

The recovered M1 source-of-truth documents are the [M1A memory contract](../../docs/ternary-vm-m1a/contract.md),
the [M1B verification record](../../docs/ternary-vm-m1b.md), the
[M1D A–E5 execution contract](../../docs/ternary-vm-v5-execution-proposal.md),
the [protected-array contract and extensions](../../docs/ternary-vm-v5-protected-arrays.md),
the [HIA service ABI](../../docs/ternary-vm-v5-string-array-services.md),
and [shared roadmap](../../docs/roadmap.md). The M1A contract explicitly
records that M1B–M1J still required implementation and evidence; its
acceptance probes are not proof that those requirements have since been met.

## M1 and M1D acceptance matrix

Status applies to the named scope only. “Fully verified” does not extend to
features or execution targets outside the row.

| Requirement | Status | Evidence and boundary |
|---|---|---|
| M1A design freeze and A4 legacy baseline | **Fully verified (historical record)** | The M1A contract, archived A4 review, and M1B record identify the accepted baseline and its limitations. The A4 archive was not replayed during Phase 4. |
| M1B legacy payload-access refactor | **Fully verified (historical record)** | [M1B r2](../../docs/ternary-vm-m1b.md) records 1,372 prior Release passes, five new tests, 324 VM tests, nine Python tests, and 42 matched research records. The current full Release run also passes, but does not independently reconstruct the archived A4 comparison. |
| M1D-A through D: shared frame pool, opt-in executor, checked raw memory, guest stack | **Fully verified within the documented v5 single-machine contract** | Covered by the expanded-VM test suite and the M1D execution contract. This is not a multi-process protection or privilege implementation. |
| M1D-E1 through E3: protected heap, allocation/release, typed heap access and reserve | **Fully verified within the documented v5 heap ABI** | Expanded-VM tests exercise handles, bounds, demand-zero behavior, frame exhaustion, register/trap behavior, reserve relocation, and allocator invariants. |
| M1D-E4/E5: isolation/fault behavior and independent guest-memory stress | **Fully verified within the documented single-machine model** | The expanded-VM regression includes the guest memory stress tests and memory-isolation tests. The model does not establish process isolation between hostile guests. |
| Protected array identity/backing layout and ownership words | **Fully verified at heap level** | Identity is two words; backing header is four words. Identity and backing counts/links are read and written in modeled memory. A trusted host-side kind registry classifies identity backings; it is not a reference-count mirror. |
| Primitive typed validation and 32-tag registry | **Fully verified for registered types** | Tags 1–27 are `ti<1..27>`, 28 is `trit`, 29 is `bool`, 30/31 are the two one-word F27 formats, and 81 is `char`. Tags 32–80 remain reserved; strings remain tag 82. The source matrix and heap tests cover all 32 primitive types. |
| Mutable identity aliases, independent snapshots, and COW | **Fully verified at heap level; deterministic source-level coverage** | The independent 37-scenario/628-operation fixture checks identity/backing groups, counts, contents, detachments, failure preservation, and reclamation against production heap methods. Guest tests exercise aliases, snapshots, same-profile mutations, and all registered primitive types. Shared successful writes detach even for same-value writes. |
| Repeated mutations, final release, and primitive/string ownership separation | **Fully verified in targeted tests** | Repeated writes after detachment and reclamation are covered. Primitive array operations do not change managed string child counts; the direct coexistence test preserves duplicate child multiplicity and verifies final reclamation. |
| HIA selector reuse, expected-tag r4, register preservation, string compatibility | **Fully verified by deterministic guest tests and the expanded-VM regression** | Selectors 3680–3694 are reused. HIANEW retains signed tag r3; typed primitive calls check r4 against the protected descriptor. Tests reject a mismatched tag, preserve r4, and show string HIA calls ignore/preserve an unrelated r4. Successful calls update only documented output registers; faults do not publish output registers or heap state. |
| All 32 types through the approved opt-in compiler profile | **Fully verified for the tested observable matrix** | `CompileWithArrayIdentities` is the generic API; `CompileWithStringArrayIdentities` remains a compatibility wrapper. Source-to-interpreter and source-to-expanded-v5 cases cover aliasing, snapshots, explicit copy, scalar/bulk mutation, slice/concat, and reclamation. The NativeAOT corpus compares results with the interpreter for identity/snapshot cases over all types. |
| Default-copy profile and managed string compatibility | **Fully verified for documented source behavior** | Default array assignment and function/return copy boundaries remain value-copying; ordinary copy tests pass. String HIA paths retain their existing selectors and ignore r4. The identity profile remains opt-in. |
| Cross-backend resource/trap equivalence and broad generated HIA replay | **Implemented but incompletely verified** | Interpreter and NativeAOT snapshots are eager; expanded-v5 uses COW. Deterministic values are compared, but budgets, resource limits, capacities, and failure timing are backend-specific. The model's generated state trace is not replayed through guest dispatch. |
| Adaptive growth for HIA primitive identities | **Implemented but incompletely verified for comparative research** | Guest adaptive push uses the established 3x, 2x, then ceil(1.5x) candidates; targeted tests cover fallback and preservation. C4G measurements concern the existing integer-array experiment, not a comparative study of primitive HIA identities. No new growth heuristic or performance claim is made. |
| Primitive identity reserve in legacy `GrowthMetrics` | **Intentionally excluded; legacy contract verified** | The old request/failure schema counts raw and managed-string reserve calls, not primitive HIARESERVE. A test confirms a successful primitive HIA reserve leaves those legacy counters at zero. Those zeros mean “not counted,” not “not executed.” |
| M1A P1 logical memory/page lifecycle | **Partially implemented across the full M1 design** | The M1D single-machine address space, pages, frame accounting, demand-zero reads, and reclamation are implemented and tested. This does not deliver the broader multi-context memory/quota system. |
| M1A P2 complete managed identity and ownership architecture | **Partially implemented** | Protected array identity/backing counts and managed-string child references exist. General acyclic object graphs, full owner-slot provenance, process incarnations, kernel pins, and the complete M1A ownership rules are not established by this checkpoint. |
| M1A P3 privilege transitions and protected service boundary | **Unimplemented beyond the single-machine SYS 13 runtime** | The documented user/supervisor/kernel model, protected transition frames, authorization, separate kernel stack, and cross-context denial rules are not part of the current v5 array implementation. |
| M1A P4 quotas, delegation, grants, and four-ledger cross-process accounting | **Unimplemented** | The current physical/logical heap accounting does not implement process-local quotas, subordinate delegation, shared grants, or grantor/recipient lifecycle. |
| M1A P5 separate M1-only artifact with no legacy execution cost | **Partially implemented** | Existing v1–v4 behavior and tests are preserved, but this report found no separate M1-only build artifact satisfying the complete P5 acceptance criterion. |
| M1A acceptance probes H–J: quota delegation, grant lifecycle, dual metadata under the specified vector workloads | **Unimplemented as M1 acceptance** | Packed allocator research and existing VM allocator tests are useful evidence but do not implement or verify the M1A multi-context quota/grant contract or complete its specified H–J probes. |
| External RV32I-to-REBEL6 differential compatibility | **Implemented but incompletely verified in this environment** | The test is present and strict, but skipped because the required simulator executable path was not configured. |
| Whole M1 milestone | **Not complete** | P3/P4 and the M1A H–J acceptance probes remain outstanding, and P2/P5 are incomplete. A passing M1D/array suite does not close M1A–M1J. |

### D7E array-layer invariant audit

Inspection of [ExpandedVmHeap.ArrayIdentity.cs](../../tools/TernaryVm.Core/ExpandedVmHeap.ArrayIdentity.cs)
and the primitive identity allocation, mutation, and bulk-operation paths
confirmed:

- The identity backing link and ownership counts are stored in modeled words.
  The backing descriptor supplies the signed type/policy tag; the expected
  positive type tag is checked before typed access or mutation.
- Snapshots allocate a new two-word identity and increment the protected
  backing count. Ordinary source aliases retain one identity; independent
  snapshots have distinct identities sharing a backing until mutation.
- Exclusive writes update in place. Shared primitive writes build the final
  sparse replacement before publishing the identity's new backing link and
  decrementing the old owner count. Same-value shared writes still detach.
- Failed operations are covered at heap level for logical capacity,
  identifiers, physical frames, fragmentation, and retry. The tests compare
  allocator state, identity/backing topology, values, and counts around
  rejected operations.
- Primitive values have no managed child edges. Managed string arrays keep
  their existing child multiplicity behavior, including duplicate handles.
- The identity kind dictionary is trusted host-side classification metadata.
  Counts and backing links are not mirrored there. This is the current
  correctness-reference implementation, not a claim that the full M1A
  protected provenance/privilege architecture has been delivered.

## HIA dispatch, register, and compatibility audit

The SYS 13 dispatch in `ExpandedVmMachine` preserves the established selector
numbers. Primitive allocation accepts only tags 1–31 and 81 (with managed
string tag 82 routed through the prior string path). HIANEW reads its signed
tag/policy from r3 and stores that signed tag in the protected backing header.
Typed primitive operations use r4 as the expected absolute tag. The typed
heap methods reread and validate the backing descriptor and reject a mismatch
with `BufferTypeMismatch` before they publish a value or perform COW.

The selector cases change only their declared outputs: for example, HIAINFO
returns length/capacity in r2/r3, HIALOAD and HIAPOP return a value in r3,
and constructors/copy/snapshot/slice/concat return an identity in r0.
HIARESERVE and HIASTORE have no result register. The guest tests verify r4
preservation on a valid primitive call, rejection with a mismatched tag, and
string HIAINFO with r4 set to an unrelated value. The full expanded-VM test
group passed. Legacy string selectors and ownership logic remain separate;
no selector or image-format change was introduced.

The generic compiler entry point was added while the older
`CompileWithStringArrayIdentities` method remains a wrapper for compatibility.
VM configuration names and the command-line route retain their historical
string-identity naming. This is a naming compatibility boundary, not a second
primitive selector family.

## Source, interpreter, VM, and NativeAOT semantics

- **Default source profile:** ordinary array initialization, assignment,
  function arguments/returns, and iteration continue to produce independent
  values as specified in [arrays.md](../../docs/arrays.md). TIR tests include
  independent assignment and parameter/return behavior.
- **Opt-in profile:** mutable named bindings may share an identity; immutable
  bindings and `~=` produce independent snapshot identities; explicit
  `:=`, `::=`, `.copy()`, and `.deepCopy()` remain independent copies.
  Function, return, struct, and iteration boundaries retain their established
  value-copy behavior.
- **Interpreter and NativeAOT:** snapshots are eager copies. The NativeAOT
  corpus compares against the TIR interpreter and includes identity/snapshot
  source cases for all 32 primitive types.
- **Expanded v5:** aliases share the identity and snapshots share protected
  backing until COW. Source-to-interpreter and source-to-VM tests check
  observable results across the registered type matrix.
- **Not established:** identical internal allocation, detachment, capacity,
  memory-budget, trap-order, or exhaustion behavior across these targets.
  RV32I, direct native REBEL6, and C11 do not inherit support from source or
  interpreter coverage; use the [target matrix](../../docs/targets.md).

## Growth metrics and comparative research

`GrowthMetrics` intentionally excludes primitive identity reserve calls to
preserve the existing counter definition. The source comment and HIA reserve
test agree: primitive HIARESERVE does not increment legacy `Requests`,
`Failures`, `NoOps`, or `Relocations`. Those counters therefore cannot answer
primitive identity questions such as reserve success/failure rates, number of
detaching relocations, relocated words, or peak staged storage.

This exclusion does limit future comparative research if it relies on that
counter group. It does not block semantic verification or prevent counting
guest selector invocations with a separate trace. Comparative architectural
work needs a versioned primitive identity metric group or a separately
validated trace that reports requests, outcomes, no-ops, relocations,
elements/words copied, temporary logical peak, frame peaks, detachments, and
reclamation. Do not silently fold those values into the historical
`GrowthMetrics` schema or interpret unreported metrics as zero.

Existing growth results are workload-specific:

- The [C4G integer-array study](../../docs/ternary-vm-v5-adaptive-results.md)
  reports adaptive success in 203/360 pressure configurations and fixed-2x
  success in 202/360, with different successful cases. It found no universal
  winner and does not measure primitive HIA identities.
- The independent [D7E-4E4CD model](../d7e-4e4cd/README.md) compares
  analytical growth costs, not host timing. Its recorded 315-row table
  illustrates workload dependence; synthetic multiword cells are test-only.
- No comparative performance or physical cost claim follows from the Phase 4
  verification run.

## Independent differential gap

The repository contains distinct verification levels:

1. D7E-4E2B semantic and architectural workload baselines are independent
   Python models.
2. The D7E-4E4CD deterministic fixture contains 37 scenarios and 628
   operations. The C# adapter replays these against protected-heap methods
   and checks visible values, identity/backing groups, counts, allocations,
   failures, and reclamation.
3. Guest/compiler tests exercise identity behavior through HIA dispatch and
   compiled source. The all-type source cases also run through the
   interpreter; NativeAOT compares generated programs to the interpreter.

The heap adapter does not invoke SYS 13 or the compiler, as its README states.
The source-to-VM and NativeAOT cases are deterministic hand-built fixtures,
not a randomized replay of the independent architectural operations. A
remaining gap is therefore a live above-heap differential driver that feeds
the same generated operations to a supported guest/compiler harness and
checks outcomes, traps, contents, lengths/capacities, identity/backing
groups, reference counts, detachment, allocation/reclamation, and unchanged
state after every rejection. The independent model must remain unchanged
unless a specification discrepancy is independently established.

## Simulator skip

The full suite skipped exactly
[`UnmodifiedSimulatorMatchesResultsAndExpectedTraps`](../../tests/TIR.Tests/Rebel6Rv32CompatBackendTests.cs).
The test reads `TRIAD_R2R_SIMULATOR` and calls `Assert.Inconclusive` when it
is empty; it then uses the configured executable to run emitted assembly and
checks both
`RV32I TEST PASSED` and `REBEL-6 TEST PASSED` markers across scalar, control
flow, memory, and source-array cases. Phase 4 observed
`TRIAD_R2R_SIMULATOR=None`. Thus no external simulator process ran. The
required executable and its matching compatibility behavior remain
unverified; do not convert this skip into a pass or weaken the test.

## Recovered post-M1 roadmap

“Documented” below means present in repository documents, not necessarily
approved implementation scope or completed functionality. Where no
repository plan was found, the entry is explicitly a new recommendation.

| Area | Existing documented direction | Status and separation |
|---|---|---|
| OPT2 | **No OPT2 plan or acceptance definition was found** in the repository roadmap or searched research documents. | New recommendation: recover the author's intended OPT2 milestone and acceptance criteria before scheduling or implementation. Do not substitute Phase 4F or other optimization work for an undocumented OPT2 definition. |
| Comparative benchmarks | [Issue #12](../../docs/roadmap.md) calls for a reproducible research suite; [Phase 4E](../../docs/research-results.md) preserves the 42-configuration baseline; Phase 4F in [roadmap.md](../../docs/roadmap.md) proposes isolated allocator hypotheses; [C4G](../../docs/ternary-vm-v5-adaptive-results.md) records adaptive growth comparisons. | Existing plan/evidence. Any primitive identity comparison needs a distinct metric schema and matched workloads; there is no Phase 4 measurement of HIA COW performance. |
| Numerical computing | [VISION.md](../../VISION.md) names numerical simulation, including biological and neural models, as longer-term demanding testbeds. | Existing research direction, not a scheduled milestone or verified application benchmark. New recommendation: define reproducible workloads and numerical acceptance tests only after the target/runtime contracts stabilize. |
| Complex numbers | No complex-number representation, syntax, ABI, or milestone plan was found in the repository documents. | New recommendation: conduct a design study before implementation; compare component formats, numerical stability, TIR representation, backend support, and independent high-precision oracles without selecting semantics prematurely. |
| Object graphs | [M1A P2](../../docs/ternary-vm-m1a/contract.md) specifies an initial acyclic ownership model; the [TMOM v0.5 proposal](../../docs/tmom-v0.5-protected-ownership-proposal.md) is explicitly for review; [managed-string docs](../../docs/ternary-vm-v5-managed-strings.md) defer general object graphs. | Existing architectural constraints/proposal, not a completed graph feature. New recommendation: treat general graph ownership, cycles, nested edge preflight, and ABI/lifetime integration as a separately approved design checkpoint. |
| System architecture | [VISION.md](../../VISION.md) targets a native three-state processor. The M1A contract defines a future privilege, identity, quota, and grant architecture; [architecture.md](../../docs/architecture.md) describes the current single-program VM and protection boundary. | Existing research direction and M1 acceptance scope. Multi-context kernel privileges, sharing, and quota acceptance remain outstanding; do not imply a completed OS or secure process model. |
| Hardware backends | [docs/roadmap.md](../../docs/roadmap.md) lists RV32I buffers, matching direct-native REBEL6 execution, stack memory/spilling, runtime/aggregate ABI, and float policy for integer-only targets. [VISION.md](../../VISION.md) keeps physical ternary and heterogeneous targets as research directions. | Existing roadmap. REBEL6 assembly/encoding is not native execution; RV32I spill slots do not establish array support; physical device and circuit validation remain future work. |
| Operating-system development | [README.md](../../README.md) states that the VM is headless and single-program and its monitor is not a completed operating system. [VISION.md](../../VISION.md) explicitly does not promise a production OS or ABI. | No OS development roadmap or acceptance criteria were found. New recommendation: defer OS planning until process isolation, privilege transitions, system-call ABI, and device/runtime contracts have approved designs. |

## Reproduction and validation evidence

All commands below were run from the repository root on the Phase 3 baseline.

### Independent Python suites

```sh
python3 -m unittest discover -s verification/d7e-4e2b -p 'test_*.py' -v
# 23 passed

python3 -m unittest discover -s verification/d7e-4e3 -p 'test_*.py' -v
# 19 passed

python3 -m unittest discover -s verification/d7e-4e4cd -p 'test_*.py' -v
# 35 passed

python3 -m unittest discover -s scripts -p 'test_*.py' -v
# 22 passed; the malformed-evidence fixture prints its expected reconciliation
# failure marker, and the test suite ends OK.
```

Total: **99 Python unit tests passed, zero failures**.

The seeded model run:

```sh
python3 verification/d7e-4e4cd/run_verification.py \
  --scenarios 30000 --seed 20260622 \
  --output-dir /tmp/triad-m1d-phase4-d7e4e4cd-20261223
```

Observed: 30,000 randomized scenarios; 16,524 completed operations; 13,476
expected rejections; 3,803 fragmented initial layouts; cleanup/allocation
balance true. Machine-readable outputs were
`/tmp/triad-m1d-phase4-d7e4e4cd-20261223/results.json` and
`/tmp/triad-m1d-phase4-d7e4e4cd-20261223/growth_policy_comparison.csv`.
These are independent model results, not production VM execution or host
timing.

### Focused .NET suites

```sh
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVm'
# 581 passed, 0 failed, 0 skipped

dotnet test tests/TIR.Tests -c Release \
  --filter 'FullyQualifiedName~TriadArrayTests|FullyQualifiedName~StringArraySnapshotTests|FullyQualifiedName~StringArrayBulkMutationTests|FullyQualifiedName~AdaptivePushTests|FullyQualifiedName~FloatArrayGrowthTests|FullyQualifiedName~NativeAotBackendTests'
# 91 passed, 0 failed, 0 skipped
```

### Clean build and full Release regression

```sh
dotnet clean TRIAD.slnx -c Release
dotnet build TRIAD.slnx -c Release
dotnet test TRIAD.slnx -c Release
```

Clean succeeded. The Release build succeeded with **0 warnings and 0 errors**.
The full suite reported:

| Project | Passed | Failed | Skipped |
|---|---:|---:|---:|
| TRIAD.Text.Tests | 13 | 0 | 0 |
| TRIAD.Float.Tests | 52 | 0 | 0 |
| TernaryAlu.Tests | 24 | 0 | 0 |
| TernaryVm.Tests | 910 | 0 | 0 |
| TIR.Tests | 1,058 | 0 | 1 |
| **Total** | **2,057** | **0** | **1** |

The one skipped test and its reason are documented above. `git diff --check`
and final worktree status were run after the Phase 4 documentation edits.

## Outstanding work and proposed release tag

1. Add the above-heap generated differential harness; do not alter the
   independent oracle merely to fit production output.
2. Configure the required external simulator and rerun the skipped
   compatibility differential test.
3. Obtain and document an explicit OPT2 definition before treating it as a
   roadmap item.
4. Keep M1A P3/P4, complete P2/P5, and acceptance probes H–J open until their
   own implementation and evidence requirements are met.
5. Add separate primitive identity instrumentation before any comparative
   HIA reserve/COW cost claims.

Proposed tag: **`research-m1d-d7e-4e4e-verified`**, scoped to the audited
protected primitive-array identity/compiler profile. If approved, it should
point to a separate Phase 4 report commit whose implementation baseline is
the Phase 3 commit above. This is a proposal only. It must not be interpreted
as a tag for completion of all M1 requirements, and no tag was created.
