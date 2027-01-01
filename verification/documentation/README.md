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

## DOC5: research tools and benchmark orchestration

DOC5 covers the 11 C# files listed in `doc5.txt` (15 explicit types and
59 routines), plus 14 Python scripts and 102 explicit Python declarations
listed in `doc5-python.txt`. It introduces the stronger documentation
maintenance requirements in AGENTS.md and CONTRIBUTING.md. The C# member
comments include structured XML parameter and return descriptions, including
record parameters; local functions and top-level flows use ordinary comments.
The Python scripts retain their existing docstrings and use ordinary comments,
so that runtime docstrings, including CLI help, remain unchanged.

| Tool | Purpose, inputs, outputs |
| --- | --- |
| `tools/ArrayGrowthResearch` | Select a research mode, new output directory and revision; generate reference traces and matched guest programs; compare capacities, content, steps, growth/ownership counters and logical/physical pressure; write manifests, raw attempts and summaries. Optional modes collect separate host samples. Start with Program.cs and the tool's README; the partial StringBulkResearch class shares helpers between controls and pressure probes. |
| `tools/ExportExamples` | Take an optional output directory and write deterministic partition, quicksort and tree-insert reference TIR examples. |
| TRIAD and C# lexer helpers | Read source via the compiler assembly path and filenames (TRIAD) or stdin JSON (C#); supply token text without EOF tokens for source accounting. They are measurement harnesses, not benchmark task bodies. |
| `scripts/benchmark-triad.py` | Select configuration and destination from CLI arguments, compile/run the VM, reconcile profile/allocator counters and record guest and host measurements. |
| String bulk Python runner and replay/headroom scripts | Run and audit matched string-array experiments with fresh destinations, or consume specified research archives for offline analytical replay and failure attribution. Offline models are not physical measurements. |
| `tools/backend/run_experiment.py` | Build a pinned R2R checkout and backend experiment, compare scalar result/status for both simulator targets to the TIR reference, and write provenance and counters. Static spill counts are not dynamic memory traffic. |
| `benchmarks/scripts` (listed) | Verify source identity and output contracts, run comparator suites, measure lexer/character counts, aggregate lesson-balanced ratios, validate archived evidence and prepare website assets. |

### Frozen benchmark sources

Do not edit measured language samples/templates or historical benchmark
artifacts just to add comments. This would change file hashes and may change
source-size counts or invalidate line-range accounting. In particular,
`benchmarks/track-b/TB3A/triad-host/RuntimeBoundary.cs` and `Program.cs`
participate in the Track B accounting manifests. For those two sources:

- `RejectedInputException`: wraps a checked construction overflow and
  preserves its diagnostic and original cause.
- `RuntimeBoundary.Describe(contract, mode)`: returns the fixed template
  name and input/result TIR types for the selected contract and mode; rejects
  unknown combinations.
- `RuntimeBoundary.Bind(template, firstType, secondType, first, second)`:
  validates the expected constant-slot shape, constructs both checked typed
  values from the supplied integers, replaces the two entry constants in a
  copied graph and returns a revalidated TIR program. Input overflow is
  distinguished from execution overflow.
- Track B host entry point: consumes template directory, contract, mode and
  two integer arguments; compiles the fixed template, binds input slots and
  interprets it. Emits normalized JSON for success, rejected input or
  execution overflow; unexpected harness errors go to stderr with exit 2.
- `Lines(writer)`: returns the collected trace as complete lines, rejecting
  an incomplete terminal line. `Reply(status, stage, value, trace, diagnostic)`:
  emits the normalized result record to stdout.

See `benchmarks/track-b/TB3A/runtime-protocol.md` and the accounting manifests
for the authoritative measurement boundary. Original source bytes, raw results,
and published source revisions remain unchanged.

### Verification and follow-up

Use a clean archive of the commit immediately preceding DOC5 (normally the
DOC4 commit). From the patched repository root:

```sh
dotnet run --project verification/documentation/DocAudit.csproj -c Release -- \
  verify /path/to/extracted/baseline "$PWD" \
  verification/documentation/doc5.txt /path/to/doc5-csharp.json
python3 -B verification/documentation/verify_python.py \
  /path/to/extracted/baseline "$PWD" \
  verification/documentation/doc5-python.txt /path/to/doc5-python.json
python3 -B -m unittest discover -s scripts -p 'test_*.py' -v
python3 -B -m unittest discover -s tools/backend -p 'test_*.py' -v
python3 -B -m unittest discover -s benchmarks/scripts -p 'test_*.py' -v
dotnet build tools/ArrayGrowthResearch -c Release
dotnet test TRIAD.slnx -c Release
```

The Python audit checks equality of ASTs (excluding source locations),
non-comment executable token streams, preservation of original comments,
coverage and compilation of the parsed source. It does not check the accuracy
of comments or guarantee byte-identical debug/provenance data. The C# audit
counts directly attached documentation, not complete XML tag coverage or
semantic accuracy. New/updated source should follow the stronger AGENTS.md
standard; DOC6 will include remaining tests and verification/support scripts
and a retrospective audit of older summary-only comments, properties and
parameter/return descriptions. Non-C# source outside the listed scopes remains
to be reviewed. In particular, archived measured code and generated artifacts
are excluded from inline edits for research integrity.

The benchmark archive checks compare exact decimal strings from historical
geometric-mean calculations. Different Python/libm platforms can disagree in
the last digit even when input counts match. Report such differences against
the unchanged baseline; do not relax the archive checks or modify published
data as part of DOC5.

## DOC6A: structural XML contract audit

The [structural contract audit](../documentation-contracts/README.md) extends
the previous attached-comment checks to XML summaries, named parameters and
type parameters, return descriptions, explicit properties and primary
constructors. Its complete-scope check is stricter than the original audit.
The initial retrospective inventory and closed-scope manifest let subsequent
documentation passes track remaining gaps rather than treating a summary-only
method as fully documented. DOC6A also begins the test and verification
documentation pass. DOC6 remains open; use the full inventory to prioritize the
remaining work and preserve the existing documentation maintenance rules.

## DOC6B: compiler and reference TIR contracts

[DOC6B](../documentation-contracts/README.md#doc6b-source-frontend-and-reference-tir)
completes the structural contracts for the changed frontend, reference IR,
interpreter, memory, validation, analysis and text transport files, with
a broader completion manifest including already-complete source. The
target-specific backend, VM, arithmetic/encoding library and test/verification
review remains open. The source behavior and earlier documentation lines are
preserved. Use the structural contract audit against the accepted DOC6A
baseline, and retain the ordinary Release regression suite.

## DOC6C1: M1 and VM backend contracts

The [DOC6C1 structural contract audit](../documentation-contracts/README.md#doc6c1-isolated-m1-core-and-vm-compiler-backends)
completes the M1 core and runner and TernaryVm.Backend retrospective scopes,
including protected memory, metadata records, ownership, service frames,
quotas, shared mappings and local-buffer lowering. The remaining
legacy/expanded VM runtime and native targets are separate documentation
scopes. Continue to preserve source semantics, existing comments and frozen
measurement artifacts under AGENTS.md.

### DOC6C2A: execution and representation contracts

The [structural contract audit](../documentation-contracts/README.md)
completes the expanded VM machine, underlying page/frame/logical/handle
layers, legacy RAM, encoding and assembly boundaries, protected element
codecs, typed entry and UTF-9T traversal, profiling and CLI contracts.
The 23-file manifest `../documentation-contracts/doc6c2a.txt` covers
358 explicit declarations and removes 319 structural gaps.
The legacy machine's monitor implementation, specialized expanded heap,
and original/packed allocator contracts remain separate review scopes.

### DOC6C2B: expanded heap ownership and growth

The `../documentation-contracts/doc6c2b.txt` manifest completes 317
explicit declaration contracts across the 21 remaining expanded heap and
growth/snapshot diagnostic files, closing 281 structural gaps. See the
[structural audit](../documentation-contracts/README.md) for the coverage
boundary and reproduction commands. Source comments cover count-retaining
loads, child-edge transfers, transactional sparse allocation, snapshot
detachment, scalar and pair geometry, UTF-9T and string arrays, and separate
host counter domains. Original and packed allocator internals and legacy
machine monitor code remain for DOC6C2C.

### DOC6C2C: original and packed allocator and legacy machine

The `../documentation-contracts/doc6c2c.txt` manifest completes 183
explicit declarations in seven remaining VM core files, closing 168
structural gaps. The legacy and expanded VM cores, M1 and VM compiler
backend now have no structural gaps in the retrospective inventory.
See the [structural contract audit](../documentation-contracts/README.md)
for scope, caveats and reproduction. The next scopes cover the
target-specific TIR backends and other production libraries, then
remaining tests and verification tooling. No executable behavior,
existing comments or frozen measurement source is revised.

### DOC6D/E: remaining target backends and support libraries

[DOC6DE](../documentation-contracts/README.md#doc6de-target-emitters-arithmetic-and-text-contracts)
completes the combined 36-file target emitter, floating-point, complex,
UTF-9T, integer ALU and packed representation scope (584 explicit
declarations; 468 resolved structural gaps). Within the existing audited
inventory, DOC6F then addresses the final 3,032 declaration gaps.

### DOC6F: tests and verification completion

DOC6F completes the 473-file, 5,849-declaration C# inventory. The scope
manifest `doc6f.txt` addresses 285 files containing declaration gaps at the
baseline: 2004 declarations in `TernaryVm.Tests`, 863 in `TIR.Tests`, 77 in
`TRIAD.Float.Tests`, 64 in `TernaryAlu.Tests`, plus shared/differential and
verification declarations. The baseline audit recorded 3,032 declarations
with structural gaps; the completed scope now reports zero. A second audit
over `doc6-existing.txt` reports zero structural gaps across all 473 files
and 5,849 declarations.

The pass adds meaningful XML comments and local-function comments only. It
preserves the significant C# syntax token inventory and existing comment
content checked by the baseline documentation audit. Structural coverage
still does not prove semantic accuracy, cover fields, enum members,
synthesized declarations or ordinary top-level prose, or replace release
build, test, and guest-verification evidence.

From a clean baseline archive, reproduce the scope and full audits with:

```sh
dotnet run --project verification/documentation-contracts/ContractAudit.csproj \
  -c Release -- verify-complete /path/to/clean/baseline "$PWD" \
  verification/documentation-contracts/doc6f.txt /tmp/doc6f-scope.json

dotnet run --project verification/documentation-contracts/ContractAudit.csproj \
  -c Release -- verify-complete /path/to/clean/baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6f-all.json
```

AGENTS.md and CONTRIBUTING.md continue to require XML contracts for new and
changed handwritten C# declarations and equivalent language-appropriate
documentation for non-C# source. Signature or behavior changes require
matching documentation updates; removals require obsolete documentation to
be removed with the implementation.
