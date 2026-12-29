# TRIAD shared roadmap

Updated December 28, 2026 (CX6F author acceptance; M1E-A author acceptance; M1E-B author acceptance; M1E-C owning graph foundation; OOP roadmap; M1F-A author acceptance; M1F-B1 author acceptance; M1F-B2 author acceptance; M1G-A author acceptance; M1G-B1 author acceptance; M1G-B2A author acceptance; M1G-B2B author acceptance; M1H-A local quotas and trusted delegation). Historical issue planning baseline: December 10, 2026, commit e1d3e5b. Priorities are recommended sequencing, not deadlines or language-version promises.

Read [VISION.md](../VISION.md) and [CONTRIBUTING.md](../CONTRIBUTING.md). GitHub is the live source for issue status; this document records the work breakdown and dependency order. Do not infer that an open issue is unstarted or that another contributor's branch is available to overwrite.

[Shared vision and tracking issue](https://github.com/actionjdjackson/TRIAD/issues/1).

## Work items

| Issue | Priority | Kind | Depends on |
|---|---|---|---|
| [Reconcile language contracts and publish a backend capability matrix](https://github.com/actionjdjackson/TRIAD/issues/2) | P1 | documentation and conformance | None |
| [Automate portable regression tests and pinned backend validation](https://github.com/actionjdjackson/TRIAD/issues/3) | P1 | validation | None |
| [Specify checked RV32I buffer memory layout and runtime contract](https://github.com/actionjdjackson/TRIAD/issues/4) ([approved contract](rv32-buffer-contract.md)) | P1 | design | None |
| [Implement checked scalar TIR buffers in the shared RV32I emitter](https://github.com/actionjdjackson/TRIAD/issues/5) | P1 | implementation | #4 |
| [Lower source-array copy and mutation operations to the RV32I buffer runtime](https://github.com/actionjdjackson/TRIAD/issues/6) | P2 | implementation | #5 |
| [Establish matching direct-native REBEL6 execution validation](https://github.com/actionjdjackson/TRIAD/issues/7) | P1 | validation | None |
| [Verify native REBEL6 stack memory and implement register spilling](https://github.com/actionjdjackson/TRIAD/issues/8) | P2 | implementation | #7 |
| [Design runtime calls and a typed aggregate ABI beyond bounded inlining](https://github.com/actionjdjackson/TRIAD/issues/9) | P2 | design | #2 |
| [Define float execution policy for integer-only RV32I and REBEL6 targets](https://github.com/actionjdjackson/TRIAD/issues/10) | P2 | design | #2 |
| [Preserve source locations in backend capability errors and runtime traps](https://github.com/actionjdjackson/TRIAD/issues/11) | P2 | implementation | #2 |
| [Create reproducible ternary benchmark and research evidence suite](https://github.com/actionjdjackson/TRIAD/issues/12) | P2 | research | #2 |
| [Measure and improve RV32I spill selection and slot reuse](https://github.com/actionjdjackson/TRIAD/issues/13) | P3 | optimization | #3, #12 |
| [Define a balanced-ternary ALU simulator contract](https://github.com/actionjdjackson/TRIAD/issues/14) ([contract](ternary-alu-contract.md)) | P2 | design | #2 |
| [Implement a correctness-first balanced-ternary ALU simulator](https://github.com/actionjdjackson/TRIAD/issues/15) | P2 | research implementation | #14 |
| [Evaluate packed representations for balanced-ternary trits](https://github.com/actionjdjackson/TRIAD/issues/16) | P2 | research | #12, #15 |

P1 establishes the next foundation; P2 is dependent implementation or subsequent design; P3 is measured optimization. Design issues are not authorization to silently adopt every alternative discussed.

## Suggested sequence

- In parallel: reconcile contracts, automate validation, design RV32I buffer memory, and identify a matching native REBEL6 simulator.
- After the memory decision: implement TIR scalar buffers, then source-array operations. Spill storage alone is not a buffer runtime.
- After matching native execution: verify native load/store and stack semantics, then implement native spills.
- Using the reconciled contracts: design runtime calls/aggregate ABI and integer-target float policy; improve diagnostics and build research workloads.
- Once validation and benchmarks are repeatable: optimize spill selection and slot reuse.
- After contract reconciliation (#2), define the ALU model (#14), then implement the digit-level simulator (#15). Evaluate packed representations (#16) only after the simulator and shared research evidence suite (#12) are available.

External simulator availability may block native execution. Record evidence and the exact dependency; do not schedule around an assumed upstream release date.

## Implemented ternary ALU and processor foundations

The standalone digit-level integer and floating-point ALU, hybrid TIR runner, and encoded TernaryVM are now implemented software research paths. The original sequencing for issues #14–16 is historical; this is not a claim that the corresponding GitHub issues are closed. [ALU contract](ternary-alu-contract.md), [packed host representation evaluation](packed-representation-evaluation.md), and [architecture](architecture.md) distinguish digit semantics from host storage encoding and hardware. No official universal packed host encoding or physical implementation is selected by the evaluation.

## TRIAD virtual processor research milestones

| Phase | Status | Evidence / deliverable |
|---|---|---|
| 3A–3D | Implemented | [Ownership analysis](tir-ownership-analysis.md), [last use](ternary-vm-last-use.md), [reference slot reuse](ternary-vm-reference-spill-reuse.md) |
| 3E | Implemented | Compact references, text, buffers, field routing and [research suite](ternary-vm-research-suite.md) |
| 4A–4B | Implemented | [Packed metadata specification](ternary-packed-allocator-v1.md) and [codec](ternary-packed-allocator-codec.md) |
| 4C | Implemented and tested | [Differential tests](ternary-packed-allocator-differential.md) and [VM integration](ternary-packed-allocator-vm.md) |
| 4D.1–3 | Implemented and measured | Metadata memory, algorithm and ALU profiles |
| 4E.1–3 | Baseline completed | 42 configurations, 840 timing samples, 21 same-image equivalence and 21 packed reconciliation passes |
| 4E.4 | Analysis completed | [Research results](research-results.md) and [technical report](../TRIAD_Phase4E_Technical_Research_Report.pdf) |
| 4E.5 | Documentation consolidation | Overview updates; specification, contributor-policy and citation audits remain separate |
| 4F | Proposed next | Controlled allocator optimization |
| 5 | Research objective | Hardware-assisted memory management and eventual native three-state processor |

### Phase 4F — proposed controlled experiments

| Stage | Hypothesis / change | Acceptance evidence |
|---|---|---|
| 4F.1 | Reuse validated descriptor in size queries | Save three reads and one decode per successful size query where the redundant read exists |
| 4F.2 | Selective structural-word reads | Reduce unnecessary field routing without weakening required validation |
| 4F.3 | Reduce repeated diagnostic work | Preserve observable heap statistics, traps and accounting |
| 4F.4 | Improve live-word/span lookups | Preserve bounds and allocation protection |
| 4F.5 | Reduce initialization work | Maintain inactive-slot and reset invariants or explicitly revise the contract |
| 4F.6 | Reduce descriptor movement | Preserve ordering, partition, coalescing and identity |
| 4F.7 | Evaluate metadata provisioning | Bound capacity, failure behavior and storage costs for arbitrary supported heaps |
| 4F.8 | Repeat complete research matrix | Compare against the archived Phase 4E baseline; retain drift warnings |

These are hypotheses, not approved implementation details or measured savings. Make one bounded change at a time, run relevant differential and VM integration tests, reconcile updated profiles, and preserve baseline artifacts. Revise verification identities explicitly if the representation changes. Do not infer physical cycles or energy from logical counts.

Phase 5 should use these measurements to motivate candidate field-routing, metadata arithmetic and memory-control hardware. Evaluate device/circuit feasibility, timing, area, energy and architectural trade-offs separately. Heterogeneous targets require explicit capabilities and interoperation contracts, not implicit fallbacks.

## Complex-number research track

[CX1](complex-numbers-cx1.md) is approved. The CX2 scalar library and
[verification vectors](../verification/cx2/README.md) can run alongside M1D.
[CX3 and CX4](complex-cx3-cx4.md) support source and interpreter execution. [CX5A](complex-cx5a-nativeaot.md) adds NativeAOT scalar lowering (author reported all Mac tests passed). [CX5B1](complex-cx5b1-alu.md) implements the standalone digit-level complex ALU. [CX5B2](complex-cx5b2-vm.md) implements raw complex arithmetic in explicitly versioned expanded-v6 images. [CX5B3](complex-cx5b3-compiler.md) lowers source/TIR complex scalars to explicit expanded-v6 images. [CX6A](complex-cx6a-storage-proposal.md) records the approved multiword array contract and model. [CX6B](complex-cx6b-protected-heap.md) implements protected heap pair storage, indexed mutation and snapshots with no guest exposure. [CX6C](complex-cx6c-mutations.md) completes width-aware heap growth, copying and bulk operations; [CX6D](complex-cx6d-guest.md) connects all existing HIA selectors to the protected pair heap under the v6 identity capability. [CX6E1](complex-cx6e1-source-tir.md) implements typed source/TIR complex arrays and interpreter/NativeAOT lowering. [CX6E2](complex-cx6e2-compiler.md) connects both source profiles to the protected v6 pair-storage ABI. [CX6F](complex-cx6f-acceptance.md) completes the bounded verification package; the author reported a passing Apple Silicon acceptance run. CX7–CX8 remain deferred.

| Stage | Evidence required |
|---|---|
| CX1 | Record representation, rounding, exceptional values and type decisions. |
| CX2 | Verify scalar arithmetic with an independent numerical oracle. |
| CX3 | Validate constructor syntax, type checking and diagnostics. |
| CX4 | Specify typed TIR operations and test interpreter results. |
| CX5A | Compare exported NativeAOT scalar programs against the interpreter and independent oracle; verify actual Apple Silicon execution. |
| CX5B1 | Implement and independently verify digit-level complex arithmetic, metrics and workspace bounds. |
| CX5B2 | Approve then implement raw guest instruction capability, pair register contract and result metadata. |
| CX5B3 | Integrate expanded-memory VM compiler lowering and differential execution. |
| CX6A | Approved multiword storage/pair-service contract and independent model. |
| CX6B | Width-aware protected heap allocation, load/store, snapshots, reclamation and direct heap differential. |
| CX6C | Width-aware heap growth, reserve, push/pop, copies, slices/concat, bulk transactions and differential verification. |
| CX6D | V6 identity-gated guest services, pair ABI and independent guest replay. |
| CX6E1 | Typed source/TIR complex arrays, eager interpreter/NativeAOT snapshots and host budgets. |
| CX6E2 | Expanded-v6 compiler lowering with protected pair storage and lifetime handling. |
| CX6F | Independent generated source oracle, compiled resource/lifetime transactions, documentation; author reported passing Mac acceptance. |
| M1 closure (recommended after CX6) | Resume outstanding M1A P2–P5 and H–J requirements and external simulator verification before CX7/CX8. |
| CX7 | Define accuracy and branch conventions for magnitude, phase and transcendental functions. |
| CX8 | Publish reproducible numerical workloads with correctness thresholds and separate cost metrics. |

After CX6F acceptance, resume M1 closure at the
[M1D V1 above-heap replay](../verification/m1d-v1/generate_workloads.py), which
was added after the [Phase 4 report](../verification/m1d-completion/REPORT.md)
and passed on the author’s Mac. Do not repeat that completed harness as if it
were unimplemented. Inventory P2/P5 and H–J against the
[frozen architecture contract](ternary-vm-m1a/contract.md), identify evidence
gaps and prioritize the external simulator test, privilege/fault/service
boundaries (P3), delegation/sharing/quotas (P4), and compatibility evidence
(P5). Do not introduce new privilege selectors or ABI without approval.
Keep OPT2 undefined until explicitly scoped and do not start OS development
or CX7/CX8 by treating CX6F as completion of M1.

## M1 resumption — protected kernel foundation

[M1E-A](ternary-vm-m1e-a.md) records the reconciled frozen-contract audit
and implements the isolated P2 local-slot and provenance foundation. It
preserves the current v1–v6 execution paths; the new assembly is not an
executable M1 implementation. The author reported passing M1E-A.
[M1E-B](ternary-vm-m1e-b.md) adds the private backing-lifetime arena, kernel
pins, checked relocation and reclamation (author reported passing).
[M1E-C](ternary-vm-m1e-c.md) adds protected owning fields, transactional
retaining stores, acyclic graph checks and pin-aware cascading reclamation
(author-side acceptance not separately reported).
[M1F-A](ternary-vm-m1f-a.md) adds isolated private two-level address
translation, rights, configurable global page commitments, demand-zero
frames and atomic cross-page copies (author reported passing).
[M1F-B1](ternary-vm-m1f-b1.md) connects protected managed lifetimes and
scalar payloads to the same page root/global budget (author reported
passing). [M1F-B2](ternary-vm-m1f-b2.md) adds protected stack/guard
transactions, tagged spills and strict M1-only loader activation.
[M1G-A](ternary-vm-m1g-a.md) adds protected modes, register banks,
scheduling and non-nested precise service/fault frames.
[M1G-B1](ternary-vm-m1g-b1.md) binds the existing integer instructions
and the first approved family-6 service, CopyWords (4375). Family 5
is occupied; family 6 is separate from earlier profiles.
The author reported M1G-B1 passing on macOS.
[M1G-B2A](ternary-vm-m1g-b2a.md) adds both scalar FLOAT formats and a
standalone M1-only runner (author accepted and approved the next ABI).
[M1G-B2B](ternary-vm-m1g-b2b.md) binds eight reviewed guest services
for owned raw extents and reference-free word objects (author reported passing).
[M1H-A](ternary-vm-m1h-a.md) enforces local mapping limits, explicit
delegation and supervisor ceilings through trusted controls. The guest
AssignQuota service is bound in [M1H-B](ternary-vm-m1h-b.md) at 4384. [M1I-A](ternary-vm-m1i-a.md) adds kernel-managed shared buffers.
[M1I-B](ternary-vm-m1i-b.md) binds guest grant, acceptance, release,
revocation and publication services (author reported passing).
[M1J-A](ternary-vm-m1j-a.md) adds the sparse protected store and
packed page and object codecs (author reported passing).
[M1J-B](ternary-vm-m1j-b.md) adds selectable live modeled translation,
backing lifetimes and page traffic checks. [M1J-C1](ternary-vm-m1j-c1.md)
connects slots, descriptors, owner counts, pins and owning fields.
[M1J-C2](ternary-vm-m1j-c2.md) adds quota, delegation, grant and sequence
records. [M1J-C3](ternary-vm-m1j-c3.md) adds execution state, saved
service frames and stack tags. [M1J-D](ternary-vm-m1j-d.md) compares
four guest traces across both implementations and profiling settings.
[M1J-E](ternary-vm-m1j-e.md) checks P5 executable isolation, legacy
behavior and paired timing. [M1J-F](ternary-vm-m1j-f.md) implements
supervisor-requested private placement and subordinate collection.
The [final Mac run](ternary-vm-m1-acceptance.md) completes the M1
research checkpoint. External simulator validation remains separate.

## Object-oriented programming research track

The author approved adding an [OOP roadmap](oop-roadmap.md). It builds on
M1E-C's graph ownership foundation without changing the semantics of
existing value types or requiring class support for the initial OS. OOP1–7
are proposed design and implementation gates, not implemented language
features. Source syntax, type identity, weak references, cycles, dispatch
and inheritance need separate decisions.

## Shared completion rules

Each issue contains acceptance criteria, validation requirements, and non-goals. Claim a bounded scope/branch when authorized to post, link the PR, and report test revisions, results, failures, and skips. Keep language support, TIR support, assembly acceptance, and native execution distinct.

This roadmap deliberately does not reopen completed scalar spilling, type/SSA validation, bool short-circuiting, value structs, or protocol specialization as new work. Existing features can still receive regression fixes. Struct inheritance, dynamic dispatch, new target families, and a package manager require separate decisions.
