# TRIAD source documentation audit (DOC1)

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
