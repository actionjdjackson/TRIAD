# CX6D · Expanded-v6 protected complex array guest services

[CX6A](complex-cx6a-storage-proposal.md) records the approved layout and
pair-register ABI. [CX6B](complex-cx6b-protected-heap.md) and
[CX6C](complex-cx6c-mutations.md) implement the protected heap operations.
CX6D connects those operations to the actual expanded VM interpreter; no
compiler, source language or TIR type capability is changed.

## Capability and compatibility

Both conditions must hold: the image is TRIADVM 6 and the existing
array-identity runtime capability is enabled (CLI
`--string-array-identities`). The machine derives the internal complex
capability from that conjunction; no new runtime flag, selector, opcode
or image metadata is added. A v5 image with identities enabled still
rejects tags 32–80, and v6 without identities rejects HIA calls.
Tags 34–80 remain reserved in the new profile. Negative signed tags 32/33
retain fixed capacity. V1–v4 do not implement these HIA selectors.

The trusted identity backing kind determines whether a call is routed
to the string, scalar primitive or complex path. A typed operation
checks r4 against the validated protected backing tag; string calls
continue to ignore r4. Raw heap access and legacy string-array selectors
cannot access a complex identity or its backing. HREF remains
type-agnostic. Adaptive and bulk capabilities remain separately gated,
including policy -1 even when a bulk push would fit without growth.

## ABI

The existing `SYS 13`, r5 selector and r1 successful status convention
are retained. Tag 32 has two tf<18,9> components; tag 33 has two
tf<21,6> components. The register words are canonical scalar F27 words,
not raw protected-storage zero sentinels.

| Selector | Input (in addition to r5) | Output on success, besides r1 = 0 |
| --- | --- | --- |
| 3663 HREF | r0 identity, r2 retain +1 / validate 0 / release -1 | — |
| 3680 HIANEW | r0 length, r2 capacity, r3 signed tag | r0 identity |
| 3681 HIAINFO | r0 identity, r4 expected tag | r2 length, r3 capacity |
| 3682 HIALOAD | r0 identity, r2 index, r4 expected tag | r3 real, r6 imaginary |
| 3683 HIASTORE | r0 identity, r2 index, r3 real, r4 expected tag, r6 imaginary | — |
| 3684 HIAAPPEND | r0 identity, r2 real, r4 expected tag, r6 imaginary | — |
| 3685 HIAPOP | r0 identity, r4 expected tag | r3 real, r6 imaginary |
| 3686 HIARESERVE | r0 identity, r2 minimum capacity, r4 expected tag | — |
| 3687 HIAPUSHADAPT | r0 identity, r2 real, r4 expected tag, r6 imaginary | — |
| 3688 HIACOPY | r0 identity, r4 expected tag | r0 independent identity |
| 3689 HIADEEPCOPY | r0 identity, r4 expected tag | r0 independent identity |
| 3690 HIASNAPSHOT | r0 identity, r4 expected tag | r0 independent identity sharing backing |
| 3691 HIAPUSHMANY | r0 destination, r2 source, r3 policy, r4 expected tag | — |
| 3692 HIAPOPMANY | r0 identity, r2 count, r4 expected tag | r3 independent suffix identity |
| 3693 HIASLICE | r0 identity, r2 start, r3 count, r4 expected tag | r0 independent slice identity |
| 3694 HIACAT | r0 left, r2 right, r4 expected tag | r0 independent concatenated identity |

For complex calls only, HIALOAD and HIAPOP publish r3 and r6 after both
components have been accepted. All other registers are preserved except
the outputs listed above. Input-only r6 is preserved, as is r8, the TIR
budget register. Old scalar and string calls preserve r6. Trapped calls
preserve all registers, stack pointer and faulting instruction PC; the
faulting machine step is counted. The protected heap performs the
atomicity guarantees from CX6A–C. Complex reserves do not enter the
legacy scalar growth request/relocation counters.

## Independent guest replay

`verification/cx6/generate_mutation_vectors.py --guest` produces a
separate deterministic fixture from the independent model, seed
20261230. It uses 24 scenarios (12 per format), 1,491 operations,
1,329 accepted and 162 expected rejections. All 15 HIA selectors and
HREF occur in both format streams. Unlike a direct heap replay,
`ExpandedVmComplexArrayGuestTests` assembles LI, stack loads/stores,
and SYS 13 instructions and executes them on ExpandedVmMachine.
It checks the documented output/clobber contract, exact load/pop/info
outputs, PC/step behavior, and the model's state digest (each active
pair, identity/backing topology and reference counts, signed tag, length,
capacity, live words and mapped/resident pages). Because traps are
terminal, each rejected operation is executed at the end of a freshly
replayed successful prefix; the main successful sequence continues in
a separate image, with complete reclamation. Profiling is enabled on
half the scenarios. Earlier direct-heap fixtures are unchanged.

Focused cases additionally check version and capability gates, legacy
r6 preservation, mixed formats, protected raw/legacy access rejection,
stale references, malformed imaginary result word rejection, and
page-crossing stores with one or two available frames. The frame-pressure
test uses a separate host-installed raw heap blocker; malformed stored
components are host fault injection, not a guest bypass. CLI tests
assemble and run a raw v6 complex array image with and without the
existing flag. No physical hardware performance claim is made.

Reproduce:

```sh
python3 -B verification/cx6/generate_mutation_vectors.py --guest |
  diff -u verification/cx6/guest_vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVmComplexArray|FullyQualifiedName~ExpandedVmComplexCliTests'
dotnet test TRIAD.slnx -c Release
```

## Boundary and next work

[CX6E1](complex-cx6e1-source-tir.md) adds typed source/TIR buffers and
interpreter and NativeAOT semantics. [CX6E2](complex-cx6e2-compiler.md) connects expanded-v6
protected compiler lowering with the established default-copy/opt-in-identity
source boundary; [CX6F](complex-cx6f-acceptance.md) provides generated cross-backend and resource/budget verification and documentation consolidation. The raw v6 guest ABI does
not add a separate exact-growth, clear or shrink selector. Ordinary
pair-stack spills are not atomic heap operations. No new selector,
compiler default, unsupported-target fallback or external simulator
execution has been introduced.
