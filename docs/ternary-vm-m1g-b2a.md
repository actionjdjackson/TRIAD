# M1G-B2A · Scalar FLOAT and standalone M1 executable

December 27, 2026. The author reported [M1G-B1](ternary-vm-m1g-b1.md)
passing. This checkpoint completes the next bounded execution-integration
step of M1G-B: encoded scalar FLOAT functions and a direct isolated
runner. The hypothesis is that both existing canonical 27-trit formats
can execute with identical numerical words, faults and attempted-step
accounting to the existing digit-level VM without importing any legacy
or expanded executor. The standalone runner should preserve the strict
M1 loader/processor boundary even when built alongside the other tools.

## Scope

- Primary opcode 26, existing scalar FLOAT functions 1–11 only.
- Explicit format ID 0 = `tf<21,6>`, ID 1 = `tf<18,9>`; no new
  format, opcode, guest register assignment, image version or tag.
- Existing scalar mode numbers, including the two nearest tie rules,
  the eight comparison predicates, six classifications and FCVT's
  opposite-format source rule.
- Complex functions 14–21 and other reserved functions remain
  InvalidOpcode. Version 6 images remain rejected. The established
  expanded-v6 complex implementation is unaffected.

| Function | Successful operation |
|---|---|
| FADD, FSUB, FMUL, FDIV | Exact arithmetic and one correctly rounded result |
| FNEG | Negation, including canonical infinities, NaN and zero |
| FCMP, FCLASS | Numeric bool result, 0 or 1 |
| ITOF | Signed 27-trit integer to selected float format |
| FTOI | Finite float truncation toward zero, checked 27-trit range |
| FCHK | Validate a canonical float word with no register output |
| FCVT | Explicit conversion from the opposite scalar format |

The canonical exponent/significand layout and special encodings are
unchanged from the [float instruction contract](ternary-vm-contract.md).
Unused fields and reserved format/mode values are checked before
operands. Raw word zero is not canonical float zero. Raw loads/stores
and protected moves retain their earlier numeric/tag behavior; they
do not normalize float data. Owning operands cannot be read numerically.
The decoder checks left source before right source; FCHK checks only
its source. All results are staged before numeric publication, and an
owning destination cannot be overwritten. Arithmetic exceptions,
InvalidFloatEncoding and InvalidFloatConversion are precise internal
M1 diagnostics, not new numeric trap-immediate assignments. Nonfinite
FTOI traps; floating division by zero follows the existing infinity/
NaN rules rather than the integer divide-by-zero trap.

An admitted FLOAT attempt costs exactly one VM step, including
denials and FCHK. No additional heap or data mapping is required.
M1 continues to be the host-reference implementation: the isolated
core uses TRIAD.Float's existing exact rational arithmetic rather than
hardware-style trit ALU microsteps. No binary floating-point shortcut
is used. The separate digit-level ALU/VM is an independent
differential control in tests. Legacy and expanded executors keep
their own unchanged digit-level arithmetic and counters. M1 ALU work
and physical timing are **unmeasured**, not zero.

## Standalone runner

```sh
dotnet run --project tools/TernaryVm.M1 -c Release -- \
  run examples/ternary-vm/m1-scalar-float.tvm \
  --memory-words 729 --max-steps 6
```

The sample contains six encoded words: load integer 6 into r1, convert
to range F27, load integer 3 into r2, convert, divide into r0, HALT.
Its display is `HALT result=2 steps=6`. The separate command has only
a `run` operation, not a compiler or assembler. Build it alone with
`dotnet build tools/TernaryVm.M1 -c Release`; alternatively run its
DLL using the .NET 10 runtime. Its project dependencies are
TernaryVm.M1.Core, TRIAD.Architecture and TRIAD.Float.

The runner admits one trusted User-mode process with a fresh private
root, at the declared entry point, then attempts instructions until
HALT or precise denial. No automatic recovery, guest-selected modes,
external monitor, version dispatch or fallback. The command checks
positive decimal aligned memory words (729 through 387420489, default
531441) and positive decimal step budget (default 100000) before loading.
Duplicate/unknown options are rejected; no resizing during execution.
The run loop consumes the existing budget gate, including the
budget-before-fetch rule. After result observation the context is
closed, consuming its private mappings and owners even after a trap.

| Host exit code | Meaning |
|---|---|
| 0 | HALT; the diagnostic contains the r0 result and attempted steps |
| 1 | Precise guest stop, or invalid float result display metadata at HALT |
| 2 | Invalid arguments, unavailable image, or load denial |

The final diagnostics use stderr as in the established VM CLI.
The result metadata controls host presentation only; it does not
retroactively rewrite a successful HALT into a guest fault. When
result metadata is raw, r0 is shown as its signed word; with either
float format, the word must decode canonically before decimal
presentation. No guest I/O or selector beyond CopyWords (4375) is
bound. New receipt-based allocation/ownership services still need
review before guest exposure.

## Verification

The independent Python standard-library oracle uses exact fractions
and monotone positive ranks, including the hypothetical next rank
at overflow, with seed 20261227. It covers canonical zero and
subnormals, near-boundary normals, extreme exponent/magnitude values,
infinities, NaN, random signed values, conversion and classification,
two tie policies and malformed operands. It emits 2,270 rows:

| Outcome | Count |
|---|---:|
| Success | 2,216 |
| InvalidFloatEncoding | 44 |
| InvalidFloatConversion | 6 |
| ArithmeticOverflow | 4 |

The test materializes each raw input with actual encoded LI/MUL3/ADDI
instructions, alternates destination aliases, and executes the FLOAT
word in the isolated M1 processor. It checks the complete register bank,
attempted steps, PC, precision of fault, tags, memory ledger and
reclamation, then compares the same program to the established
version-4 digit-level VM as a second, independent control. Dedicated
tests cover malformed fields and unbound complex function IDs, owner
protection and source-first ordering, stack spills/demand-zero denial,
runner result presentation, admission, budget, stack limits and rejection
of incompatible image profiles. The prior integer tests remain unchanged
except updating the reserved-function test name.

```sh
python3 -B verification/m1g-b2a/generate.py |
  diff -u verification/m1g-b2a/vectors.tsv -
python3 -B -m unittest discover -s verification/m1g-b2a -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1FloatExecution|FullyQualifiedName~M1Runner'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance record

Linux x64 .NET 10.0.100: focused Release 72 passed, zero failures
and skips (7 new test methods). All nine M1E-A/B/C, M1F-A/B1/B2,
M1G-A/B1/B2A Python fixtures reproduced byte-for-byte; 15 model
tests passed. Unfiltered Release solution run exited successfully:
2,220 passed, zero failed, eight skipped. TernaryAlu 30, TernaryVm
1,048 (+1 skip), TIR 1,074 (+7 skips), TRIAD.Float 55, TRIAD.Text
13. The eight skips were the seven platform-dependent native/AOT
cases and the unconfigured external simulator.

A fresh archive of the exact accepted M1G-B1 baseline, updated with
this checkpoint, built `tools/TernaryVm.M1` independently: zero
warnings/errors. The fresh standalone and solution output dependency
manifests and runtime configurations were byte-identical. The
standalone directory contained exactly the four local project
assemblies TernaryVm.M1, TernaryVm.M1.Core, TRIAD.Architecture and
TRIAD.Float. Running the sample in the standalone build yielded
`HALT result=2 steps=6`; lowering its budget to five steps in the
solution build yielded `TRAP VmInstructionLimit at pc=5 steps=5`.
These are dependency/package and functional observations, not the
full P5 normalized code or loaded-module comparison.

The author subsequently accepted this checkpoint and approved the next
family-6 service ABI. No commit or tag was made here.

## Remaining boundary

[M1G-B2B](ternary-vm-m1g-b2b.md) records the approved ABI and subsequent
guest bindings for owned page extents, reference-free word objects and
consuming ownership operations. M1H
quota delegation, M1I shared grants and M1J modeled metadata remain
open. A separate executable and dependency manifest are preliminary
structural evidence toward P5; the full generated-code,
loaded-module, legacy fixture and alternating measurement gates
are not closed here. No M1 source compiler, complex-number M1 image
profile, guest OS, external simulator or physical ternary performance
claim is made.
