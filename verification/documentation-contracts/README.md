# Structural C# documentation contracts (DOC6A)

This companion to [the DOC1–DOC5 audit](../documentation/README.md)
uses the .NET SDK's Roslyn parser, not a regular expression over C# source.
It inventories explicit declarations in repository-relative path manifests,
checks their directly attached XML tags and reports gaps by file, declaration
name, source line and UTF-16 offset. It never edits source.

## Modes

Run from the repository root, using a new output path for each invocation:

```sh
dotnet run --project verification/documentation-contracts -c Release -- \
  inventory "$PWD" verification/documentation-contracts/doc6-existing.txt /tmp/inventory.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify /path/to/clean/baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/full-review.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify-complete /path/to/clean/baseline "$PWD" \
  verification/documentation-contracts/doc6a.txt /tmp/completed-review.json
```

- `inventory`: report coverage for the specified C# source files, without a baseline.
- `verify`: compare significant token and trivia sequences (including directives
  and disabled code), retain original nonblank comment lines in order and reject
  new unknown or duplicate structural tags. Existing gaps remain visible.
- `verify-complete`: additionally fail if any audited declaration lacks a required
  structural tag or local function comment, or contains an invalid structural tag.

All modes reject C# syntax errors and malformed XML (CS1570).
The JSON report is created with an exclusive new-file open; a prior report is
never overwritten. The command exits 0 on success, 1 on a failed verification,
or 2 for an invalid mode/argument count. File, syntax and manifest errors
terminate with a nonzero exit.

## What coverage means

Explicit types (including delegates and primary-constructor parameters),
methods, constructors, destructors, operators, indexers, properties and custom
events are in scope. Every explicit parameter and generic parameter needs its
own nonblank description; non-void methods/delegates/operators need returns
documentation. Properties need a meaningful summary; a separate value element
is optional. Local functions need directly attached comments, not XML (which
the compiler does not emit for locals).

The audit intentionally does not resolve inheritdoc, cref references or the
meaning of prose, and does not infer exceptions, units, ownership or side
effects. A structural pass is not proof of semantic accuracy. Fields, enum
members, synthesized members, individual accessors, lambdas, top-level
statements and non-C# source are not included in the declaration counts;
review these manually where appropriate. Compiler XML diagnostics and regression
tests remain separate checks. The inventory manifest is a snapshot, not automatic
discovery of future files. Add files explicitly when extending it.

## DOC6A scope

The initial 473-file first-party C# snapshot covers compiler, TIR, architecture,
VMs, research tools, tests, verification helpers and the two non-measured lexer
helpers. Excluded are generated, third-party and frozen measured source such as
the Track B TB3A host. The baseline has 5,849 declarations and 5,305 declarations
with structural gaps. The 17-file completed manifest covers 194 declarations:
TIR entry arguments and value conversion, arithmetic and trap contracts;
target dispatch, adaptive growth, legacy VM allocation/image/instruction/integer
contracts; M1 instruction/float/handle/metadata codecs and processor boundary;
and the UTF-9T tests. It closes 159 gaps, leaving 5,146 across the full snapshot.
The three M1 J-C guest checks are documented and checked separately with
the existing Python audit:

```sh
python3 -B verification/documentation/verify_python.py \
  /path/to/clean/baseline "$PWD" \
  verification/documentation-contracts/doc6a-python.txt /tmp/doc6a-python.json
```

No runtime, language, IR, ABI, instruction, test assertion, measured program
or archived evidence is changed. Preserve the DOC5 documentation rules in
AGENTS.md. Further DOC6 work should close remaining production contracts and
then test/verification and non-C# source gaps in separately reviewed scopes.

## DOC6B: source frontend and reference TIR

DOC6B builds on the author-verified DOC6A baseline. The changed-file manifest
`doc6b.txt` lists 30 source files and 538 explicit declarations. It closes
448 structural gaps. The broader `doc6b-reference.txt` manifest includes 38 files
and 572 explicit declarations: all inventoried TRIAD.Compiler, TIR.Text,
TRIAD.Cli and TIR.Interpreter source, and the completed TIR.Core reference
and analysis files. Both manifests must pass `verify-complete`.

The added contracts describe the frontend's parsing, type binding, module
and algebra context, constants, arrays, struct value/receiver semantics,
generic constraints, SSA emission and branch joins. In TIR they cover type
and instruction records, reference execution, logical cell/resource budgets,
float/complex/text/digit operations, validation, ownership/liveness facts,
edge parallel copies, textual IR/argument parsing and workload generation.
They document existing semantics only: raw IR remains constructible and
validation remains the trust boundary.

The full existing-source inventory should report 4,698 remaining structural
gaps (5,146 minus 448). Compiler and TIR.Text files have zero remaining
structural gaps in this inventory. The 174 outstanding TIR.Core gaps belong
to target-specific backend/ABI/register-allocation and REBEL-6 numerical/heap
lowering; defer those to DOC6C together with VM and ALU work. Standalone
TRIAD.Float and TRIAD.Text numerical/encoding library gaps also remain,
as do tests and broader verification utilities. Structural coverage still
does not imply semantic coverage of excluded fields, enum members, ordinary
top-level code, or inherited/synthesized declarations.

```sh
dotnet run --project verification/documentation-contracts -c Release -- \
  verify-complete /path/to/clean/doc6a-baseline "$PWD" \
  verification/documentation-contracts/doc6b-reference.txt /tmp/doc6b-reference.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify /path/to/clean/doc6a-baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6b-all.json
dotnet test TRIAD.slnx -c Release
```

An earlier summary of struct equality mentions early false exits. The added
`StructEquals` remarks clarify that the generated struct-level accumulation
does evaluate each field comparison; early mismatch exit applies to the
array comparison loop. Existing comment lines are preserved for the
documentation-only audit rather than silently rewriting them. No source
or runtime equality behavior has changed.
