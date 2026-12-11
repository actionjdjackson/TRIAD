# Balanced-ternary ALU simulator contract

Status: research design for [issue #14](https://github.com/actionjdjackson/TRIAD/issues/14). This contract describes a simulator model; it does not change TRIAD language or backend behavior. It uses the current `ti<N>` rules as a baseline and must be checked against the contract reconciliation in [issue #2](https://github.com/actionjdjackson/TRIAD/issues/2) before issue #14 is considered complete.

## Integration boundary

The ALU simulator belongs in a standalone research tool, proposed at
`tools/TernaryAlu`, not in `TIR.Core`, the compiler, or a target backend. It
models operations on balanced-ternary digit vectors and uses TRIAD's exact TIR
interpreter as the semantic oracle. The simulator's algorithms must manipulate
digits and carries directly rather than delegate arithmetic to `BigInteger`,
`ti<N>`, or `stdTernary.IntT`.

The existing optional `TIR.Differential.Tests` integration remains the
`stdTernary` comparison boundary. It builds unmodified source from a supplied
checkout at a recorded revision; it is not a runtime dependency, and its
source is not copied into TRIAD. The current reference is
`5ff6126e93df9ce4` in
[`stdternary-baseline.json`](../tests/TIR.Differential.Tests/stdternary-baseline.json)
and [`algorithm-baseline.json`](../tests/TIR.Differential.Tests/algorithm-baseline.json).
`stdTernary.IntT` is a useful additional comparison at 32 trits, but does not
replace the TIR oracle or define behavior at other widths.

## Values and width

The initial model operates on `ti<N>` values for `1 <= N <= 256`, matching the
current language range. A value is an N-digit vector
`d[N-1] ... d[1] d[0]`, where each `d[i]` is -1, 0, or +1, and

```text
value = sum(d[i] * 3^i), for i = 0 .. N-1
```

Index 0 is the least-significant trit. The representable signed range is
`[-(3^N - 1)/2, +(3^N - 1)/2]`. The simulator uses an unpacked digit vector
initially; packed storage is a separate evaluation in
[issue #16](https://github.com/actionjdjackson/TRIAD/issues/16). This model
does not collapse `trit` and `ti<1>` into the same source-language type.

## Initial operation set

The initial model covers the current checked integer arithmetic and ordering
operations:

- addition and subtraction;
- multiplication;
- division and remainder;
- unary negation;
- numerical comparison, including the -1/0/+1 result used by `<=>`.

These are simulator algorithms for existing TRIAD behavior, not new language
operators. Digitwise trit operations such as `trit.min` and `trit.sum`, shifts,
rotations, and floating-point operations are outside this first model.

## Full-adder rule

For input trits `a`, `b`, and carry-in `c`, compute `t = a + b + c`. Select the
unique output trit `s` in `{-1, 0, +1}` such that `t = s + 3 * carryOut`.
Both `s` and `carryOut` are in `{-1, 0, +1}`. Table entries below are
`sum / carryOut`.

For `carry-in = -1`:

| `a \\ b` | -1 | 0 | +1 |
|---:|---:|---:|---:|
| -1 | 0 / -1 | +1 / -1 | -1 / 0 |
| 0 | +1 / -1 | -1 / 0 | 0 / 0 |
| +1 | -1 / 0 | 0 / 0 | +1 / 0 |

For `carry-in = 0`:

| `a \\ b` | -1 | 0 | +1 |
|---:|---:|---:|---:|
| -1 | +1 / -1 | -1 / 0 | 0 / 0 |
| 0 | -1 / 0 | 0 / 0 | +1 / 0 |
| +1 | 0 / 0 | +1 / 0 | -1 / +1 |

For `carry-in = +1`:

| `a \\ b` | -1 | 0 | +1 |
|---:|---:|---:|---:|
| -1 | -1 / 0 | 0 / 0 | +1 / 0 |
| 0 | 0 / 0 | +1 / 0 | -1 / +1 |
| +1 | +1 / 0 | -1 / +1 | 0 / +1 |

Addition processes digits from least to most significant, starting with a
zero carry. A nonzero carry beyond digit N-1 is overflow. Subtraction is
addition of the digitwise negation of the right operand. The symmetric signed
range means unary negation is representable for every `ti<N` value.

For example, `(+,-)` is 2 and `(0,+)` is 1, with digits written most
significant first. At index 0, `-1 + +1 + 0` produces digit 0 and carry 0; at
index 1, `+1 + 0 + 0` produces digit +1. The result `(+,0)` is 3.

## Other arithmetic algorithms

**Multiplication** uses schoolbook partial products: each pair of input digits
contributes `d[i] * e[j]` to position `i+j`. Normalize the signed coefficients
from least to most significant using the same balanced carry rule. A nonzero
normalized digit beyond the N-digit result is overflow. The simulator must
implement this algorithm itself; the `stdTernary.IntT` implementation may be
used as a differential comparison, not called as the multiplication engine.

**Division and remainder** first trap on a zero divisor. Divide the absolute
magnitudes using shifted subtraction: align the divisor at the highest
possible trit position, subtract it from the remainder, and accumulate the
corresponding quotient contribution with balanced carry normalization until
the remainder is smaller than the divisor. Apply the quotient sign from both
operands and the remainder sign from the dividend. This preserves TRIAD's
truncation-toward-zero quotient and dividend-signed remainder. The algorithm
must make progress on every subtraction and terminate for every representable
input.

**Comparison** scans from the most-significant trit toward index 0 and returns
the sign of the first differing pair, or zero when all digits match.

## Results, traps, and evidence

The simulator must match the exact interpreter's result or trap category for
each operation. Arithmetic overflow remains checked; it must not wrap or
saturate. Division by zero remains a trap. The simulator may expose digit
operations and carry traces for research, but those traces are simulator
details, not TRIAD program results.

Initial validation should include:

- all 27 full-adder input combinations;
- exhaustive operand pairs for widths 1 through 4 for each binary operation;
- minimum/maximum values, carry chains, zero, sign combinations, overflow,
  division by zero, and quotient/remainder sign cases;
- deterministic generated cases at larger widths, including 32 trits for
  comparison with `stdTernary.IntT`, and widths above 32 for the TIR oracle.

Report algorithmic digit/carry steps separately from wall-clock timing,
instruction counts, switching proxies, or energy. This contract makes no claim
about physical cycles, hardware execution, or performance superiority.

## Alternatives and unresolved questions

- **Use `stdTernary` as a production dependency or as a reference:** use it only
  as an optional differential reference. This keeps TRIAD's semantics and
  compiler/runtime independent of a C# library. A separately packaged reusable
  library can be reconsidered if a stable public API is needed.
- **Start unpacked or packed:** start with an unpacked digit vector so the
  arithmetic algorithm is independent of storage. Evaluate packed forms
  separately under issue #16.
- **Start with a subset or the full arithmetic set:** use the full existing
  `ti<N>` arithmetic and comparison set listed above, as selected for this
  research phase. This is not a request to add source-language features.
- **Resolve remaining specification conflicts:** issue #2 is still open. If its
  audit identifies a discrepancy in widths, overflow, or trap behavior, update
  this contract before treating it as final.
- **Define algorithm metrics:** choose and document simulator counters during
  issue #15. They must not be presented as physical cycles, timing, switching,
  or energy without a separate measurement model.

## Explicitly deferred

- Selecting or adopting a packed encoding; `stdTernary`'s current two-bit
  mapping is evidence for one candidate, not an automatic TRIAD decision.
- SIMD, ternary floating point, native REBEL6 integration, and hardware
  co-design.
- A production `stdTernary` package dependency. Its current project is an
  executable with benchmark dependencies; reuse as a runtime library would
  require a separately designed library/package boundary.
- Any change to TRIAD language semantics, type distinctions, or target support.
