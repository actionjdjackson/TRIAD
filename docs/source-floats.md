# TRIAD source floats

The frontend now accepts explicit ternary float types and lowers them to the
[typed TIR float instructions](tir-floats.md). Run the example with:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/float-thirds.triad
```

```triad
@rounding(evenRank)
func main() -> tf<18,9> {
    let third: tf<18,9> = 1.0 / 3.0;
    return third + third + third;
}
```

Output: `1 : tf<18,9>`.

## Types and literals

`tf<P,E>` specifies precision and exponent width in trits. The reference-backed
frontend permits P from 2 through 256 and E from 2 through 9. There is no `float`
alias or inferred default float format.

Decimal and scientific literals include `0.1`, `12.5`, `1e3`, and `2.5E-4`.
Digits are required on both sides of a decimal point; `.5` and `1.` are rejected.
They are parsed as exact BigInteger rationals, then rounded directly to the
contextual ternary format. No binary float parsing takes place. Both the written
exponent and resulting decimal scale must be within −10,000 through +10,000.
The existing 100,000-character source limit also applies.

A declaration, assignment, return, function parameter, or typed operand supplies
the format. An integer-spelled literal such as `1` may initialize a float directly;
an already typed integer variable cannot. Different float formats cannot mix.
For example, `let x: tf<18,9> = 0.1; return x < 0.2;` provides the comparison's
format through `x`. Literal-only float comparisons such as `0.1 < 0.2` lack a
format and are rejected; introduce a typed local first.

## Operations and control flow

Matching float formats support `+`, `-`, `*`, `/`, unary `+`/`-`, and local
`+=`, `-=`, `*=`, `/=`. Each literal and binary arithmetic operation rounds once;
expressions retain source evaluation order with no reassociation or fusion.
Unary minus lowers to zero minus the operand, preserving NaN/infinity behavior
and the canonical unsigned zero. `%`, logical trit operations, and float `++`/`--`
are unsupported.

The ordinary comparisons `<`, `<=`, `>`, `>=`, `==`, `!=` return bool and lower to
NaN-aware TIR predicates. With NaN, `!=` is true and all the others are false.
Float `<=>` is rejected because an unordered result cannot be encoded as an
ordering trit. Floats have no implicit truthiness.

Float parameters and results work with existing bounded function inlining,
mutable locals, loops, if/else merges, and lazy three-way selection. The selector
of a three-way expression must still be a numerical trit.

## Lexical rounding

The default is nearest with `evenRank` ties. The second mode is nearest with
`nearestTiesTowardZero` ties; **it is not truncation or directed rounding**.
For example in `tf<2,2>`, the midpoint `5.0` rounds to 6 under evenRank and 4 under
nearestTiesTowardZero, but `5.1` rounds to 6 under either mode.

```triad
@rounding(evenRank); // file default for subsequent function definitions

@algebra(std)
@rounding(nearestTiesTowardZero)
func midpoint() -> tf<2,2> {
    return 5.0;
}

func main() -> tf<2,2> {
    var x: tf<2,2> = 5.0;
    @rounding(nearestTiesTowardZero) {
        x = 5.0;
        @rounding(evenRank) { x = 5.0; }
    }
    return midpoint(); // 4: the callee retains its defining rounding mode
}
```

Function attributes override the file default. Blocks inherit the surrounding
mode, replace it lexically, and restore it on exit. Function arguments evaluate
in the caller's mode; the function body uses its defining mode. Rounding and
algebra are independent attributes: function attributes can be stacked, while
block attributes are combined by nesting blocks. Float arithmetic is provided by
`std`; a custom algebra must inherit `std` or explicitly enter `@algebra(std)` to
use it. Custom float operator definitions remain unsupported.

## Current limits

This runs in the TIR interpreter. All three native targets still reject floats;
there is no silent substitution of Apple Silicon binary floating-point behavior.
Explicit source conversions, named NaN/infinity literals, classification intrinsics
(such as `IsNaN`), float buffers, and a default float alias are not implemented.
TIR already has explicit conversions, special constants, and classification.
Arithmetic can produce NaN/infinity (for example `0.0 / 0.0` and `1.0 / 0.0`).
Float division by zero follows those special-value rules rather than the integer
trap rule. There are no signed zeros, NaN payloads, or exception flags.

CLI output remains an exact rational (or `nan`, `+inf`, `-inf`), not a rounded
decimal display. Execution limits count emitted TIR instructions and terminators;
unary negation therefore includes its zero constant and subtraction. BigInteger
work within one instruction is not separately charged.
