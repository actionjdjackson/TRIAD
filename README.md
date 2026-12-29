# TRIAD

**A ternary-first programming language, virtual processor, and hardware–software co-design research platform.**

TRIAD explores balanced ternary as a foundational computing architecture, not merely a numerical representation. It connects a statically typed source language, a validated SSA intermediate representation (TIR), compiler backends, digit-level arithmetic simulation, and an executable 27-trit virtual processor.

The long-term objective is a cohesive computing ecosystem that can execute on physical three-state logic hardware while retaining well-defined semantics across conventional and heterogeneous computing platforms.

> **Research status — December 12, 2026:** TRIAD has an implemented software ALU and virtual processor, managed ternary memory, and a verified experimental baseline through Phase 4E.4. Physical three-state circuitry, a fabricated processor, and universal backend feature parity are not yet demonstrated.

[Vision](VISION.md) · [Architecture](docs/architecture.md) · [Roadmap](docs/roadmap.md) · [Language specification](docs/language-spec.md) · [Contributing](CONTRIBUTING.md)

> **Complex-number checkpoint — December 27, 2026:** CX1–CX6 implement first-class complex numbers and homogeneous complex arrays in the interpreter, NativeAOT route and explicitly enabled expanded-v6 VM. See the [CX6F acceptance report](docs/complex-cx6f-acceptance.md) for evidence and platform gates. The remaining M1 architecture and external simulator requirements are not closed by this checkpoint.
>
> **Protected M1 research checkpoint — December 27, 2026:** The isolated [M1 runner](docs/ternary-vm-m1g-b2b.md) executes encoded integer and scalar floating-point programs with private paged memory, linear raw extent receipts, and owned reference-free word objects through its protected guest-service boundary. This is a distinct reference executable, not yet a TRIAD source compilation target or an operating system. Expanded-v5/v6, legacy support and the remaining M1 requirements are separate.

## Research pillars

| Pillar | Focus |
| --- | --- |
| 💻 **Ternary-first programming** | Readable typed source, three-way decisions, explicit algebras, and portable semantics. |
| ⚙️ **Ternary processor architecture** | Digit-level integer and floating-point ALUs, encoded instructions, registers, and trit-field routing. |
| 🗃️ **Ternary memory architecture** | Word-addressed memory, UTF-9T, compact handles, ownership, and packed allocator metadata. |
| 📊 **Empirical hardware–software co-design** | Reference execution, differential testing, architectural instrumentation, and reproducible experiments. |
| 🔬 **Physical and heterogeneous computing** | Future native three-state circuits and explicitly defined cooperation between different computational radices. |

See [VISION.md](VISION.md) for the research questions, principles, and development direction.

## Architecture at a glance

```mermaid
flowchart TD
    S[TRIAD source] --> F[Frontend and semantic analysis]
    F --> T[Validated typed SSA TIR]
    T --> I[Reference interpreter]
    T --> H[Hybrid ALU runner]
    T --> B[Target-specific backends]
    H --> A[Digit-level ternary ALU]
    B --> V[27-trit VM backend]
    B --> C[Conventional and REBEL6 paths]
    V --> E[Encoded executable image]
    AS[Assembly source] --> E
    E --> M[TernaryVM]
    A --> M
    M --> R[Registers, RAM, monitor and managed heap]
    R --> P[Guest and metadata profiling]
    P --> Q[Reproducible research experiments]
    Q -. informs .-> N[Future physical ternary hardware]
```

The reference interpreter is a semantic oracle. The hybrid ALU runner routes selected TIR operations through digit-level models; the VM instead fetches and executes its own encoded instruction words. These are distinct execution paths. The C# implementation runs on conventional binary hosts; the ternary architecture is modeled in software.

## Implemented foundations

### Language and intermediate representation

- Distinct `bool`, numerical `trit`, `ti<N>` (1–256 trits), and `tf<P,E>` types, with explicit checked conversions and documented rounding.
- First-class `complex` (two `tf<18,9>` components) and `complexp` (two `tf<21,6>` components), imaginary literals, arithmetic, equality, conjugation, component access, squared magnitude and typed arrays; explicit backend capabilities apply.
- Three-way comparison (`<=>`), polarity branching, lazy three-way source expressions, and lexical algebra selection.
- Functions, modules, exported typed constants, nominal enums, arrays, immutable text, value structs, methods, and statically resolved protocols within the documented frontend subset.
- Inclusive and half-open integer range loops and snapshot-based for-each loops; explicit shallow and deep copies of primitive arrays and string arrays via `:=`, `::=`, `.copy()` and `.deepCopy()`. Ordinary array assignment still copies storage.
- Typed SSA TIR with control-flow, dominance, block-argument, type and operation validation; bounded reference execution and explicit runtime traps.
- Compiler analyses for ownership, last use, moves, and spill-slot reuse on the applicable VM paths.

See the [language specification](docs/language-spec.md), [TIR specification](docs/tir-spec.md), [textual TIR syntax](TIR-SYNTAX.md), [algebras](docs/algebras.md), and [conformance audit](docs/v0.3-conformance.md). Historical drafts and prototype milestones are not current feature guarantees.

### Digit-level ternary ALU

`tools/TernaryAlu` implements balanced-ternary arithmetic on digit vectors and explicit carries instead of delegating core arithmetic to host big-integer operations. The reference interpreter and exact numerical libraries provide comparison oracles.

The research model includes integer arithmetic and comparisons, digit-level floating-point arithmetic, and field extraction/insertion and packing. The standalone integer model covers widths from 1 to 256 trits; the VM has its own narrower architectural envelope. `tools/TernaryAlu.Runner` provides hybrid TIR execution. Packed host representations are evaluated separately from the digit-vector semantics.

See [ALU contract](docs/ternary-alu-contract.md), [field operations](docs/ternary-alu-trit-fields.md), [floating point](docs/floating-point.md), and [packed representation evaluation](docs/packed-representation-evaluation.md).

### TernaryVM

| Component | Current software architecture |
| --- | --- |
| Data and instruction words | 27 balanced trits |
| General-purpose registers | Nine writable registers, `r0`–`r8`; separate PC, SP and status |
| Guest RAM | 4,096 word-addressed words |
| Integer execution | Checked arithmetic and encoded instruction execution through the ALU |
| Floating-point execution | F27 (`tf<21,6>`) operations within VM backend limits |
| Field routing | Encoded extraction and insertion instructions, plus shared packing operations |
| Text | UTF-9T Unicode encoding, three 9-trit units per word |
| Aggregates | Supported typed buffers and compact-buffer monitor operations |
| Managed memory | Generation-tagged handles, reference counting, pinned allocations, reclamation and live-memory protection |
| Allocation metadata | Optional packed allocator with 81-trit descriptors in separate protected modeled storage |
| Research instrumentation | Guest counters, protected metadata memory traffic, allocator algorithms, logical ALU work and independent host timing |

The table describes the original compact VM profile. Expanded-v5/v6 provide separately versioned managed memory; v6 additionally supports two-word complex arithmetic and protected pair arrays with an explicit array-identity capability. See [the VM contract](docs/ternary-vm-contract.md) and [complex VM compiler](docs/complex-cx6e2-compiler.md).

The VM is headless and single-program. Monitor services currently implement runtime operations such as allocation, text and buffer handling; they are not a completed operating system or a physical hardware implementation.

### Packed ternary metadata

The optional packed allocator stores authoritative metadata in 27-trit words rather than a host object graph of allocation descriptors. Each descriptor occupies three words:

```text
W0: address(8) | length(8) | state(1) | reference-low(10)
W1: generation-low(27)
W2: generation-high(13) | reference-high(10) | reserved(4)
```

The diagram lists fields from least to most significant trit within each word. Multiword counters use centered-residue limbs. The allocator maintains a dense address-ordered descriptor table, first-fit allocation and coalescing, with 16 global metadata words. Both original and packed allocators implement the same VM-facing contract. Compact guest handles and packed allocator metadata are separate design choices.

See [metadata specification](docs/ternary-packed-allocator-v1.md), [codec](docs/ternary-packed-allocator-codec.md), [allocator integration](docs/ternary-packed-allocator-vm.md), and [differential tests](docs/ternary-packed-allocator-differential.md).

## Execution targets

| Path | Status and boundary |
| --- | --- |
| Reference TIR interpreter | Executable semantic reference for the implemented source/TIR subset. |
| Hybrid ALU runner | Executes validated TIR with selected operations delegated to digit-level models. |
| TernaryVM | Executes encoded 27-trit images from assembly or the supported TRIAD/TIR compiler subset. |
| Apple Silicon | Native ARM64 host execution via documented C11/LLVM and NativeAOT paths; not native ternary hardware. |
| RV32I / REBEL6 compatibility | Shared RV32I emitter and configured compatibility simulator harness for the supported subset. |
| Direct native REBEL6 | Assembly emission and encoding validation for the pinned ISA; matching direct-native execution is not established by the Phase 4E baseline. |

Target support is deliberately not universal. An accepted source program need not be supported by every backend. See [target contracts](docs/targets.md), [RV32I consolidation](docs/rv32-consolidation.md), [native backend](NATIVE-BACKEND.md), and the [VM contract](docs/ternary-vm-contract.md) together with its later extensions. Assembly acceptance is not execution evidence; skipped simulator tests are not passes.

## Quick start

Requires the .NET 10 SDK. Run from the repository root. Restore may require NuGet access or cached packages.

```sh
dotnet build TRIAD.slnx -c Release
dotnet test TRIAD.slnx -c Release
```

### Run TRIAD source

```triad
func main() -> ti<12> {
    let state: trit = 10 <=> 20;
    var result: ti<12> = 0;
    if state {
        -=> result = 7;
        +=> result = 9;
    } else {
        result = 8;
    }
    return result;
}
```

This existing example returns `7 : ti<12>`. Ordinary trit conditions activate on either nonzero polarity; numerical `-1` is not Boolean false.

### Optional entry points

TRIAD supports executable top-level statements without
requiring an explicit `main()` function. Implicit entry
points are statically typed and lower to the same typed
TIR representation as explicit entry points.

    let a: ti<12> = 10
    let b: ti<12> = 20
    return a <=> b

This program returns `-1 : trit`.

Top-level variables are local to the implicit entry point.
Module-level constants and helper functions can accompany
either entry-point form.

See [Optional entry points](docs/optional-entry-points.md)
for the complete language semantics.

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/polarity.triad
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/sum.triad
```

The sum example returns `55 : ti<12>`.

### Execute textual TIR

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/factorial.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/sum.tir --check
```

### Compile and execute a ternary machine image

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/sum-countdown.triad -o /tmp/sum.tvm --tir-max-steps 1000
dotnet run --project tools/TernaryVm -c Release -- run /tmp/sum.tvm --max-steps 10000
```

Expected result: `6`.

### Exercise digit-level floating-point execution

```sh
dotnet run --project tools/TernaryVm -c Release -- assemble examples/ternary-vm/float-thirds.asm -o /tmp/float-thirds.tvm
dotnet run --project tools/TernaryVm -c Release -- run /tmp/float-thirds.tvm
```

This example computes rounded ternary thirds, adds them and converts the sum to integer 1. F27 is a VM format, not a change to the source default `tf<18,9>`.

### Profile a managed-memory workload

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/buffer-copy-stress.tir -o /tmp/triad-copy.tvm --compact-buffer --tir-budget 5000000
dotnet run --project tools/TernaryVm -c Release -- run /tmp/triad-copy.tvm --max-steps 30000000 --packed-allocator --profile
```

The original allocator remains the default. Select `--packed-allocator` explicitly for protected metadata measurements. Guest output and diagnostic profiling reports are emitted separately.

## Language benchmarks

The [six-language methodology](docs/language-benchmark-methodology.md) defines source measurements and equivalence checks. The [shared benchmark suite](benchmarks/README.md) covers TRIAD, C++20, Python, Rust and Swift across 14 lessons and 47 presets. It includes standalone programs, execution checks and reproducible source measurements.

## Research results: Phase 4E baseline

The December 2026 baseline evaluated **7 workloads × 3 compiler modes × 2 allocators**, with 15 warmups and 20 measured trials per configuration (42 configurations, 840 timing samples). All 21 same-image allocator pairs passed parsed guest-profile equivalence; all 21 packed profiles passed metadata reconciliation. Earlier allocator differential testing exercised 100,000 seeded iterations.

The strongest measured benefit is in compact-buffer copy stress, comparing compiler modes **within the packed allocator**:

| Metric | Paired references | Compact buffer | Change |
| --- | ---: | ---: | ---: |
| Guest instructions | 888,411 | 65,062 | 92.68% fewer |
| Guest RAM transfers | 1,258,636 | 365,216 | 70.98% fewer |
| Protected metadata transfers | 1,331,820 | 151,899 | 88.59% fewer |
| Combined logical transfers | 2,590,456 | 517,115 | 80.04% fewer |
| Median host execution | 277.3784 ms | 20.8330 ms | 13.31× faster |

The opposite trade-off appears in last-use stress: compact references reduce guest transfers by 5.35% but increase combined guest and protected metadata transfers from 77,595,053 to 87,595,100 (12.89%). The research objective is to discover these trade-offs, not assume ternary superiority.

These are workload-specific logical measurements and ARM64 C# simulator timings, not measured ternary hardware cycles, energy or area. Original allocator metadata is unmeasured, not zero. Two buffer-traversal timing series showed drift and warrant replication.

Baseline revision: `43175b62f8977185ebb74cf9c4fdb1815194d242`. The Phase 4E technical report *Packed Ternary Heap Metadata: Architecture, Instrumentation and Empirical Evaluation* (TR-2026-01) documents the results and limitations; it is an author-review research report, not a peer-reviewed publication.

### Reproduce the experiment

Requires Python 3.9+, Git and .NET 10. Start with a clean checkout and a new output directory outside the repository.

```sh
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
python3 scripts/benchmark-triad.py --allocator both --tiered enabled --warmup 15 --trials 20 --output /tmp/triad-phase4E-baseline
```

The runner preserves `environment.json`, `results.json`, `summary.csv`, `trials.csv`, `metadata-operations.csv`, `verification.json`, `status.json`, raw logs, executable images and source provenance. Host timings are unprofiled by default; logical profiling is separate. Review logs for local paths or sensitive information before sharing.

See the [research suite](docs/ternary-vm-research-suite.md), [guest work profile](docs/ternary-vm-work-profiling.md), [metadata memory profile](docs/ternary-packed-allocator-memory-profile.md), [algorithm profile](docs/ternary-packed-allocator-algorithm-profile.md), and [ALU profile](docs/ternary-packed-allocator-alu-profile.md).

## Repository map

| Location | Responsibility |
| --- | --- |
| `src/TRIAD.Compiler`, `src/TRIAD.Cli` | Source frontend, lowering and command-line tools |
| `src/TIR.Core`, `src/TIR.Text`, `src/TIR.Interpreter` | Typed IR, validation, parser and reference execution |
| `src/TRIAD.Float`, `src/TRIAD.Text` | Numerical and text reference representations |
| `tools/TernaryAlu`, `tools/TernaryAlu.Runner` | Digit-level ALU and hybrid integration |
| `tools/TernaryAlu.PackedResearch` | Host packed-representation experiments |
| `tools/TernaryVm.Core`, `tools/TernaryVm.Backend`, `tools/TernaryVm` | Machine, compiler backend and CLI |
| `tools/Rebel6Compat` | RV32I/REBEL6 compatibility harness |
| `tests/` | Unit, conformance, differential and integration tests |
| `examples/` | Source, TIR and machine workloads |
| `scripts/` | Automated research and validation tooling |
| `docs/` | Specifications, contracts and research records |

## Technical documentation

- **Language:** [arrays](docs/arrays.md), [text](docs/text.md), [source floats](docs/source-floats.md), [value structs](docs/value-structs.md), [modules](docs/modules-and-statements.md).
- **Machine:** [VM contract](docs/ternary-vm-contract.md), [UTF-9T](docs/utf9t-v0.1.md), [extended text](docs/ternary-vm-extended-text.md), [managed heap](docs/ternary-vm-managed-heap.md), [compact references](docs/ternary-vm-compact-references.md), [compact text](docs/ternary-vm-compact-text.md), [compact buffers](docs/ternary-vm-compact-buffer.md), [field ISA](docs/ternary-vm-trit-fields.md).
- **Compiler research:** [ownership analysis](docs/tir-ownership-analysis.md), [last-use reclamation](docs/ternary-vm-last-use.md), [reference spill reuse](docs/ternary-vm-reference-spill-reuse.md), [compact staging](docs/ternary-vm-compact-staging.md).
- **Research:** [results](docs/research-results.md), [questions](docs/research-questions.md), [host benchmark](docs/ternary-vm-host-benchmark.md), [research suite](docs/ternary-vm-research-suite.md).
- **Earlier technical guides:** [algorithms](ALGORITHMS.md), [digit operations](DIGIT-OPERATIONS.md), [memory](MEMORY.md), [backend](BACKEND.md), [correctness](CORRECTNESS.md).

Some older contracts describe their original milestone envelope; read later extension documents for newer capabilities. Detailed semantic and target contracts take precedence over this overview.

## Next milestones

Phase 4E.5 consolidates documentation after the measured baseline. Phase 4F will investigate redundant descriptor decoding, selective metadata field access, diagnostic and live-memory queries, initialization, descriptor movement and storage provisioning. Each change must preserve observable behavior and be measured against the archived baseline. Phase 5 explores hardware-assisted memory management and the eventual physical ternary processor.

## Contributing and collaboration

Read [VISION.md](VISION.md), [CONTRIBUTING.md](CONTRIBUTING.md), [docs/roadmap.md](docs/roadmap.md) and the relevant issue before making changes. Coding assistants share [AGENTS.md](AGENTS.md). Keep design decisions and evidence in the repository, preserve target-specific limits, and report skipped tests honestly. Do not treat a proposed language feature or hardware experiment as implemented until its contract and evidence agree.
