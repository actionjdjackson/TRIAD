# TRIAD vision

**Toward a coherent computing ecosystem founded on balanced ternary, from source language to physical processor.**

TRIAD aims to make ternary computation practical, programmable, and experimentally testable. Its central question is not whether ternary can be represented on a binary computer—it can—but what becomes possible when three-state computation is treated as an architectural design principle across the language, compiler, arithmetic units, instructions, memory, and runtime.

The ultimate research objective is a physical processor built around native three-state logic. Conventional binary-host execution, the reference interpreter, and the software ternary machine are essential research foundations for that objective, not substitutes for physical validation.

## Five research pillars

### 💻 1. Ternary-first programming

Make balanced-ternary values, three-way comparison, polarity control flow, and explicitly selected algebras natural tools for programmers. Preserve readable, statically typed source and a single well-defined semantic foundation across execution targets.

**Implemented foundation:** numerical `trit`, `bool`, `ti<N>`, `tf<P,E>`, checked arithmetic, three-way expressions and branching, lexical algebra scopes, modules, typed constants, nominal enums, arrays, text, value structs, and statically resolved protocols within documented limits. Validated typed SSA TIR connects source semantics to reference execution and backend lowering.

**Research direction:** investigate which language abstractions allow programmers and compilers to express genuinely ternary algorithms, reduce unnecessary conversions and branches, and target hardware capabilities without changing program meaning.

### ⚙️ 2. Ternary processor architecture

Develop executable models in which arithmetic is performed through balanced-ternary digits, carries, and field operations. Progress from independently verified functional algorithms to increasingly realistic architectural models.

**Implemented foundation:** standalone digit-level integer and floating-point ALU models, a hybrid TIR integration runner, and an encoded-instruction virtual processor. TernaryVM has 27-trit data and instruction words, nine writable general-purpose registers, 4,096 words of guest RAM, checked arithmetic, F27 floating-point operations and trit-field routing. Assembly and the supported compiler subset produce executable images for the same machine model.

**Research direction:** evaluate instruction encoding, register allocation, arithmetic algorithms, carry networks, field-routing circuits, and realistic latency and throughput models. A functional simulator is not automatically a cycle-accurate or electrical simulator. Compare future hardware designs against defined correctness and cost criteria.

### 🗃️ 3. Ternary memory architecture

Treat memory representation and runtime management as integral parts of ternary computing rather than afterthoughts. A processor's arithmetic cannot be evaluated independently of how values, references, text, and allocation state move through memory.

**Implemented foundation:** ternary word-addressed memory, UTF-9T Unicode encoding, typed buffers, compact generation-tagged references, reference counting, pinned allocations, live-memory protection, compiler ownership analysis, and a packed allocator whose authoritative metadata is stored as ternary words. The current allocator uses 81-trit descriptors, centered-residue counter limbs and a separate protected modeled metadata region.

**Research direction:** reduce redundant decoding and metadata traffic; evaluate selective field routing, diagnostic and live-memory queries, initialization, descriptor organization and provisioning. Investigate hardware assistance only after establishing its software baseline and specifying protection, identity, overflow, reclamation and failure semantics. Preserve source-level value semantics throughout.

### 📊 4. Empirical hardware–software co-design

Make architectural claims falsifiable. Evaluate language changes, compiler transformations, instruction sets and runtime representations as parts of one system, while measuring each layer independently.

**Implemented foundation:** a reference interpreter, digit-level comparison oracles, differential testing, VM integration tests, and reproducible benchmark automation. The Phase 4E baseline records guest instruction and memory work, protected metadata transfers and occupancy, allocator algorithm events, logical metadata ALU work, and separate host timings and managed allocation volumes.

**Research direction:** establish testable predictions before optimizations, change one major mechanism at a time, preserve raw data and source revisions, and reproduce surprising results. Evaluate instruction count, traffic, arithmetic work, storage, host performance and eventually physical cost without pretending that these metrics are interchangeable.

### 🔬 5. Physical and heterogeneous computing

Pursue a native physical three-state computing architecture, not merely a binary implementation of ternary arithmetic. Explore whether different computational substrates can cooperate within a shared programming and execution ecosystem.

**Implemented foundation:** conventional-host compiler paths, an independent ternary VM and ALU, an RV32I/REBEL6 compatibility path, and direct native REBEL6 assembly emission within documented limits. None of these establishes a fabricated TRIAD processor or verified direct-native REBEL6 execution.

**Research direction:** investigate ternary device and circuit feasibility, stable three-state signaling and storage, arithmetic and control units, memory interfaces, and processor integration. Consider heterogeneous unary, binary, ternary, other multi-radix, and quantum targets where there is a clearly specified computational benefit and boundary. Quantum execution is a distinct computational model, not simply another classical radix. Explicit targeting and eventually compiler-assisted placement are research hypotheses, not currently supported general capabilities. Keep semantic interfaces modular so hardware improvements need not force a redesign of the language.

## Principles that govern the project

1. **Explicit meaning.** Keep `bool`, numerical `trit`, `ti<N>` and `tf<P,E>` distinct. Width, conversion, overflow, rounding and algebra selection have documented semantics.
2. **Readable source.** Preserve established `func`, `let`/`var`, optional statement-ending semicolons, explicit imports, qualified names, private-by-default declarations and public exports. Three-way branching should express three-way problems directly.
3. **One semantic foundation.** Lower source into statically validated typed SSA TIR. Validate types, control flow, dominance, block arguments and effects before execution. Preserve observable evaluation order, traps and budgets.
4. **Honest portability.** A target selects an implementation, not a new interpretation. Reject unsupported features clearly. Source support, TIR support, assembly acceptance, simulator execution and physical execution are distinct claims.
5. **Value semantics first.** Preserve arrays' copying rules, immutable text and value structs. New memory representations must implement those rules rather than introduce silent aliasing.
6. **Evidence before performance claims.** Compare results and traps with the reference interpreter. Record versions and distinguish logical work, switching proxies, host timings and measured hardware energy or area. Negative results are research findings.
7. **A shared, reviewable project.** Decisions, contracts, tests and work items belong in the repository and issue tracker, not solely in assistant conversations.

Existing numerical trit condition rules remain unchanged: ordinary `if`/`while` activates on either nonzero polarity. `Trit.False` is -1, not Boolean false. Changing this requires an explicit language decision.

## Research foundation — December 12, 2026

The project has progressed beyond the original proposal for an executable trit-level ALU. That ALU, its VM integration, and the managed-memory research infrastructure are now implemented software foundations.

The clean Phase 4E baseline revision `43175b62f8977185ebb74cf9c4fdb1815194d242` provides an experimental reference:

| Evidence | Recorded result |
| --- | --- |
| Experimental matrix | 42 workload/compiler/allocator configurations |
| Host timing trials | 840 measured samples; 15 warmups per configuration |
| Same-image allocator equivalence | 21 of 21 parsed guest profiles matched |
| Packed metadata reconciliation | 21 of 21 passed |
| Compact-buffer copy stress | 92.68% fewer guest instructions, 80.04% fewer combined logical word transfers and 13.31× host simulator speedup versus paired references within the packed allocator |
| Compact last-use stress | 5.35% fewer guest transfers, but 12.89% more combined transfers versus paired references within the packed allocator |

The results demonstrate that a compiler optimization can reduce work at one architectural layer while increasing it at another. That is precisely the sort of interaction TRIAD is intended to study.

The baseline does not measure original-allocator internal metadata traffic or establish physical ternary hardware performance. Two buffer-traversal timing series exhibited drift. The technical research report [TR-2026-01](TRIAD_Phase4E_Technical_Research_Report.pdf) is an author-review report, not a claim of peer review or established novelty. Earlier test counts and backend audits remain historical evidence for their respective revisions.

## Roadmap and research gates

| Stage | Direction | Status |
| --- | --- | --- |
| Language, TIR and arithmetic foundations | Semantic oracle, compiler paths, digit-level integer and float models | Implemented within documented subsets |
| Executable ternary architecture | Encoded VM, memory, text, buffers, ownership and field routing | Implemented within documented subsets |
| Phase 4A–4D | Packed metadata specification, allocator, integration and three profiling layers | Implemented and tested |
| Phase 4E.1–4E.4 | Automated research suite, verification, baseline and comparative report | Completed |
| Phase 4E.5 | Consolidate project documentation | Current documentation milestone |
| Phase 4F | Controlled allocator optimizations, individually validated against the baseline | Planned |
| Phase 5 | Hardware-assisted memory management research | Planned |
| Future native architecture | Circuit and device models, physical validation, processor integration | Research objective |
| Future heterogeneous architecture | Defined interoperation and compiler placement across computational substrates | Research objective |

Phase 4F should start with redundant size-query descriptor decoding, then assess selective structural access, diagnostic queries, live-memory protection, initialization, descriptor movement and provisioning. Preserve identity and protection semantics. Repeat the full research matrix after the controlled optimization sequence; do not silently change the baseline definitions.

Parallel backend work remains important. Direct-native REBEL6 execution requires matching execution evidence, not assembly success alone. Native spilling depends on verified native memory semantics. Runtime calls, aggregate ABI, float implementation policy for integer-only targets, diagnostics and target capability tracking should continue under their documented issue dependencies.

## Research questions for future hardware

- Which ternary arithmetic and field-routing primitives justify dedicated hardware rather than software sequences?
- How do word width, instruction encoding, metadata layout and memory bandwidth affect total architectural cost?
- When do compact representations reduce end-to-end work, and when do validation and decoding outweigh the benefits?
- Which ownership and memory-management operations benefit from hardware assistance while retaining precise traps and protection?
- How should an architecture-independent semantic representation expose hardware capabilities without hard-wiring the language to a single processor implementation?
- What circuit-level evidence is required to demonstrate stable native three-state computation, and how should its area, energy, delay and reliability be compared with appropriately matched binary alternatives?

Longer-term application research may explore numerical simulation, including biological and neural models, as demanding testbeds. Such applications should inform architecture evaluation rather than replace the primary processor research objective.

## Not promises

This vision does not promise universal source/backend parity, physical hardware validation, a production operating system or ABI, automatic performance superiority, a package ecosystem, arbitrary-radix or quantum execution, or an upstream simulator release date. Inheritance for value structs, dynamic dispatch and new logical ternary types require explicit design decisions. Packed host storage and physical ternary storage are different matters; evaluating a binary packing scheme does not establish native ternary circuitry.

## Decisions and completion

GitHub issues track dependencies and work; repository contracts define behavior. A design is complete when its decision, alternatives, limits and test plan are reviewed and recorded. An implementation is complete when code, positive and negative tests, applicable execution evidence and documentation agree. A research result should be reproducible from a recorded revision, experiment configuration and raw measurements.

Historical drafts and chats are design inputs, not authority to override existing contracts. New semantic decisions must identify what they supersede. Resolve conflicting specifications explicitly. Review research materials for intellectual property and private collaborator information before publication.

Start with the [README](README.md), [architecture overview](docs/architecture.md), [shared roadmap](docs/roadmap.md), [target contracts](docs/targets.md), [research questions](docs/research-questions.md), [research results](docs/research-results.md), and [contribution guide](CONTRIBUTING.md).
