# TRIAD shared roadmap

Planning baseline: December 10, 2026, commit e1d3e5b. Priorities are recommended sequencing, not deadlines or language-version promises.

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
| [Define a balanced-ternary ALU simulator contract](https://github.com/actionjdjackson/TRIAD/issues/14) ([draft contract](ternary-alu-contract.md)) | P2 | design | #2 |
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

## Proposed research direction: ternary ALU simulation

This is a research proposal, not a current backend capability, language contract,
or approved storage encoding. Its work is tracked by [the ALU contract](https://github.com/actionjdjackson/TRIAD/issues/14),
[the digit-level simulator](https://github.com/actionjdjackson/TRIAD/issues/15),
and [packed-representation evaluation](https://github.com/actionjdjackson/TRIAD/issues/16).
The integer model and its separate digit-level floating-point extension are
specified in [the ALU contract](ternary-alu-contract.md). The float ALU remains
simulator research, not a target capability.
The goal is to simulate ALU algorithms that operate on balanced-ternary digits and
carry rules directly, rather than only applying ternary range checks to
binary-backed arithmetic.

Suggested stages:

1. Define the ALU model and operation contract: trit full-adder behavior,
   carry propagation, signed fixed-width overflow, comparisons, and candidate
   multiplication/division algorithms. Identify which behaviors are language
   semantics and which are simulator details.
2. Implement a correctness-first digit-level simulator. Compare results and
   traps against the exact interpreter, using exhaustive small-width tests,
   boundary cases, and reproducible generated cases.
3. Evaluate packed representations independently. The [issue #16
   evaluation](packed-representation-evaluation.md) compares two bits per trit
   (`-1 = 10`, `0 = 00`, `+1 = 01`, `11` reserved) with an unpacked
   byte-per-trit baseline. It records storage and conversion evidence without
   selecting an official encoding or implementing packed arithmetic.
4. Only after correctness is established, compare the simulator and packed
   operations with existing binary-backed implementations using reproducible
   workloads and clearly labeled operation counts, memory use, and measured
   timing. SIMD mappings, REBEL6 comparison, and hardware-oriented co-design
   are later experiments, not assumed outcomes.

Keep the first simulator independent of existing target behavior. Do not add a
`--representation` option or claim performance, native ternary execution, or
hardware validation until a separate design and evidence support those claims.

## Shared completion rules

Each issue contains acceptance criteria, validation requirements, and non-goals. Claim a bounded scope/branch when authorized to post, link the PR, and report test revisions, results, failures, and skips. Keep language support, TIR support, assembly acceptance, and native execution distinct.

This roadmap deliberately does not reopen completed scalar spilling, type/SSA validation, bool short-circuiting, value structs, or protocol specialization as new work. Existing features can still receive regression fixes. Struct inheritance, dynamic dispatch, new target families, and a package manager require separate decisions.
