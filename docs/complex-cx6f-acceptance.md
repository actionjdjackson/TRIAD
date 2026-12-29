# CX6F · Complex-number acceptance and M1 handoff

December 27, 2026. This is a bounded verification checkpoint for the
implementation through CX6E2, not a claim of completed M1, OS development,
hardware execution or universal backend parity. CX6F adds tests, independent
fixtures and documentation; it does not alter production instructions,
selectors, register conventions, types, layouts or source defaults.

## Implemented feature and target matrix

| Feature | Contract / scope |
|---|---|
| Types and storage | `complex`: two `tf<18,9>` values; `complexp`: two `tf<21,6>` values. Each payload is 54 trits / two F27 words, real then imaginary. |
| Scalar source | Constructors, imaginary literals, contextual real lifting, limited complex-expression inference, `+`, `-`, `*`, `/`, unary negation, `==`, `!=`, `.real`, `.imag`, `.conjugate()`, `.absSquared()`. No implicit mixed-format conversion or ordering. |
| Numerical rules | One final rounding per component for finite products/division; canonical zero and approved Option B NaN/infinity rules. |
| Typed arrays | `[complex]`, `[complexp]`; explicit array types, independent copies, indexed load/store, length, slice/concat, growth, push/pop single and bulk, function/return/iteration copy boundaries. |
| Source profiles | Default `=` copies array storage. Explicit identity source profile shares mutable named identities; immutable bindings/snapshots remain isolated. `:=`, `::=`, `.copy()`, `.deepCopy()` make independent complex array storage. |
| Interpreter | First-class typed SSA complex values, typed buffers and eager snapshots; public logical-cell, allocation and TIR instruction budgets. |
| NativeAOT | Generated C# from validated TIR, eager snapshots and host budgets; actual native publishing/execution on supported Apple Silicon .NET 10 host. |
| Digit-level ALU | Standalone complex arithmetic with independent numerical oracle and distinct logical operation/workspace metrics. |
| Expanded-v6 VM | Explicit v6 scalar FLOAT functions and pair returns; complex arrays additionally require the existing identity capability. Protected tags 32/33, two-word payloads and existing HIA selectors 3680–3694 plus HREF 3663; COW snapshots and last-use reclamation. |
| Unsupported | V5/default VM complex compilation, guest complex print/text, VM external entry for complex programs, direct NativeC11/RV32I/REBEL6 complex code, nested arrays, complex direct public entry arguments, CX7 magnitude/phase/transcendentals. |

Read [CX1](complex-numbers-cx1.md) for numerical decisions,
[CX3/CX4](complex-cx3-cx4.md) for source and TIR syntax,
[CX5A](complex-cx5a-nativeaot.md) for host lowering,
[CX5B1](complex-cx5b1-alu.md) for the digit-level ALU,
[CX5B3](complex-cx5b3-compiler.md) for VM scalar lowering,
[CX6D](complex-cx6d-guest.md) for guest ABI, and
[CX6E1](complex-cx6e1-source-tir.md) and [CX6E2](complex-cx6e2-compiler.md)
for arrays and CLI flags. See also [target support](targets.md).

## Independent evidence

There are two complementary oracles: the [CX2 rational oracle](../verification/cx2/README.md)
for scalar arithmetic, including exceptional values and rounding, and the
[CX6 Python models](../verification/cx6/README.md) for protected pair
storage, mutation and above-heap source semantics. The source generator
imports neither production code nor the heap model. It uses Python lists
(and object identity only for the opt-in mutable alias semantics) with
exact, representable integer pairs. General floating arithmetic is
verified by CX2, not inferred from these small-integer source tests.

| Fixture | Independent workload / acceptance |
|---|---|
| CX2 scalar | 172 rows of expected encoded components; exported code and digit-level tests compare to the oracle. |
| CX6B heap | 32 scenarios / 922 operations (577 accepted, 345 expected rejections). |
| CX6C mutation | 24 scenarios / 1,332 operations (1,201 accepted, 131 expected rejections). |
| CX6D guest | 24 scenarios / 1,491 operations (1,329 successful, 162 expected terminal traps); per-call result and heap state digest. |
| CX6F source | Seed 20261231; 24 successful programs and 16 intentional bounds traps balanced over both types and both source profiles. 336 modeled operations and 1,277 generated inline assertions, plus exact independent final pair checksums. |

The CX6F test matrix adds the following:

- **Interpreter:** all 40 source programs run in validated object IR and
  text-round-tripped TIR; compare results/traps to the independent fixture.
- **Exported code:** add the same 40 programs and eight independent host
  budget cases to the existing complex code corpus, executing each generated
  program twice. On Apple Silicon this test publishes and runs NativeAOT;
  on Linux it builds and executes managed C# instead.
- **Expanded-v6 guest:** 80 serialized-image executions (40 programs, each
  with/without last-use reclamation). The expected pair registers are packed
  by independent integer arithmetic, not the interpreter, FloatRounder, or
  VM codec. Check result tags, exact raw words and all normal-return
  heap/stack reclamation; check terminal traps and heap invariants on
  rejection. Complex growth does not change legacy GrowthMetrics requests
  or failures.
- **Host budget gates:** for each type, a capacity-two array and eager
  snapshot succeed at four logical cells, two allocations and seven TIR
  steps; three cells, one allocation or six TIR steps reject independently.
  Host logical cells are not guest physical words.
- **Guest heap pressure:** a 300-element capacity uses 600 payload words, two identity
  words and four backing header words (606 total). Two such ordinary
  allocations fail in a one-page (729-word) logical heap without last-use
  release but succeed with it; both paths succeed within two pages. Verify
  both scalar formats and the exact seven-step guest TIR budget gate.
- **Compiled COW transaction:** in a one-page guest heap, snapshot sharing
  fits but the first store requiring a second backing fails. At the actual
  HIASTORE instruction, compare both roots’ identity/backing topology, reference counts, live payload
  pairs, allocation counters, mapped/resident pages, registers,
  PC and SP. The trap consumes one machine step without mutating the heap
  or registers. Two pages permit the same compiled program to finish and
  reclaim all roots; both last-use profiles are exercised. Physical frame
  exhaustion was tested separately at direct heap and raw guest levels in
  CX6B–D; this new probe is logical heap exhaustion, not a substitute for
  those physical-pressure tests.

## Reproduction

Run from the repository root after applying CX6F:

```sh
python3 -B verification/cx2/oracle.py |
  diff -u verification/cx2/vectors.tsv -
python3 -B verification/cx6/generate_heap_vectors.py |
  diff -u verification/cx6/heap_vectors.tsv -
python3 -B verification/cx6/generate_mutation_vectors.py |
  diff -u verification/cx6/mutation_vectors.tsv -
python3 -B verification/cx6/generate_mutation_vectors.py --guest |
  diff -u verification/cx6/guest_vectors.tsv -
python3 -B verification/cx6/generate_source_vectors.py |
  diff -u verification/cx6/source_vectors.json -
python3 -B -m unittest discover -s verification/cx6 -p 'test_*.py' -v
dotnet test tests/TIR.Tests -c Release \
  --filter 'FullyQualifiedName~ComplexArrayAcceptanceTests|FullyQualifiedName~ComplexNativeAotTests'
dotnet test tests/TernaryVm.Tests -c Release \
  --filter FullyQualifiedName~ExpandedVmComplexArrayAcceptanceTests
dotnet test TRIAD.slnx -c Release
git diff --check
```

All five fixtures reproduced byte-for-byte on the Linux validation host.
Twelve Python tests, two focused interpreter tests, and five focused guest
tests passed. The focused exported-code test passed with the managed C#
route; the separate Apple Silicon NativeAOT integration test was skipped
on Linux. The existing D7E-4E4CD model regression also passed all 36
tests. Full Release regression on Linux:

| Project | Passed | Failed | Skipped |
|---|---:|---:|---:|
| TernaryAlu.Tests | 30 | 0 | 0 |
| TernaryVm.Tests | 980 | 0 | 1 |
| TIR.Tests | 1,074 | 0 | 7 |
| TRIAD.Float.Tests | 55 | 0 | 0 |
| TRIAD.Text.Tests | 13 | 0 | 0 |
| **Total** | **2,152** | **0** | **8** |

Seven native platform tests were skipped on Linux, and the external
simulator test was skipped because `TRIAD_R2R_SIMULATOR` was unset.
The author subsequently reported that the full CX6F acceptance run on
Apple Silicon passed (individual Mac counts were not supplied). CX6F is
accepted for its bounded scope; see [M1 resumption](ternary-vm-m1e-a.md). No tag or commit is created
by this package.

## Finish CX6, then resume M1

After author-side acceptance, record the Mac test results and commit the
bounded CX6F verification/documentation changes. The
[Phase 4 M1D audit](../verification/m1d-completion/REPORT.md) remains
historical evidence. Its above-heap generated differential follow-up was
implemented by [M1D V1](../verification/m1d-v1/generate_workloads.py) and
reported passing by the author, including the generated Sys13, source
(interpreter, expanded-v5, NativeAOT), string ownership and expected
typed-mismatch replays.

Return to the [M1 architecture contract](ternary-vm-m1a/contract.md) and
[roadmap](roadmap.md): first audit remaining P2 identity and P5 compatibility
evidence and rerun the existing external simulator test when the simulator
is available. Plan P3 privilege/fault transitions and P4 quotas, delegation,
sharing, grants and dual metadata requirements, including H–J probes.
These are separate architectural acceptance checkpoints, not missing complex
number features. Service numbers/layout or ABI changes require a separate
approval. No OPT2 scope is inferred; CX7 and CX8 remain later research,
as does OS development. The public website/playground is not modified by
this repository documentation patch.

## Limits of the claim

The fixtures sample defined, deterministic cases; they are not an exhaustive
proof of all possible programs or all machine failure orders. Host snapshots
and guest COW have equivalent value semantics but different storage and
resource budgets. Terminal traps do not imply an implicit unwinder. Actual
NativeAOT execution, external simulator validation and hardware measurements
must not be inferred from managed exported-code or VM simulation results.
