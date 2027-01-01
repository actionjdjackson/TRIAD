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

## DOC6C1: isolated M1 core and VM compiler backends

The first portion of DOC6C completes the inventoried structural XML
contracts for the isolated protected M1 processor, its command-line runner,
and all of TernaryVm.Backend. This scope is intentionally separate from the
much larger legacy/expanded VM runtime and native target lowerings.

- `doc6c1.txt`: 28 changed C# source files, 549 explicit declarations;
  430 previously incomplete declarations resolved (409 in M1.Core, 3 in
  the M1 runner and 18 in the shared VM compiler backend).
- `doc6c-m1.txt`: all 34 inventoried M1 core, M1 runner and VM backend
  files, including files already complete under DOC6A; 660 declarations,
  zero structural gaps.
- `doc6-existing.txt`: the 473-file snapshot remains unchanged;
  5,849 declarations, 4,268 structural gaps after DOC6C1 (4,698 minus 430).

The new XML describes demand-zero frames, committed versus mapped versus
resident pages, protected extent receipts, independent backing identity,
generation and token validation, pin-held orphan lifetimes, acyclic ownership
graphs and retaining-store preflight, stack guards and protected spills,
modeled page/handle/control/execution metadata, local quota/delegation
authority, shared offer and revocation lifetimes, publication sequence
counters, private subordinate placement, saved service frames, status
translation, checked instruction dispatch, Float27 reference execution,
M1 image loading and CLI diagnostics. The VM backend documentation covers
spill-home coloring and local lifetime planning, M1 subset validation,
entry conventions and individual legacy/expanded feature switches.
Existing summaries are retained; in particular the older scalar-only
backend summary is qualified by its existing subsequent description of
buffer and ownership support.

These are descriptions of existing behavior only. No guest ABI, privilege,
selector, memory, ownership, trap, profiling or lowering behavior changes.
The modeled word stores and host witnesses remain distinct, and no timing
or hardware claim is made. The complete-scope pass concerns explicit
declarations audited by the existing tool, not fields, enum members,
synthesized declarations, local-variable prose or all semantic correctness.
The remaining legacy/expanded runtime, native/REBEL-6 lowering, arithmetic
and numeric/encoding libraries, tests and verification utility gaps are
deferred to subsequent scopes.

From a clean DOC6B snapshot run:

```sh
dotnet run --project verification/documentation-contracts -c Release -- \
  verify-complete /path/to/clean/doc6b-baseline "$PWD" \
  verification/documentation-contracts/doc6c-m1.txt /tmp/doc6c-m1.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify /path/to/clean/doc6b-baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6c-all.json
dotnet test TRIAD.slnx -c Release
python3 -B verification/m1j-c1/check_guest.py
python3 -B verification/m1j-c2/check_guest.py
python3 -B verification/m1j-c3/check_guest.py
python3 -B verification/m1j-f/check_guest.py
python3 -B verification/m2a/check_guest.py
python3 -B verification/m2b1/check_guest.py
python3 -B verification/m2b2/check_guest.py
```

## DOC6C2A: legacy/expanded VM execution and representation boundaries

The first portion of the legacy/expanded runtime review completes
`doc6c2a.txt`: 23 files containing 358 audited explicit declarations,
resolving 319 preexisting structural gaps. The complete 473-file inventory
still contains 5,849 declarations, with 3,949 remaining gaps after this
portion (4,268 minus 319).

This scope documents the expanded machine and frame/page/extent/handle
layers, legacy unified payload RAM, protected ownership-word planning,
compact references, image and instruction encodings, assembly, scalar and
complex value codecs/execution, protected element encoding, typed monitor
entry, UTF-9T traversal, host profiling/benchmarking, and the legacy/expanded
CLI. It distinguishes committed logical extents from resident physical
payload, numeric handle encoding from allocation identity, strict scalar
Float27 encodings from demand-zero storage sentinels, and logical transfer
subsets from measured host time. Version 5 decoding uses v4 encodings;
version 6 complex operations require the existing version/feature gates.
There is no change to their admission, instruction or service bindings,
memory accounting, ABI, trap behavior, or runtime.

Older summaries are retained to meet the comment-preservation audit.
Added remarks clarify that DecodeR has two register fields (destination
and source), DecodeCheckWidth extracts the width rather than checking its
semantic domain, and ExpandedVmMachine.ExecuteScalar only dispatches its
integer arithmetic/compare subset. The wider machine dispatch is in Step.

The expanded heap implementation (including string and array identities,
bulk operations and growth instrumentation), the legacy machine's
monitor-service implementation and the packed/original heap allocators
remain deferred to later DOC6C2 portions. Structural audit coverage is
only for the explicit declarations in the manifest; fields, enum members,
synthesized members, individual accessors, and semantics not inferable
from structural tags still require separate review.

From a clean DOC6C1 source snapshot:

```sh
dotnet run --project verification/documentation-contracts -c Release -- \
  verify-complete /path/to/clean/doc6c1-baseline "$PWD" \
  verification/documentation-contracts/doc6c2a.txt /tmp/doc6c2a-reference.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify /path/to/clean/doc6c1-baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6c2a-all.json
dotnet test TRIAD.slnx -c Release
python3 -B verification/m1j-c1/check_guest.py
python3 -B verification/m1j-c2/check_guest.py
python3 -B verification/m1j-c3/check_guest.py
python3 -B verification/m1j-f/check_guest.py
python3 -B verification/m2a/check_guest.py
python3 -B verification/m2b1/check_guest.py
python3 -B verification/m2b2/check_guest.py
```

## DOC6C2B: expanded heap lifetime and growth contracts

The second portion completes `doc6c2b.txt`, the 21 remaining expanded heap
and associated diagnostic files. Its 317 audited explicit declarations
include 281 newly completed structural contracts, reducing the remaining
full-inventory gaps from 3,949 to 3,668 (473 files, 5,849 declarations).

The documentation covers raw reserve and adaptive relocation, the protected
string descriptor and streaming UTF-9T validation, count-one object
construction, direct string-array parents, identities and certified
backings, aliases versus independent snapshots, single-word primitive
and paired-word complex element operations, shallow and topology-preserving
deep copies, bulk growth/pop, and the temporary multiplicity tables and
host-only instrumentation used to verify these paths.

The new contracts distinguish count-retaining loads from borrowed input
references, transfer of existing child edges from creation of additional
edges, sparse zero slots from explicit scalar stores, stable identity
links from replaceable storage, and logical element counts from physical
word counts. They describe preflight before guest-visible commitment;
the diagnostic counters can still change on a rejected request. No
fixed-length language policy, guest binding, growth strategy, memory
layout, counter behavior, or runtime code is changed. Existing comments
that refer to earlier heap-only checkpoints remain historical context;
the current expanded machine's feature-gated dispatch is unchanged.

The 168 outstanding structural gaps in the legacy VM machine and
original/packed allocator and profile files remain for DOC6C2C, followed
by other production and test scopes. This audit does not prove semantic
accuracy, nor cover fields, enum members or synthesized declarations.

Starting from a clean, committed DOC6C2A source snapshot:

```sh
dotnet run --project verification/documentation-contracts -c Release -- \
  verify-complete /path/to/clean/doc6c2a-baseline "$PWD" \
  verification/documentation-contracts/doc6c2b.txt /tmp/doc6c2b-reference.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify /path/to/clean/doc6c2a-baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6c2b-all.json
dotnet test TRIAD.slnx -c Release
python3 -B verification/m1j-c1/check_guest.py
python3 -B verification/m1j-c2/check_guest.py
python3 -B verification/m1j-c3/check_guest.py
python3 -B verification/m1j-f/check_guest.py
python3 -B verification/m2a/check_guest.py
python3 -B verification/m2b1/check_guest.py
python3 -B verification/m2b2/check_guest.py
```

## DOC6C2C: legacy machine and original/packed allocator contracts

The final VM core portion completes the seven-file `doc6c2c.txt` scope:
the fixed-RAM machine and its monitor dispatch, original first-fit
allocator, packed descriptor codec and allocator, and the three packed
metadata profile records. These files contain 183 explicit declarations,
of which 168 had structural gaps. This closes the remaining inventory
gaps in the legacy/expanded VM core, building on the M1 and VM compiler
backend scopes. The complete original inventory (473 files, 5,849
declarations) now has 3,500 remaining structural gaps outside these
completed scopes.

The XML contracts distinguish numeric address queries from live handle
validation, pinned storage from counted owners, allocation metadata from
guest payload, centered unsigned limbs from signed intermediates, and
actual profiled logical transfers from subset counters and host-only
inspection. They describe monitor register inputs and outputs, stop
reasons versus traps, UTF-9T geometry versus payload validity, borrowed
string-buffer reads, staged child ownership and typed-entry allocation
limits. They do not assert physical atomicity, physical performance, or
that every service failure restores every guest register. Source behavior,
earlier comments and the measured baselines remain unchanged.

This is structural completion within the explicit declaration inventory,
not a claim that every field, enum member, accessor, implicit member or
semantic detail has been audited. The native target backends, remaining
support libraries, tests and verification scripts are subsequent scopes.

Starting from a clean committed DOC6C2B snapshot:

```sh
dotnet run --project verification/documentation-contracts -c Release -- \
  verify-complete /path/to/clean/doc6c2b-baseline "$PWD" \
  verification/documentation-contracts/doc6c2c.txt /tmp/doc6c2c-reference.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify /path/to/clean/doc6c2b-baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6c2c-all.json
dotnet test TRIAD.slnx -c Release
python3 -B verification/m1j-c1/check_guest.py
python3 -B verification/m1j-c2/check_guest.py
python3 -B verification/m1j-c3/check_guest.py
python3 -B verification/m1j-f/check_guest.py
python3 -B verification/m2a/check_guest.py
python3 -B verification/m2b1/check_guest.py
python3 -B verification/m2b2/check_guest.py
```

## DOC6D/E: target emitters, arithmetic and text contracts

The combined DOC6DE scope (`doc6de.txt`) covers 36 C# files: 15 TIR
target/backend files and 21 arithmetic, UTF-9T, representation and
ALU research/runner files. Its 584 explicit declarations included 468
remaining structural gaps. Completing these contracts leaves 3,032
gaps in the original 473-file, 5,849-declaration inventory; the
remaining entries belong to tests and verification tooling. DOC6F is
deliberately deferred.

The target contracts describe supported entry modes, register and
stack homes, parallel copies, guest budget checks, moving payloads
behind stable descriptors and target-specific lowering. Float and
complex contracts distinguish exact coefficient arithmetic from
rounding and special values; text contracts distinguish Unicode
scalars from encoded units and packed words. ALU descriptions identify
logical algorithm counters rather than asserting physical timing.
No executable logic, ABI, numerical policy, test or verification
program has been altered.

The scope audit requires a summary and complete parameter/return tags
for applicable explicit declarations and preserves significant tokens
and existing comments. It does not prove all comments semantically
correct or cover every field, enum member, implicit member or accessor.

Starting from a clean committed DOC6C2C snapshot:

```sh
dotnet run --project verification/documentation-contracts -c Release -- \
  verify-complete /path/to/clean/doc6c2c-baseline "$PWD" \
  verification/documentation-contracts/doc6de.txt /tmp/doc6de-reference.json
dotnet run --project verification/documentation-contracts -c Release -- \
  verify /path/to/clean/doc6c2c-baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6de-all.json
dotnet test TRIAD.slnx -c Release
```

## DOC6F: test and verification documentation completion

DOC6F completes the final test and verification portion of the 473-file,
5,849-declaration C# inventory. At baseline, `doc6-existing.txt` contained
3,032 declarations with structural gaps. The new scope manifest
`doc6f.txt` includes every inventoried C# file with baseline gaps and
contains 285 files and 3,035 audited declarations (the 3,032 declarations
with gaps plus declarations sharing those files that remain structurally
complete). Completion closes the 3,032 baseline gaps.

Project baseline gap counts were:

- `TernaryVm.Tests`: 2,004 declarations across 180 files.
- `TIR.Tests`: 863 declarations across 84 files.
- `TRIAD.Float.Tests`: 77 declarations across 8 files.
- `TernaryAlu.Tests`: 64 declarations across 6 files.
- `Shared` and `TIR.Differential.Tests`: 20 declarations across 5 files.
- Remaining verification C#: 4 declarations across 2 files.

The scope audit and full inventory pass with zero structural gaps:

```sh
dotnet run --project verification/documentation-contracts/ContractAudit.csproj \
  -c Release -- verify-complete /path/to/clean/baseline "$PWD" \
  verification/documentation-contracts/doc6f.txt /tmp/doc6f-scope.json

dotnet run --project verification/documentation-contracts/ContractAudit.csproj \
  -c Release -- verify-complete /path/to/clean/baseline "$PWD" \
  verification/documentation-contracts/doc6-existing.txt /tmp/doc6f-all.json
```

The pass is documentation-only. It adds XML summaries, parameter,
type-parameter and return tags and directly attached local-function
comments while preserving significant C# syntax tokens and existing
comments. It does not verify the accuracy of every prose description,
cover fields, enum members, synthesized declarations, individual
accessors or ordinary top-level behavior, or establish semantic
correctness. Test, build and guest-verification runs remain separate
acceptance evidence.
