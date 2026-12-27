# CX1 · Complex scalar decisions

The author approved this scalar design on December 26, 2026. The
[CX2 reference implementation](../src/TRIAD.Float/TernaryComplex.cs)
supports C# callers. [CX3 and CX4](complex-cx3-cx4.md) support source and interpreted TIR.
[CX5A](complex-cx5a-nativeaot.md) adds NativeAOT lowering; [CX5B3](complex-cx5b3-compiler.md)
adds expanded-v6 scalar compiler lowering and [CX6E2](complex-cx6e2-compiler.md)
adds protected complex arrays. [CX6F](complex-cx6f-acceptance.md)
consolidates the implemented scope and verification. CX7–CX8 remain future work.

## Representation

Represent a value as an ordered pair (real, imaginary) in one shared
`tf<P,E>` format. Start with (18,9) and (21,6), matching the compiler's
`float` and `floatp` aliases. Each F27 pair would occupy 54 trits in two
27-trit payload words, real first. This says nothing about register passing,
alignment or object overhead. Keep tags 30 and 31 scalar. Defer arrays,
protected tags and multiword transaction rules to CX6.

Cartesian components preserve exact axis values and make addition simple.
Polar storage would simplify some products but require angle conventions
and conversions for addition. Use an immutable scalar value with no
heap identity. A mutable binding replaces the pair as a unit.

## Type rules

Use `complex` and `complexp` with two matching components. An attached
imaginary suffix such as `4.0i` is supported. Lift a matching real to (real, 0).
Reject mixed formats and implicit component loss. Keep conversion of typed
integers explicit. Evaluate operands once, left to right.

Compare with component-wise floating equality and define inequality as its
logical negation. A NaN component makes equality false, even for self-comparison.
Reject ordering and spaceship comparisons. Magnitude comparisons require an
explicit function. Conjugation maps (a,b) to (a,-b) with canonical zero.

## Rounding decision

For finite inputs z = (a,b) and w = (c,d), use exact rational components
after the original scalar literal conversions. Let R round once to the
component format under the lexical tie policy from [source floats](source-floats.md).

| Operation | Result |
|---|---|
| z + w | (R(a+c), R(b+d)) |
| z − w | (R(a−c), R(b−d)) |
| z × w | (R(ac−bd), R(ad+bc)) |
| z / w, w nonzero | (R((ac+bd)/(c²+d²)), R((bc−ad)/(c²+d²))) |
| absSquared(z) | R(a²+b²) |

This extends the [scalar reference approach](floating-point.md). Rounding
each scalar intermediate instead permits direct scalar lowering but can
lose cancellation or overflow before the final rounding. For the largest
finite M, (M,M)/(M,M) must give (1,0) under this rule. A naive
rounded denominator can overflow. A backend must prove equivalence or
reject unsupported operations. Do not implement magnitude as the square
root of a prematurely rounded squared magnitude.

## Exceptional arithmetic (Option B)

Validate formats and the rounding mode before classifying inputs. The scalar
[arithmetic rules](floating-point.md) apply independently to each component
of addition and subtraction. Thus (∞,2)+(1,3) gives (∞,5). Conjugation
keeps NaN, negates imaginary infinity and preserves canonical zero.

For products and squared magnitude, apply scalar special rules per term,
then combine terms with the specified signs. Infinity times zero is NaN.
Opposing infinities in a sum yield NaN. A finite term stays finite until
the component has been combined, even if it exceeds the F27 range.
For example, (∞,M) times (1,M) has real part +∞ for largest finite M.

Division uses these cases in order.

| Divisor | Numerator | Result |
|---|---|---|
| Either component NaN, or both zero | Any | (NaN,NaN) |
| Infinite component without NaN | Both finite | (0,0) |
| Infinite component without NaN | Any nonfinite | (NaN,NaN) |
| Finite, nonzero pair | Any | Combine numerator terms as above and divide by the exact positive norm squared |

A nonfinite numerator divided by an infinite divisor follows scalar
indeterminacy. No directional limit or signed zero is inferred.
The reference API exposes `NumericEquals` for mathematical equality.
Host reference identity has no language semantics.

## Acceptance examples and independent evidence

For z = (3,4) and w = (1,−2), expect z+w = (4,2), z×w = (11,−2),
z/w = (−1,2), conjugate(z) = (3,−4) and absSquared(z) = 25.
Check (0,1)² = (−1,0), exact cancellation to canonical zero, and multiplication
by one. Avoid assuming distributivity after rounding.

[CX2 verification](../verification/cx2/README.md) compares encoded components
against a rational oracle. Separate tests cover special values and validation. CX3 adds positive and negative
typing cases. CX4–CX5 compare observations per supported target. CX6 verifies multiword storage and failed transactions before exposing arrays; see
[CX6F](complex-cx6f-acceptance.md) for the acceptance evidence and remaining gates.
