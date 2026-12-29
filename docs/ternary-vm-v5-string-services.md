# C4J-B1A — stack-staged scalar string guest services

Author decision: selectors 3655–3658 and stack staging were approved
before implementation. The register convention below was confirmed on
2026-12-20. Baseline: C4J-A protected immutable UTF-9T string primitives.
This checkpoint does not depend on the separate C4J-D1A ownership-word
primitive and does not enable automatic reclamation.

## Scope and hypothesis

Reuse the existing three-word descriptor, canonical zero reference,
generation checks, demand-zero allocation and Unicode validation.
Validate stack-staged content without a guest-sized host array, using
the existing two-unit streaming decoder and read-only destination
preflight before allocation. The expected observable behavior is identical
to the reference UTF-9T codec and C4J-A primitives for valid strings, with
atomic rejection of malformed inputs or exhausted resources. The shared
streaming helper introduces a reader delegate; no host timing or hardware
cost improvement is asserted.

The expanded-v5 guest SYS 13 services below are available only with
the explicit host constructor option enableStringServices: true.
The default remains disabled. No image format, assembler, source
compiler, TIR or legacy target changes. C4J-A host APIs remain available.

## ABI

All operands are full signed 27-trit values. Each successful call
advances PC by one, consumes one attempted VM step, sets r1 to zero,
and preserves all registers except the defined output.

| r5 | Service | Inputs | Output |
| --- | --- | --- | --- |
| 3655 | HSTRNEW | r0 scalar count, r2 UTF-9T unit count, r3 SP-relative packed payload word offset | r0 reference |
| 3656 | HSTRCHECK | r0 reference | none |
| 3657 | HSTRCOUNT | r0 reference | r3 scalar count |
| 3658 | HSTRAT | r0 reference, r2 zero-based scalar index | r3 Unicode scalar |
| 3659 | HSTRCMP | r0 left reference, r2 right reference | r3 -1/0/+1 |
| 3660 | HSTRCAT | r0 left reference, r2 right reference | r0 result reference |
| 3661 | HSTRSLICE | r0 reference, r2 zero-based scalar start, r3 scalar count | r0 result reference |

Selectors 3659–3661 and their register convention were approved by the
author and implemented in C4J-B2 (see [string operations](ternary-vm-v5-string-operations.md)).

HSTRNEW uses the fixed existing UTF-9T encoding, deriving payload words
as ceil(units/3), not reading an implicit descriptor from the stack. It
validates descriptor counts before the active stack span (including empty
spans), then validates the entire sequence and final canonical zero padding
before logical/identifier/frame preflight and publication. Negative counts,
unit counts smaller than scalar count or exceeding twice that count, or
unit counts exceeding Int32.MaxValue trap InvalidEncoding. A negative or
out-of-bounds stack offset/span traps StackBounds. Empty spans may start
at the exclusive stack end but nowhere outside the active stack.

The guest stack is read-only during HSTRNEW. The operation does not
modify SP, clear staged words, map or materialize a source page, or retain
a pointer to stack storage. Reading a demand-zero stack payload word
provides three zero UTF-9T lanes, not the null string reference; the
declared occupied lanes and decoder determine their scalar meaning.
No guest execution or stack mutation intervenes between scanning, heap
preflight and writing the independent modeled string object.
The shared scanner also checks full sequence validity for heap queries.

HSTRCHECK, HSTRCOUNT and HSTRAT preserve C4J-A identity, marker, extent,
Unicode and canonical-padding checks and trap categories. Indexing checks
complete object validity before index bounds. Null is valid for check/count
and returns count zero; indexing null traps IndexOutOfBounds.

All failure paths preserve registers, faulting PC, SP, published heap
objects, generations, mappings and frame/extent accounting (except normal
trap/attempted-step observations). Unknown services, disabled services and
unassigned selectors remain InvalidSystemCall. SYS 13 raw services remain unchanged:
this is not a hostile-guest capability model and raw assembly can still
modify or free a live object. Compiler-managed objects must remain live
for execution until C4J-D ownership enforcement is implemented.

## Gates

Tests cover stack staging, independent heap storage after popping staging
words, supplementary scalars, NUL and zero-word payloads, empty string,
register/reclamation behavior, invalid full-width operands, malformed
padding and missing continuation, stale/wrong-tag handles, logical and
physical frame preflight, selector opt-in and reserved dispatch. Existing
C4J-A string primitive tests must remain valid.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmStringServiceTests|FullyQualifiedName~ExpandedVmStringObjectTests'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test TRIAD.slnx -c Release
```

C4J-B1B adds compiler lowering of literals using stack staging and
execution-lifetime per-literal caches; C4J-B2 adds compare/concat/slice.
See their separate contracts and validation gates.
