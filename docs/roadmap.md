# TRIAD shared roadmap

Updated December 26, 2026 (CX1 decisions and CX2 reference arithmetic). Historical issue planning baseline: December 10, 2026, commit e1d3e5b. Priorities are recommended sequencing, not deadlines or language-version promises.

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
CX3–CX8 are planned. The source compiler does not yet accept complex types.

| Stage | Evidence required |
|---|---|
| CX1 | Record representation, rounding, exceptional values and type decisions. |
| CX2 | Verify scalar arithmetic with an independent numerical oracle. |
| CX3 | Validate constructor syntax, type checking and diagnostics. |
| CX4 | Specify typed TIR operations and test interpreter results. |
| CX5 | Compare supported VM and NativeAOT scalar paths and test rejection elsewhere. |
| CX6 | Approve multiword storage and verify array mutation, snapshots and rollback. |
| CX7 | Define accuracy and branch conventions for magnitude, phase and transcendental functions. |
| CX8 | Publish reproducible numerical workloads with correctness thresholds and separate cost metrics. |

## Shared completion rules

Each issue contains acceptance criteria, validation requirements, and non-goals. Claim a bounded scope/branch when authorized to post, link the PR, and report test revisions, results, failures, and skips. Keep language support, TIR support, assembly acceptance, and native execution distinct.

This roadmap deliberately does not reopen completed scalar spilling, type/SSA validation, bool short-circuiting, value structs, or protocol specialization as new work. Existing features can still receive regression fixes. Struct inheritance, dynamic dispatch, new target families, and a package manager require separate decisions.
