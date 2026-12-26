# CX1 · Complex scalar design for review

Status as of December 26, 2026 — proposed. This document changes no accepted
source, TIR, target, storage or numerical contract. Record the author's
decisions here before implementing dependent semantics.

## Representation

Represent a value as an ordered pair (real, imaginary) in one shared
`tf<P,E>` format. Start with (18,9) and (21,6), matching the compiler's
`float` and `floatp` aliases. Each F27 pair would occupy 54 trits in two
27-trit payload words, real first. This says nothing about register passing,
alignment or object overhead. Keep tags 30 and 31 scalar. Defer arrays,
protected tags and multiword transaction rules to CX6.

Cartesian components preserve exact axis values and make addition simple.
Polar storage would simplify some products but require angle conventions
and conversions for addition. Prefer an immutable scalar value with no
heap identity. A mutable binding replaces the pair as a unit.

## Proposed type rules

Use an explicit constructor with two same-format components in the first
prototype. Consider `complex` and `complexp` as spellings at CX3. An imaginary
suffix such as `4.0i` requires separate lexer and ambiguity tests. Reject
mixed formats and implicit component loss. Consider lifting a same-format
real to (real, 0) after testing overload resolution. Keep integer conversion
explicit. Evaluate operands once, left to right.

Compare with component-wise floating equality and define inequality as its
logical negation. A NaN component makes equality false, even for self-comparison.
Reject ordering and spaceship comparisons. Magnitude comparisons require an
explicit function. Conjugation maps (a,b) to (a,-b) with canonical zero.

## Rounding decision

For finite inputs z = (a,b) and w = (c,d), use exact rational components
after the original scalar literal conversions. Let R round once to the
component format under the lexical tie policy from [source floats](source-floats.md).

| Operation | Proposed result |
|---|---|
| z + w | (R(a+c), R(b+d)) |
| z − w | (R(a−c), R(b−d)) |
| z × w | (R(ac−bd), R(ad+bc)) |
| z / w, w nonzero | (R((ac+bd)/(c²+d²)), R((bc−ad)/(c²+d²))) |
| absSquared(z) | R(a²+b²) |

This extends the [scalar reference approach](floating-point.md). Rounding
each scalar intermediate instead permits direct scalar lowering but can
lose cancellation or overflow before the final rounding. For the largest
finite M, (M,M)/(M,M) must give (1,0) under the proposed rule. A naive
rounded denominator can overflow. A backend must prove equivalence or
reject unsupported operations. Do not implement magnitude as the square
root of a prematurely rounded squared magnitude.

## Decisions before CX2

1. Approve the component formats and value semantics, or narrow the pilot
   to (18,9). Two formats exercise mismatches at the cost of more tests.
2. Choose rounding once per result component or after each scalar operation.
   Apply both nearest tie modes, gradual underflow and canonical zero.
3. Choose exceptional behavior. One simple candidate returns (NaN,NaN)
   for any nonfinite input to binary arithmetic or a zero complex divisor.
   This loses useful component results such as (infinity,2)+(1,3).
   An alternative preserves scalar addition and subtraction component by
   component and defines separate tables for products and quotients.
   Record results for zero, infinity and NaN in either component before coding.
4. Decide whether the first implementation requires explicit construction
   for all real operands. Defer spelling and literal grammar to CX3.

## Acceptance examples and independent evidence

For z = (3,4) and w = (1,−2), expect z+w = (4,2), z×w = (11,−2),
z/w = (−1,2), conjugate(z) = (3,−4) and absSquared(z) = 25.
Check (0,1)² = (−1,0), exact cancellation to canonical zero, and multiplication
by one. Avoid assuming distributivity after rounding.

CX2 should compare encoded components to an independent rational oracle,
including both sides of midpoints, subnormal transitions, maximum finite
inputs, equal large operands, tiny nonzero divisors and the approved special
tables. Record seeds and failing vectors. CX3 adds positive and negative
typing cases. CX4–CX5 compare observations per supported target. CX6 must
check rollback between word writes before exposing arrays.
