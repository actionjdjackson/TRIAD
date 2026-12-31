# TRIAD source documentation audits

DOC1 is the first pass over first-party source comments. It covers the TRIAD
frontend and the reference TIR representation, validation, execution and text
transport. It does not change language, IR, ABI or runtime behavior.

## Reading the code

| Component | Role |
| --- | --- |
| `src/TRIAD.Compiler` | Lexes, parses, binds and lowers TRIAD source; partial classes group language features. Compiler-side type and ownership decisions must match the language contract. |
| `src/TIR.Core` (listed files) | Defines typed SSA values/instructions, verifies structural and type rules, and interprets them with reference numerical, text and memory semantics. Includes lifetime and parallel-copy analyses that are shared with lowering. |
| `src/TIR.Text` | Reads and validates textual TIR, parses entry arguments and constructs reusable workload programs. |
| `src/TIR.Interpreter` | Standalone console entry point for reference execution, validation and demonstrations. |

Use [the language specification](../../docs/language-spec.md) and [the TIR
specification](../../docs/tir-spec.md) as the contracts. Source comments describe
the implementation rather than supersede those contracts.

DOC1's precise 37-file scope is in `doc1.txt`. Core target emitters and their
register allocation/lowering helpers are deferred to the backend documentation
pass, as are VM engines, architecture/numeric libraries, tools, tests and
research scripts outside this list. Generated code and third-party code are
excluded. This stage does not require comments on every property, enum
member, implicit constructor, lambda, or individual statement.

## Reproduce

Extract the original DOC baseline archive to a fresh directory (the archive
must contain the repository root, not an enclosing directory). From the
patched repository root:

```sh
dotnet run --project verification/documentation/DocAudit.csproj -c Release -- \
  verify /path/to/extracted/baseline "$PWD" \
  verification/documentation/doc1.txt /path/to/doc1-report.json
dotnet test TRIAD.slnx -c Release
```

To inventory declarations, their source locations and adjacent comments:

```sh
dotnet run --project verification/documentation/DocAudit.csproj -c Release -- \
  inventory "$PWD" verification/documentation/doc1.txt
```

The auditor uses the Roslyn compiler shipped with the .NET SDK. It does not
need an external package. It compares ordered token kind/text and
non-comment, non-whitespace trivia (including directives and disabled text),
checks that original comments remain in relative order, and counts directly
attached comments for explicit types, delegates, methods, constructors,
operators, destructors and local functions. It emits per-file counts and token
hashes, and exits nonzero on token changes, lost comments, missing coverage or
parse errors. Top-level program flows are commented manually and are not counted
as routine declarations. Separate partial type declarations count individually.

DOC1 targets 170 explicit type declarations and 333 routines in the original
scope. The count is a structural check, not a measure of quality: the auditor
does not know whether a description is accurate. Token equality also does not
promise identical file bytes, line numbers, debug information or comments in
embedded/generated source. Regression execution and manual review complement
the audit; no runtime performance or architecture changes are intended.

## DOC2: virtual machines

DOC2 covers the first-party C# sources in `tools/TernaryVm.Core`,
`tools/TernaryVm.M1.Core`, `tools/TernaryVm` and `tools/TernaryVm.M1`.
It is a comment-only source pass with an additional audit scope; it does not
introduce opcodes, register assignments, layouts or system-call selectors.

| Component | Reading map |
| --- | --- |
| Legacy VM | Start with `TernaryVmMachine`, `LegacyVmMemory`, `TernaryVmInstructionCodec`, and `TernaryVmAssembler`. The host-backed and packed allocator implementations expose the same allocator contract, but their metadata work models differ. |
| Expanded VM | Start with `ExpandedVmMachine`, `ExpandedVmMemory`, `ExpandedVmPageTable` and `ExpandedVmHeap`. The heap partials separate raw allocations, protected strings, array identities, adaptive growth, copying and ownership transactions. |
| M1 engine | Start with `M1Processor` and `M1ContextMemory`. Read local handles, reference words, backing records, quotas and shared links before the service partials. M1's host and modeled metadata paths have different implementation storage, not different guest semantics. |
| Execution formats | The assembler, image and instruction codecs, protected element codecs and float/complex execution helpers describe the validated representations at the boundaries. |
| CLI tools | `TernaryVm` assembles, compiles, runs and benchmarks legacy/expanded images; `TernaryVm.M1` independently runs M1 images. Neither entry point defines the architecture contract. |

The governing documents are the [VM contract](../../docs/ternary-vm-contract.md)
and [M1A contract](../../docs/ternary-vm-m1a/contract.md). In particular, a
numeric handle encoding is not by itself proof of ownership, a snapshot has
a separate identity from the source, and logical reservations need not imply
resident physical storage. Refer to the contracts for version-specific rules.

The scope `doc2.txt` lists 85 files, containing 194 explicit types and 941
routines. 925 previously undocumented declarations now have adjacent comments.
Top-level CLI entry points and the shared global import are explained separately.
The target emitters in `tools/TernaryVm.Backend` and TIR target backend code,
numeric and architectural libraries, tests and research tools remain outside
DOC2 (they belong to subsequent passes). The same coverage exclusions and
limitations as DOC1 apply.

From a patched repository root, verify against a clean archive of the commit
immediately preceding DOC2 (normally the DOC1 commit):

```sh
dotnet run --project verification/documentation/DocAudit.csproj -c Release -- \
  verify /path/to/extracted/baseline "$PWD" \
  verification/documentation/doc2.txt /path/to/doc2-report.json
dotnet test TRIAD.slnx -c Release
```

## DOC3: target backends and compiler tools

DOC3 documents the remaining 15 C# files in `src/TIR.Core`, all five files in
`tools/TernaryVm.Backend`, the main TRIAD CLI, and the two first-party target
experiment entry points. It covers 23 source files, 34 explicit type
declarations and 291 routines (281 newly documented declarations). The three
top-level tool flows are explained separately.

| Component | Reading map |
| --- | --- |
| Shared native lowering | `ScalarRegisterAllocator` derives live sets and colors interference, including stack-only homes; `TernaryScalarLowering` emits checked software scalar sequences in the selected instruction dialect. `ParallelCopies` and the ownership analyses from DOC1 support these and the VM emitter. |
| RV32I and R2R | `Rv32Emitter` assigns narrow and paired homes and emits RV32I; `R2RBackend` is the emission adapter and `Rebel6Rv32CompatBackend` pairs an assembly artifact with a reference outcome. `RegisterEntryAbi` checks the experimental input subset. |
| Direct REBEL-6 | `NativeRebel6Backend` and its heap partial emit native scalar and array operations. `Rebel6Float27` and its float/complex partials implement the opt-in multiword arithmetic route; `Rebel6ArrayBridge` integrates multiword elements with the dynamic heap. These are emitters, not simulators. |
| macOS ARM64 | `MacOSArm64Backend` emits C11 for its supported subset and invokes Clang for native artifacts; `NativeAotBackend` emits C# with eligible native-local specialization and reference runtime helpers, and publishes on supported hosts. |
| TernaryVM | `TernaryVmBackend` emits the selected legacy, expanded or restricted M1 lowering without running the program. `M1ScalarBackend` checks the isolated instruction/service subset, `M1LocalPlan` assigns block-local buffer lifetimes and `ScalarSpillSlots` / `ReferenceSpillSlots` assign stack homes. |
| CLI tools | `src/TRIAD.Cli` resolves target annotations and explicit flags, validates, interprets or emits. `tools/BackendExperiment` and `tools/Rebel6Compat` are emission/oracle tools, not evidence that a simulator executed the result. |

Read [target contracts](../../docs/targets.md), the [TIR specification](../../docs/tir-spec.md)
and the [VM contract](../../docs/ternary-vm-contract.md) alongside the source.
The R6 milestone notes under `verification` specify the experimental direct
REBEL-6 paths more precisely. A scalar Float27 in direct R6D/R6G lowering has
two native words (significand and exponent); this is not the VM's one-word
Float27 encoding. Complex values have two such components. Stack offsets
express the target's address units, not a count of logical TIR values.

This is a comments-only source change except one whitespace-only line split
to attach a local-function comment. No instruction lowering, budgets, target
capabilities, ABI, emitted runtime helpers or architectural behavior have
been deliberately changed. The audit scope excludes generated and vendored
code and retains DOC1's declaration coverage limits. DOC4 covers architecture,
ALU, numeric and text libraries; other research tools, tests and scripts
remain for later passes.

Verify against a clean archive of the commit immediately preceding DOC3
(normally the DOC2 commit):

```sh
dotnet run --project verification/documentation/DocAudit.csproj -c Release -- \
  verify /path/to/extracted/baseline "$PWD" \
  verification/documentation/doc3.txt /path/to/doc3-report.json
dotnet test TRIAD.slnx -c Release
```

## DOC4: architecture, arithmetic and Unicode text

DOC4 covers all first-party C# sources in the three foundation libraries
and the standalone ALU, hybrid ALU runner and packed representation
experiment. It covers 26 files, 61 explicit type declarations and 215
routines (249 newly documented declarations). The three command-line
entry flows are documented separately.

| Component | Reading map |
| --- | --- |
| Architecture | `ExpandedMemoryGeometry` defines shared word, page and address bounds; `AdaptiveArrayGrowth` supplies ordered candidate capacities. Feasibility is checked by each runtime. |
| Exact host floating point | `DecimalRational`, `Rational`, `FloatFormat` and `TernaryFloat` define exact values and encodings. `FloatRounder` chooses nearest representations; `FloatArithmetic` uses exact rationals and rounds once. `FloatEntryConversion` applies stricter finite input admission and `FloatDisplay` formats output. |
| Exact host complex | `TernaryComplex` combines unrounded products and divides by an exact squared norm, separately handling exceptional terms. It supports the two approved component formats. |
| Digit-level ALU | `TritNumber` represents fixed-width low-first balanced digits. `BalancedTernaryAlu` executes checked integer arithmetic with explicit carries, products and shifted subtraction. `TritFieldAlu` routes fields without whole-word numeric conversion. |
| Digit-level floats and complex | `TernaryFloatAlu` operates on exact digit-vector significands with host exponent control. `TernaryComplexAlu` shares that kernel, combining exact coefficients before rounding. Neither implementation delegates significand arithmetic to the host rational oracle. |
| Unicode encoding | `UnicodeScalar` validates scalar identity. `Utf9TCodeUnit` and `Utf9TWord` model the 9- and 27-trit layout. `Utf9TEncoding` implements canonical encoding, validation and scalar indexing over an immutable `PackedTernaryText` descriptor. |
| Hybrid runner | `TirAluRunner` injects the integer and scalar float ALU adapters into the reference interpreter. Other operations stay in the interpreter, and conversion counts are separate from ALU work. |
| Storage experiment | `RepresentationCodecs` compares byte-per-trit and two-bit host representations. `PackedRepresentationEvaluation` verifies round trips and compares ALU outcomes to TIR, measures payload bytes and times conversion only. Packed arithmetic is not implemented by this experiment. |

Read the [ALU contract](../../docs/ternary-alu-contract.md),
[float reference](../../docs/floating-point.md),
[complex decisions](../../docs/complex-numbers-cx1.md),
[digit-level complex ALU](../../docs/complex-cx5b1-alu.md),
[UTF-9T encoding contract](../../docs/utf9t-v0.1.md), and
[host packing evaluation](../../docs/packed-representation-evaluation.md).
The shared format semantics do not imply the same storage representation:
the reference library uses host arbitrary-precision arithmetic, the ALU
uses explicit digit vectors, and the experimental two-bit codec stores
trits in binary host payloads. None establishes physical ternary processor
timing, power or area. Nearest-toward-zero selects the smaller magnitude
only at an exact midpoint; it is not a directed rounding mode. Unicode
scalar counts are distinct from UTF-9T code units, words and host UTF-16 units.

This is a documentation-only pass; no numeric formats, arithmetic,
storage layouts, growth rules or measurement definitions are changed.
DOC5 covers remaining research and support tools, and DOC6 covers tests,
verification scripts and the final coverage audit. Generated and vendored
code remains outside scope.

Verify against a clean archive of the commit immediately preceding DOC4
(normally the DOC3 commit):

```sh
dotnet run --project verification/documentation/DocAudit.csproj -c Release -- \
  verify /path/to/extracted/baseline "$PWD" \
  verification/documentation/doc4.txt /path/to/doc4-report.json
dotnet test TRIAD.slnx -c Release
```
