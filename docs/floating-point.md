# Floating-point reference arithmetic

`TRIAD.Float.FloatArithmetic` implements `Add`, `Subtract`, `Multiply`, and
`Divide` for the existing balanced-ternary reference format. All operands are
validated `TernaryFloat` instances. Each operation requires equal `FloatFormat(P,E)`
values and an explicit `TieMode`; no mixed-format promotion occurs. Equivalent
format instances are accepted. Null operands, mismatched formats, and unknown
rounding modes are rejected even when an operand is NaN or infinity.

Finite operands are converted to exact `BigInteger`-based rationals. The exact
result is rounded once through `FloatRounder`. No binary `float` or `double` is
used. This preserves the existing normalized/subnormal encoding, exponent-boundary
rounding, gradual underflow, canonical zero, and overflow-midpoint rules.

`EvenRank` selects the even-ranked representable magnitude at an exact midpoint.
`TowardZero` selects the smaller magnitude **only at ties**; both modes otherwise
round to nearest. It is not directed round-toward-zero for every inexact value.

## Use from C#

Reference the `src/TRIAD.Float/TRIAD.Float.csproj` project:

```csharp
using Triad.Float;

var format = new FloatFormat(18, 9);
var mode = TieMode.EvenRank;
var third = FloatRounder.Round(new Rational(1, 3), format, mode);
var twoThirds = FloatArithmetic.Add(third, third, mode);
var one = FloatArithmetic.Add(twoThirds, third, mode);
var exact = one.ToExactRational(); // 1/1
```

`tf<18,9>` is the existing 27-trit reference format (18 significand trits and
9 exponent trits). This does not declare a source-language default or establish
compatibility with a hardware floating-point encoding.

## Special values

There is one canonical zero, one NaN encoding, and signed infinities. Arithmetic
returns these values rather than throwing integer-style overflow/division traps.

| Operation | Result |
|---|---|
| Any operation with NaN | NaN |
| Opposite infinities added | NaN |
| Same infinity subtracted from itself | NaN |
| Infinity times zero, in either order | NaN |
| Zero divided by zero | NaN |
| Infinity divided by infinity | NaN |
| Finite nonzero divided by zero | Infinity with the numerator's sign |
| Infinity divided by zero | Infinity with the numerator's sign |
| Finite divided by infinity | Canonical zero |
| Other infinity products/quotients | Infinity with the algebraic sign |

Canonical zero has no negative sign. Division by it therefore preserves the
numerator's sign. These are explicit reference-library rules, not a claim of
bit-for-bit IEEE binary floating-point compatibility. There are no NaN payloads,
signaling NaNs, exception flags, or configurable floating-point traps.

Overflow uses the midpoint between the largest finite number and the hypothetical
next normal number beyond the exponent range. An exact midpoint follows the
selected tie policy; it does not automatically round to infinity under every mode.
Cancellation and underflow always produce the same canonical zero encoding.

## Verification and integration boundary

Tests enumerate every finite operand pair in `tf<2,2>` for all four operations and
both tie policies (excluding zero divisors from the finite oracle). The independent
oracle enumerates representable values and their exact distances; it does not call
the production rounder. Separate tables cover all pairs of negative infinity,
negative one, zero, positive one, positive infinity, and NaN. Boundary tests cover
ties, subnormals, overflow, exact thirds, random larger formats, and extreme
exponents in `tf<18,9>`.

This milestone completes the arithmetic reference library. The TIR parser, validator, and interpreter now expose [typed float operations](tir-floats.md), including explicit conversions and NaN-aware Boolean predicates. The TRIAD source parser now supports [typed float syntax and rounding scopes](source-floats.md). TIR float buffer elements now support exact loads/stores and canonical zero initialization. The Apple Silicon NativeAOT backend compiles these exact helpers and is tested against the interpreter; REBEL6/RV32I float lowering remains unsupported. Float `<=>` remains disabled; TIR uses explicit ordered/unordered predicates rather than encoding NaN as a trit. No associativity, distributivity, or other exact-real rewrite
is assumed for rounded arithmetic.

The reference uses exact arbitrary-precision arithmetic with `int` exponents.
Very large format parameters can be expensive in time or memory; this is a
correctness reference, not an optimized floating-point runtime.
