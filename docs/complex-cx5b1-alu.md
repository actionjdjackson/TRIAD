# CX5B1 · Standalone balanced-trit complex arithmetic

Baseline: December 26 CX5A applied after CX1–CX4 and the M1D above-heap
verification. The author reported all CX5A tests passing on the Mac. This
checkpoint implements the first gate in [CX5B](complex-cx5b-vm-proposal.md).
It does not change TIR, the VM, any guest ABI or the source language.

## Hypothesis and approach

The [approved CX1](complex-numbers-cx1.md) once-rounded arithmetic can be
implemented entirely with the existing balanced-digit full-adder, trit
products, exponent alignment and radix-3 quotient/remainder. A dense exact
implementation should match the independent CX2 encodings even for
cancellation and exponent ranges that would overflow separately rounded
scalar products. The range-oriented format should expose a larger possible
alignment span than the precision-oriented format. These are functional
predictions, not a latency or physical hardware claim.

`TernaryComplexValue` is an immutable pair of canonical
`TernaryFloatValue` components in one of the two F27 formats. The
`BalancedTernaryComplexAlu` API supplies add, subtract, multiply, divide,
negate, conjugate, squared magnitude and NaN-aware numeric equality.
Construction/projection merely stores or extracts validated components.
Inequality is the negation of numeric equality.

Addition and subtraction reuse scalar digit arithmetic independently for
each component. For multiplication and squared magnitude, form exact
balanced-digit coefficients for the products and retain their integer
radix-3 power. Align at the smaller power, apply the specified sign, and
add before invoking the shared final rounder. Division forms the exact
positive squared norm once and reuses it for both numerators. Numerator and
denominator remain digit vectors; the final power difference is accounted
for by the scalar radix-3 quotient/remainder and exact tie comparison. The
term coefficients are not converted to host integer values. Zero products
do not impose their exponent alignment on a nonzero companion.

Special values follow CX1 Option B before finite arithmetic: a finite
companion term cannot turn an infinite term into NaN just by individually
overflowing. An infinite divisor without NaN and a finite numerator returns
canonical (0,0); a zero or NaN divisor, or a nonfinite numerator divided by
an infinite divisor, returns (NaN,NaN). Unary negation and conjugation preserve
canonical zero and NaN. Equality compares canonical finite encodings and
classifies specials; it does not use host reference identity.

The new code has no reference to `TRIAD.Float`, TIR, `BigInteger`, ordinary
binary floating-point or a host rational library. The existing ALU's
digit-vector `RoundRational` routine operates on balanced-trit numerator
and denominator arrays, not host arbitrary-precision rational values.

## Bounds and metrics

A finite input has P significand trits and power e−(P−1). Let
S = Emax−Emin and A = max(|Emin|, |Emax|). Two full products need at most
2P significand trits each; aligned product coefficients have a power
distance of at most 2S; their sum has width at most 2P+2S+1 including a carry.
The denominator and each numerator are bounded in the same way.
For division the retained power difference lies in [−2S,+2S]. The largest
target-exponent shift needed by the shared rounding comparisons is bounded
by 2S+P+A, with extra P-scale scratch for the rounding threshold and
denominator multiplication. Direct product rounding is also within this
bound since A ≤ S for the supported formats. Quotient/remainder use at most
the shifted dividend/divisor width plus normalization carry; the conservative
per-vector cap 4S+5P+2A+32 leaves slack for the scalar kernel's threshold
and temporary carry arrays. The cap is checked before allocating arithmetic
vectors; input conversion and final component conversion have the much
smaller P-trit width.

| Format | S | A | Conservative individual-vector cap |
|---|---:|---:|---:|
| tf<18,9> | 19,681 | 9,841 | 98,528 trits |
| tf<21,6> | 727 | 364 | 3,773 trits |

The cap is **not** a physical register file, total live storage, measured
memory footprint, or VM heap allocation. The implementation is a
correctness-first dense software model.

`TernaryComplexAluMetrics.DigitWork` uses the existing scalar arithmetic
counter definitions: full adder steps, trit product lookup attempts,
comparison digits, digitwise negations, division subtraction iterations,
shift positions and bounded exponent operations. The scalar counter
definitions and published outcomes are unchanged. This is not a complete
accounting of all host work (e.g. allocation, validation, classification,
rank/parity scans, sign restoration on final conversion, and raw quotient
normalization). Equality counts finite exponent comparisons and compared
trits, short-circuiting on the first inequality; no ordering is defined.

New high-water values are:

- `LargestProductSumCoefficientTrits`: maximum normalized length of an
  exact product, aligned coefficient or product sum, or zero when no
  product-form arithmetic was necessary. It does not count the scalar
  add/subtract path's coefficients.
- `LargestVectorTrits`: largest individual arithmetic vector capacity
  requested during this operation, including the input/output P-trit width
  as a floor. Some allocated scratch arrays are larger than their
  normalized coefficients. This does **not** measure the sum of
  simultaneously live vectors or managed host bytes.

The new workspace audit is enabled only by the complex API; the scalar
kernel's existing exported metrics are unchanged. No combined physical
cost total or performance gain is claimed.

## Independent and differential checks

From the repository root:

```sh
python3 -B verification/cx2/oracle.py | diff -u verification/cx2/vectors.tsv -
dotnet test tests/TernaryAlu.Tests -c Release \
  --filter FullyQualifiedName~TernaryComplexAluTests --logger 'console;verbosity=detailed'
dotnet test TRIAD.slnx -c Release
```

The six focused methods replay all 172 finite CX2 rows (1,892 component
checks); compare against CX2 reference arithmetic for 4,860 pair cases
containing at least one special component (19,440 binary operation
results), plus unary operations and numeric equality; compare 64 seeded
full-exponent-range pair cases with the reference; verify exact
cancellation and (M,M)/(M,M) = (1,0) for maximum finite M; check explicitly
expected divisor cases and subnormal halfway results under both modes;
and reject invalid types, operations and rounding. The finite oracle is
independent Python; the special and additional seeded differential cases
use the C# reference, supplemented by explicit expected encodings.

The focused test prints deterministic aggregate algorithm counts split by
format and operation. The captured [CSV](../verification/cx5b1/cx2-work.csv)
contains those totals for the CX2 rows (86 per format). This file has no
wall-clock timings and is not an optimization comparison.

Largest observed vectors in that corpus:

| Operation | tf<18,9> | tf<21,6> |
|---|---:|---:|
| Exact product/sum coefficient (max over multiplication, division, norm) | 39,398 | 1,496 |
| Largest individual division vector | 49,238 | 1,859 |

Both formats compute the approved result, but the extreme exponent span
can substantially increase functional workspace. These observations do not
establish physical cycles, throughput, energy or area. The two sets of
seeded rows also are not paired workloads across the formats. A bounded
sparse/streaming implementation with an equivalence proof and separate
measurement is future research, not a change to the rounding contract.

## Boundary

The digit ALU is a standalone library and test path. Hybrid TIR runner
complex execution remains the existing interpreter/reference path; the VM
still rejects complex instructions and values. No new selector, opcode,
image version, register assignment, result metadata, or protected tag is
implemented. [CX5B2](complex-cx5b2-abi-proposal.md) is a proposed, unapproved
ABI based on an audit of the current VM.

### December 26 validation evidence

Linux x64 with .NET SDK 10.0.100: Python oracle regeneration matched the
checked-in vectors byte for byte. The standalone ALU build succeeded with
zero warnings and zero errors. All six new complex test methods passed in
the full Release run:

| Suite | Passed | Skipped |
|---|---:|---:|
| TernaryAlu.Tests | 30 | 0 |
| TernaryVm.Tests | 915 | 1 |
| TIR.Tests | 1,064 | 7 |
| TRIAD.Float.Tests | 55 | 0 |
| TRIAD.Text.Tests | 13 | 0 |
| Total | 2,077 | 8 |

Command: `dotnet test TRIAD.slnx -c Release --no-restore -m:1`.
Zero failures. Seven skips were Apple Silicon-specific integration tests;
the external R2R simulator test also skipped. The new complex digit ALU
tests required neither. No commit or tag was created. Apple Silicon
regression execution is still to be performed by the author for this patch.
