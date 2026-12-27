# Complex scalars in source and the TIR interpreter

CX3 and CX4 implement the December 26, 2026 decisions for first-class
complex values and limited local inference. They use [CX1 arithmetic](complex-numbers-cx1.md)
and the CX2 reference library. Run the [example](../examples/triad/complex.triad)
from the repository root with .NET 10.

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/complex.triad
```

The five printed lines are `4 + 2i`, `11 - 2i`, `-1 + 2i`, `3 - 4i` and
`25`. The CLI then reports `true : bool`.

The [orbit example](../examples/triad/complex-orbit.triad) iterates
`z = z * z + c` from zero with `c = -0.75 + 0.1i`. It prints `33` at the
first squared magnitude above four for the default format. The decimal
literal 0.1 rounds to the component format before the loop. This small
example exercises repeated arithmetic, control flow and a complex loop
variable. It is not a performance benchmark.

## Source rules

| Type | Component | Constructor |
|---|---|---|
| `complex` | `float` or `tf<18,9>` | `complex(3, 4)` |
| `complexp` | `floatp` or `tf<21,6>` | `complexp(3, 4)` |

An attached lowercase `i` makes a numeric literal imaginary. Examples include
`4i`, `4.0i` and `1.5e-3i`. A standalone `i` remains an identifier. Whitespace
does not imply multiplication. Constructor arguments evaluate once, left
to right. Bare imaginary literals default to `complex` when no more precise
context is available. An annotated pair or a typed operand can supply precision.

Numeric literals use contextual component rounding. A matching typed real
lifts to a pair with imaginary zero. Convert typed integers explicitly with
`float(n)` or `floatp(n)`. To change the component format construct a new
pair, for example `complexp(floatp(z.real), floatp(z.imag))`. Mixed typed
formats are rejected. Use a read-only property to extract a component.
Assign a new pair to replace a mutable value.

```triad
let z: complex = 3 + 4i
let w = z.conjugate()
let x = z.real
let energy = z.absSquared()
let equal = w == z
var scaled = 2 * z
scaled = -scaled
```

A local declaration may omit its type for a complex result or an operation
directly on a complex operand, including a projection or equality test.
Other declarations still need annotations. Use `let` for local immutable pairs.
Module-level complex constants are unsupported. Function signatures remain typed.
The new type names are reserved. Positive and negative unary signs, addition,
subtraction, multiplication, division, equality and inequality are supported.
Ordering, spaceship comparisons, remainder and implicit component loss are
rejected. NaN makes numeric equality false. Host representation equality
compares the stored component encodings for round-trip tests.

## Typed SSA operations

Let C denote either pair type and F its matching component. Both operands
of a binary pair operation must have the same type. The rounding token is
the active scalar tie policy. Only operations shown with a mode accept one.

| Instruction | Inputs | Result |
|---|---|---|
| `cx.make` | F, F | C |
| `cx.add`, `cx.sub`, `cx.mul`, `cx.div` | C, C, mode | C |
| `cx.neg`, `cx.conj` | C | C |
| `cx.eq`, `cx.ne` | C, C | bool |
| `cx.real`, `cx.imag` | C | F |
| `cx.abs2` | C, mode | F |

```text
func @square_i() -> complex {
entry:
    %zero: tf<18,9> = fconst 0, 1, evenrank
    %one: tf<18,9> = fconst 1, 1, evenrank
    %i: complex = cx.make %zero, %one
    %square: complex = cx.mul %i, %i, evenrank
    ret %square
}
```

The example costs five TIR steps including return. Each executed complex
instruction costs one step. Operand construction, real lifting, branches,
output and terminators consume their own steps. Unary plus reuses its input.
The interpreter calls the CX2 library directly. Its exact intermediate
arithmetic is not included in ALU counters. A TIR step is not a hardware cycle.

Complex values may flow through block parameters and returns. External complex entry
arguments are unsupported. At CX4, arrays of pairs and VM code generation were gated; see [CX5B3](complex-cx5b3-compiler.md) for v6 scalar lowering and [CX6E1](complex-cx6e1-source-tir.md) for host complex arrays.
[CX5A](complex-cx5a-nativeaot.md) adds NativeAOT lowering; the interpreter and
NativeAOT share reference arithmetic. No protected tags, register conventions
or selectors change. [CX5B](complex-cx5b-vm-proposal.md) covers digit-level and
VM execution; CX6 covers array storage.

## Reproduction

```sh
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~Complex
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ComplexTargetTests
dotnet test TRIAD.slnx -c Release
```

The TIR differential test constructs typed programs from the 172 CX2 rows.
It compares 1,892 encoded components against the existing independent oracle.
Separate source tests reparse emitted TIR and check the resulting values.
