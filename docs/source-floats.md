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

## Explicit conversions and special values

```triad
let count: ti<12> = 5;
let wide: tf<18,9> = tf<18,9>(count);
let narrow: tf<2,2> = tf<2,2>(wide);
let integer: ti<12> = TruncateToInt<ti<12>>(narrow);

let missing: tf<18,9> = tf<18,9>.nan;
let positive: tf<18,9> = tf<18,9>.infinity;
let negative: tf<18,9> = -tf<18,9>.infinity;
```

`tf<P,E>(value)` converts an integer or another float to the explicit destination
format using the active rounding mode. A literal-only argument gets its format
from the destination, so `tf<18,9>(0.1) < tf<18,9>(0.2)` is valid. Typed arguments
retain their own type while being evaluated; conversion happens afterward.
Bool and numerical trit operands are rejected. Cross-format conversion preserves
NaN and infinity. Integer variables still require an explicit conversion.

`TruncateToInt<ti<N>>(value)` truncates a typed finite float toward zero, then
checks the integer range. It ignores the nearest-rounding tie policy. NaN and
infinity trap; an out-of-range integer result also traps. A decimal argument needs
a float context, e.g. `TruncateToInt<ti<12>>(tf<18,9>(-3.75))` yields −3.

The following reserved one-argument intrinsics return bool: `IsNaN`, `IsInfinity`,
`IsFinite`, `IsZero`, `IsSubnormal`, and `IsNormal`. Each requires a typed float
operand and lowers directly to its matching `fis.*` instruction. They do not
convert numerical trits or integers. See `float-conversions.triad` and
`float-specials.triad` in `examples/triad`.

## Native execution on Apple Silicon

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/float-thirds.triad --target MacOS_ARM64 -o ./float-thirds
./float-thirds
```

This produces a standalone ARM64 executable printing `1 : tf<18,9>`. Float-bearing
programs are lowered to C# locals and branches, then compiled by .NET NativeAOT.
The exact BigInteger arithmetic runtime is compiled into the executable; the
result needs no installed .NET runtime and does not run the TIR interpreter.
This is software ternary arithmetic on a binary CPU, not hardware ternary float
instructions. See [native float details](targets.md#native-ternary-floats).

## Current limits

REBEL6 and RV32I float lowering remains unsupported. TIR float buffers work in the
interpreter and NativeAOT backend. [Source arrays](arrays.md) support `[tf<P,E>]`,
copying, push/pop, indexing, iteration, and printing. Custom
float algebra operators and a default float alias are not implemented. Apple
Silicon float programs use NativeAOT; `emit-c`, `emit-llvm`, and `emit-asm` remain
limited to the existing Clang path. Use `emit-csharp` to inspect float lowering.

Float division by zero follows the NaN/infinity rules rather than the integer
trap rule. There are no signed zeros, NaN payloads, or exception flags. Float
`<=>` remains disabled. No `float` alias/default format has been chosen.

CLI output remains an exact rational (or `nan`, `+inf`, `-inf`), not a rounded
decimal display. Execution limits count emitted TIR instructions and terminators;
unary negation therefore includes its zero constant and subtraction. BigInteger
work within one instruction is not separately charged.

### C4H-B source aliases

`float` names `tf<18,9>` (normal), and `floatp` names `tf<21,6>`
(precision-oriented). Both names are exact type aliases, including
in array declarations and explicit conversions and special values.
They do not imply an automatically inferred literal type.
`floatr` (range-oriented) remains planned; its wider exponent format
requires a separate format and target design checkpoint.
