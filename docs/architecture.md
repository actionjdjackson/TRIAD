# TRIAD architecture

TRIAD is a ternary-first language, virtual processor and hardware–software co-design research platform. It keeps source-language meaning independent of target implementation:

```text
TRIAD source --parse/bind/lower--\
Textual TIR --parse--------------+--> typed TIR --validate--> validated TIR
Public IR API -------------------/                            |
                                                              +--> reference interpreter
                                                              +--> hybrid digit-level ALU runner
                                                              +--> TernaryVM compiler / encoded image
                                                              +--> MacOS_ARM64 C11 / NativeAOT
                                                              +--> shared RV32I emitter
                                                              +--> direct native REBEL6 emitter
```

## Source and binding

The source frontend parses modules, resolves names and imports, binds types and
algebra operators, and lowers the statically resolved program to typed SSA TIR.
Bounded inlining is used for source-level helper calls; it does not create a
general runtime-call ABI. Source arrays retain value-copy behavior, while TIR
buffer handles can alias. See the [language contract](language-spec.md),
[array semantics](arrays.md), and [buffer contract](rv32-buffer-contract.md).

TIR can also be created through the public IR API or parsed from textual `.tir`.
The source frontend and textual TIR parser converge on the same validation and
execution layers.

## Validation and reference execution

`TirValidator` checks instruction signatures, types, control-flow edges,
dominance, SSA definitions, and terminators, then returns a validated snapshot.
The interpreter executes validated TIR with checked arithmetic, traps, and
instruction, memory, and allocation budgets. `triad run` uses this interpreter;
a source `@target` annotation does not cause `run` to launch a machine simulator.

Backends consume validated TIR and reject unsupported lowered operations before
emission. A target limitation must not change source semantics or silently select
another backend.

## Backend routes

- **MacOS_ARM64:** the C11/Clang route handles a restricted scalar and typed-TIR
  buffer subset. NativeAOT handles richer programs, including floats, text,
  source arrays, and output. Both routes have host execution tests.
- **RV32I:** `@target(RV32I)` and the R2R compatibility harness share
  `Rv32Emitter`. The compatibility harness adds an interpreter oracle and runs
  generated RV32I input through the pinned RV32I-to-REBEL6 tools; its execution
  evidence is indirect and is not direct native REBEL6 execution.
- **Native REBEL6:** `NativeRebel6Backend` emits Workbench-ISA assembly directly.
  Assembly and encoding round trips are validated, but execution on the matching
  native simulator remains unverified.

The exact per-feature limits and evidence are maintained in the
[target capability matrix](targets.md#current-capability-matrix). Emission,
assembly acceptance, and execution are separate validation claims.

## ⚙️ Digit-level execution

The [standalone ALU](ternary-alu-contract.md) operates on balanced trit vectors with explicit arithmetic algorithms. `tools/TernaryAlu.Runner` executes validated TIR through the interpreter with selected integer and floating-point arithmetic delegated to that ALU. It is not an encoded-instruction processor. Exact numerical reference paths and differential tests remain independent correctness oracles. Host conversion and orchestration remain binary software; digit-level algorithm metrics are not physical cycles.

## 🗃️ Encoded virtual processor and memory

`tools/TernaryVm` compiles supported source/TIR or assembles machine code into images executed by `tools/TernaryVm.Core`. Both use the same encoded machine model, with 27-trit instructions and data words, nine writable GPRs, separate PC/SP/status, and 4,096 guest RAM words. The headless, single-program VM uses checked integer arithmetic, F27 (`tf<21,6>`) floating point, and [trit-field instructions](ternary-vm-trit-fields.md). This is a narrower execution envelope than the language and standalone ALU. The original [VM contract](ternary-vm-contract.md) must be read with later extensions.

The memory architecture includes [UTF-9T](utf9t-v0.1.md), [extended text](ternary-vm-extended-text.md), [typed scalar buffers](ternary-vm-buffers.md), [managed heap](ternary-vm-managed-heap.md), generation-tagged [compact references](ternary-vm-compact-references.md), and compact [text](ternary-vm-compact-text.md) and [buffer](ternary-vm-compact-buffer.md) monitor services. Ownership analyses, [last-use reclamation](ternary-vm-last-use.md), and [reference slot reuse](ternary-vm-reference-spill-reuse.md) guide lowering. Source value-copy semantics and TIR aliasing remain distinct. Monitor calls are atomic at the VM instruction boundary, not necessarily constant-cost hardware operations.

The original allocator remains the default; `--packed-allocator` selects a second implementation of the same allocator interface. Its authoritative metadata is a separate modeled store of 27-trit words: 16 global words and a dense address-ordered table of three-word descriptors. First-fit search, splitting, coalescing, reference counts and generation checks maintain allocation identity. See the [metadata specification](ternary-packed-allocator-v1.md) and [integration contract](ternary-packed-allocator-vm.md). Compact guest references and packed allocator metadata are independent choices. The protection model is not a general security or privilege-isolation boundary.

## 📊 Research instrumentation and evidence

```mermaid
flowchart TD
    S[Source / textual TIR / IR API] --> V[Validated typed SSA TIR]
    V --> I[Reference interpreter]
    V --> H[Hybrid TIR runner]
    V --> B[VM compiler]
    A[Assembly] --> E[Encoded image]
    B --> E
    H --> L[Digit-level ALU]
    E --> M[27-trit virtual processor]
    L --> M
    M --> R[Guest RAM and monitor]
    R --> P[Original or packed allocator]
    M --> Q[Guest profile]
    P --> T[Packed metadata profiles]
    Q --> U[Research suite]
    T --> U
    M --> W[Separate host benchmark]
    W --> U
```

The [guest profile](ternary-vm-work-profiling.md), [metadata memory](ternary-packed-allocator-memory-profile.md), [algorithm](ternary-packed-allocator-algorithm-profile.md) and [ALU](ternary-packed-allocator-alu-profile.md) profiles distinguish logical work from [host performance](ternary-vm-host-benchmark.md). Profiled and unprofiled runs are separate by default. The [research suite](ternary-vm-research-suite.md) verifies same-image guest reports and reconciles packed counters; [research results](research-results.md) summarize the archived baseline. Original allocator metadata traffic is unavailable, not zero.

## 🔬 Physical and heterogeneous research boundary

The software stack supports experiments for a future native three-state processor. Device models, circuit timing, area, energy, memory technology, privilege mechanisms and multi-radix interoperation remain separate research problems. No fabricated processor, cycle-accurate model, or universal backend support is claimed. See [VISION](../VISION.md) and the [roadmap](roadmap.md).
