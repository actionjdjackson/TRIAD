# CX5B2 · Raw complex VM instructions

The [approved guest contract](complex-cx5b2-abi-proposal.md) is implemented
in the instruction codec, assembler, expanded machine and image/CLI result
handling. This is raw guest execution, not compiler integration. CX5B3
will lower source and TIR complex scalars to this image capability.

## Capability and operands

Select image version 6 explicitly (`--image-version 6` for the assembler).
The existing FLOAT primary opcode 26 has eight complex functions:

| ID | Assembly | Result |
|---:|---|---|
| 14 | `CADD rd, ra, rb, EvenRank` | Pair |
| 15 | `CSUB rd, ra, rb, EvenRank` | Pair |
| 16 | `CMUL rd, ra, rb, EvenRank` | Pair |
| 17 | `CDIV rd, ra, rb, EvenRank` | Pair |
| 18 | `CNEG rd, ra` | Pair |
| 19 | `CCONJ rd, ra` | Pair |
| 20 | `CABS2 rd, ra, EvenRank` | Scalar F27 |
| 21 | `CCMP rd, ra, rb, equal` | Scalar bool |

The rounding operands also accept `TowardZero`. Comparison accepts
`equal` or `notEqual` (NaN is not numerically equal). The default format
is tf<21,6> (complexp); append `.R` for tf<18,9> (complex). A pair base
must be r0, r2, r4 or r6, with real first and imaginary second. Scalar
destinations may be any normal register r0–r8, including a source component.
The future compiler will reserve r8 for its existing TIR budget. Inactive
fields are literal zero, not encoded register zero.

The v6 memory geometry, existing instructions, monitor services and
opt-in heap flags match v5; versions 1–5 retain their earlier capabilities.
Neither new primary opcodes nor SYS selectors nor protected element tags
are required. The existing assembler's automatic version selection is
unchanged, and complex assembly without explicit version 6 is rejected.

## Raw example

```asm
FLI.R r0, 2, EvenRank
FLI.R r1, 3, EvenRank
FLI.R r2, 4, EvenRank
FLI.R r3, -1, EvenRank
CMUL.R r0, r0, r2, EvenRank
HALT
```

Assemble with:

```sh
dotnet run --project tools/TernaryVm -c Release -- assemble pair.asm -o pair.tvm --image-version 6
```

For this example, insert the exact line `result complex` immediately
after the `entry 0` line in the serialized image. Alternatively, construct
the image via `TernaryVmImage` with `version: 6` and
`resultFormat: TernaryVmResultFormat.Complex`. Then run:

```sh
dotnet run --project tools/TernaryVm -c Release -- run pair.tvm
```

Expected displayed result: `11 + 10i`. The result metadata is explicit
and optional; without it, r0 is a raw integer. Use `result complexp` for
the precision format. The CLI validates both returned words according to
the selected format. Raw or scalar result metadata does not inspect r1.

## Failure and measurement

The decoder rejects unassigned or gated functions as InvalidOpcode and
invalid fields as InvalidEncoding. The execution path captures all active
source components in order, using the scalar strict F27 decoder (raw zero
is not canonical float zero). A malformed word traps InvalidFloatEncoding,
with no destination writes or change to complex metrics. Results and the
next metrics snapshot are prepared before either register word is committed.
There are no heap accesses. Successful operations advance PC once; failed
attempts consume one step and preserve the faulting PC. A pair operation
can overwrite a source pair; a scalar result can overwrite either component
after capture. The existing individual stack and memory instruction
transaction rules are unchanged; no pair-memory atomicity is promised.

`ExpandedVmMachine.ComplexMetrics` sums the digit-work counters and
takes the maximum of each vector high-water mark, separately from
`FloatMetrics`. These are algorithm work counters, not physical cycles,
guest word transfers, or total live host storage.

## Verification

The raw VM tests enumerate all 1,808 legal function/format/mode/register
combinations, exercise explicit capability and malformed fields, and replay
all 172 independent CX2 vectors (1,892 packed component results) through
actual assembled v6 guest instructions. Additional tests cover overlap,
NaN equality, scalar destination overlap, traps before publication, step
limits, disabled legacy capability, and strict pair/scalar result display.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmComplex'
dotnet test TRIAD.slnx -c Release
```

[CX5B3](complex-cx5b3-compiler.md) implements compiler pair spill homes,
mixed scalar/pair parallel copies, control-flow and TIR budgets,
compiler-level differential replay and memory-pressure tests. CX6 owns complex protected arrays and multiword
transactions. Native direct targets, external complex entry arguments and
guest complex text services remain out of scope.
