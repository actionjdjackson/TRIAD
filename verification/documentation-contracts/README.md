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
