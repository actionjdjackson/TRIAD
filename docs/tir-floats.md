# Typed floating-point TIR

TIR now supports `tf<P,E>` values using the existing `TRIAD.Float` reference
arithmetic. They are distinct from `ti<N>`, numerical `trit`, and `bool`.
This initial TIR implementation admits `P=2..256` and `E=2..9`, including
`tf<18,9>`. These bounds constrain exact-arithmetic resource use; they are not
hardware format limits. There is no implicit format or integer conversion.

Run the milestone example from the repository directory:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/float-thirds.tir --tir
```

Output: `1 : tf<18,9>`. The program rounds exact rational constants, adds three
represented thirds, and returns exactly one. The standalone TIR interpreter can
also run it. Finite float results display exact reduced rationals; infinities and
NaN display as `+inf`, `-inf`, and `nan`.

## Constants and arithmetic

```text
%third: tf<18,9> = fconst 1, 3, evenrank
%zero: tf<18,9> = fconst 0, 1, evenrank
%nan: tf<18,9> = fconst nan
%positive: tf<18,9> = fconst pinf
%negative: tf<18,9> = fconst ninf
%sum: tf<18,9> = fadd %third, %third, evenrank
%difference: tf<18,9> = fsub %sum, %third, towardzero
%product: tf<18,9> = fmul %sum, %third, evenrank
%quotient: tf<18,9> = fdiv %sum, %third, evenrank
```

Finite `fconst` takes signed integer numerator and denominator followed by an
explicit rounding mode. A zero denominator is invalid TIR, even on an untaken
path; use special constants or `fdiv` for exceptional floating-point values.
Negative denominators are normalized. `const` remains integer/bool-only.

All four arithmetic instructions require the exact same operand and result
format. They compute with exact rationals and round once. `evenrank` and
`towardzero` are **nearest-rounding tie policies**; `towardzero` chooses the smaller
magnitude at an exact tie, not on every inexact result. Special values, canonical
zero, subnormals and overflow follow [the reference arithmetic rules](floating-point.md).
In particular, `fdiv` by zero may return infinity or NaN; it is not an integer
division trap. Every executed float instruction consumes one TIR step, regardless
of the internal arithmetic work. The step budget is not a wall-clock or bit-work
limit.

## Explicit conversions

```text
%small: tf<2,2> = fconvert %sum, towardzero
%integer: ti<12> = const 5
%float: tf<18,9> = itof %integer, evenrank
%back: ti<12> = ftoi.checked %float
```

`fconvert` rounds between float formats and preserves NaN/infinity kinds. `itof`
accepts a `ti<N>` and rounds its exact integer value. Neither accepts bool or trit
implicitly; use their existing explicit integer conversion first if needed.

`ftoi.checked` truncates a finite value toward zero, then checks the destination
integer range. Out-of-range results throw `OverflowException`; NaN and infinity
throw `InvalidFloatConversionException`. It has no rounding-mode token. This
truncation is distinct from the nearest-rounding `towardzero` tie policy above.
Untaken conversions do not trap. The instruction budget is checked before a
conversion executes. Existing `tconvert.checked` rejects floats.

## NaN-aware comparisons and classification

Comparison instructions return `bool` and require matching float formats:

| Predicate | Meaning when neither operand is NaN | If either operand is NaN |
|---|---|---|
| `fcmp.eq` | Equal | false |
| `fcmp.ne` | Not equal | true |
| `fcmp.lt`, `fcmp.le` | Less / less-or-equal | false |
| `fcmp.gt`, `fcmp.ge` | Greater / greater-or-equal | false |
| `fcmp.ord` | Ordered | false |
| `fcmp.uno` | Unordered (false for non-NaNs) | true |

Negative infinity sorts below every finite value, positive infinity above every
finite value, and equal infinities compare equal. `examples/float-nan.tir` shows
`0/0` producing NaN and `fcmp.uno` detecting it. There is no float `tcmp3` or
implicit NaN-to-trit encoding. To branch on a bool in existing TIR, explicitly
convert it to trit (0 or +1), then use `switch3`.

`fis.nan`, `fis.inf`, `fis.finite`, `fis.zero`, `fis.subnormal`, and `fis.normal`
take one float operand and return bool. They do not collapse NaN into an ordered
numerical value.

## SSA and runtime values

Float values can be returned, passed as block parameters, merged, carried through
loops, and selected with `tselect3`. The existing unique-definition, dominance,
use-before-definition, target, branch-argument and return checks apply unchanged.
Undefined operands, mixed formats, invalid enums/modes, malformed constants and
bad CFGs fail validation before execution. A validated snapshot remains unaffected
by later mutations to the original instruction lists.

C# results expose their representation through `TirValue.Float`. `TirValue.Number`
throws for a float instead of exposing a fictitious integer value. Use
`DisplayValue()` for CLI-style formatting. `TirValue` equality compares float
encodings (including canonical NaN), not mathematical floating-point equality;
use `fcmp.*` for numerical comparisons and unordered semantics.

## Current boundary

This includes parser, validator, interpreter, and API support, plus
[TRIAD source syntax](source-floats.md) and [Apple Silicon NativeAOT execution](targets.md#native-ternary-floats).
[Float buffers](../MEMORY.md#float-buffers) are supported with exact typed stores/loads and canonical zero initialization. Custom float algebra operators remain unsupported. REBEL6/RV32I
still reject floats. NativeAOT embeds exact software ternary arithmetic;
Apple Silicon binary floating-point instructions are not substituted for it.

The separate ALU-backed runner routes `fadd`, `fsub`, `fmul`, and `fdiv` through
digit-level balanced-ternary float algorithms, using `TRIAD.Float` as the
correctness reference. Float comparisons, classifications, and conversions
remain interpreter operations. This is simulator execution, not a compiler
target or native REBEL6 floating-point support; see the
[ALU simulator contract](ternary-alu-contract.md).
