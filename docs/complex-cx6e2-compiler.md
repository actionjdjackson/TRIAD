# CX6E2 · Expanded-v6 protected complex array compiler

CX6E2 connects the typed complex arrays from [CX6E1](complex-cx6e1-source-tir.md)
to the [CX6D guest ABI](complex-cx6d-guest.md). It does not add instructions,
selectors, tags, result metadata or change the default source semantics.
Both formats coexist with previously supported identity-enabled buffers.

## Explicit execution profile

The expanded-v6 image **and** array-identity capability are required.
The existing CLI identity flag selects the opt-in source profile when compiling
a source file; the flag must also be passed at execution:

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/triad/complex-arrays.triad -o /tmp/cx6e2.tvm --expanded-v6 --string-array-identities
dotnet run --project tools/TernaryVm -c Release -- run /tmp/cx6e2.tvm --string-array-identities
```

The example's mutable array aliases share identity in this explicit source
profile, so the result is `5 + 15i`. To run the *default-copy* source profile
on the same protected target, emit ordinary TIR first:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- emit-tir examples/triad/complex-arrays.triad > /tmp/cx6e2.tir
dotnet run --project tools/TernaryVm -c Release -- compile /tmp/cx6e2.tir -o /tmp/cx6e2.tvm --expanded-v6 --string-array-identities
dotnet run --project tools/TernaryVm -c Release -- run /tmp/cx6e2.tvm --string-array-identities
```

This returns `6 + 8i`. The API independently selects source semantics with
`TriadCompiler.Compile` or `CompileWithArrayIdentities`; pass the validated
program to `TernaryVmBackend.Compile` with `expandedV6: true`,
`enableStringServices: true`, `enableStringOwnership: true`,
`enableStringArrays: true`, `enableStringArrayIdentities: true`.
Adaptive and bulk operations additionally require the existing
`enableAdaptivePush` and `enableStringArrayBulkMutation` flags.
Optional `expandedStringLastUse` performs managed-root last-use reclamation.
The compiler does not substitute identity source semantics for ordinary
TIR copies. Raw static reclamation remains unsupported in this v6 profile.

## Lowering and ownership

- Pair SSA homes remain two adjacent stack words, real followed by imaginary.
  Buffer homes are one protected identity handle. Allocation uses HIANEW
  with signed tag 32/33, and every typed call loads the absolute tag into r4.
  No raw backing loads or stores are used for complex arrays.
- HIALOAD/HIAPOP results are moved from r3/r6 to the normal pair r0/r1.
  HIASTORE, HIAAPPEND and HIAPUSHADAPT load the imaginary word into r6.
  Capacity, reserve, copy, snapshot, slice/concat and bulk mutation reuse
  the existing identity services. Explicit complex deep copies lower to
  HIACOPY through `mem.copy` (raw HIA deep-copy equivalence remains CX6D).
- Forwarded aliases and `tselect3` borrow a handle and retain before
  replacing an owning home. Each newly allocated/copied/sliced/popped
  buffer result transfers its fresh owner. On mixed-width edges each
  nontrivial managed input is staged with a counted owner **before**
  destination replacement; pair words are captured simultaneously.
  Same-home managed inputs need no retain/release. Last-use release
  follows the existing ownership analysis, after edge transfers.
- Normal return releases remaining homes and preserves both return words
  in scratch storage across HREF calls. Both stack and heap are reclaimed.
  Separate LDSP/STSP operations are not pair-atomic; an instruction or
  memory trap is terminal, not an implicit unwinder for partial spills.
- Public `.count` remains `ti<40>`. In the identity-enabled v6 backend,
  comparison of already-admitted word-bounded counts preserves mathematical
  order. The existing managed length-minus-count proof now accepts complex
  buffer lengths, with the same conservative signed-word proof; arbitrary
  wide arithmetic, wide block parameters and unproven counts still reject.
  Complex snapshot iteration uses a hidden `ti<27>` index and a captured
  snapshot length: both the host array length and guest bound fit a word,
  and no public type or copy boundary changes. This changes the emitted
  loop's TIR instruction sequence (length need not be re-read each iteration).
- Each executed TIR instruction/terminator consumes one budget unit.
  Machine instructions, stack words and protected memory traffic remain
  distinct costs. Complex reserve remains outside legacy GrowthMetrics.

## Verification

The common host source corpus runs on both formats through default-copy,
identity, adaptive and geometric growth profiles. The VM tests replay the
same cases from validated IR and text with last-use reclamation on/off,
compare exact results, and check zero live handles, live heap words and
stack/heap frames at HALT. Additional cases exercise canonical zero,
all compiler-exposed HIA operations, complex pair return, mixed-width
cyclic/duplicate edge arguments, select aliases, repeated allocation,
coexisting string/primitive arrays, fixed capacity and bounds traps,
unsafe wide count rejection, exact TIR budgets and explicit CLI gates.
The existing CX6D raw guest differential still covers HIADEEPCOPY and
protected failure atomicity independently.

```sh
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVmComplex|FullyQualifiedName~ComplexTargetTests'
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~Complex
dotnet test TRIAD.slnx -c Release
```

[CX6F](complex-cx6f-acceptance.md) adds the independent generated cross-backend
differential, resource/stress verification and consolidated documentation.
Guest complex print/text, external entry, legacy slot reuse and direct
NativeC11, RV32I and REBEL6 complex compilation remain unsupported.
The v5 compiler and v6 scalar-only paths retain their existing gates.
No physical ternary hardware performance claims are made.
