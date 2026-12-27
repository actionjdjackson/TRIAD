# Balanced-ternary ALU simulator contract

Status: the integer simulator model was reviewed for [issue #14](https://github.com/actionjdjackson/TRIAD/issues/14). The language and backend reconciliation in [issue #2](https://github.com/actionjdjackson/TRIAD/issues/2) is closed. The integer and floating-point simulator models are implemented; this document retains their original design and acceptance criteria without changing TRIAD language semantics.

## Integration boundary

The ALU core belongs in the standalone research tool at `tools/TernaryAlu`,
not in `TIR.Core`, the compiler, or a target backend. It models operations on
balanced-ternary digit vectors and has no TIR or compiler dependency. The
simulator's algorithms must manipulate digits and carries directly rather
than delegate arithmetic to `BigInteger`, `ti<N>`, or `stdTernary.IntT`.
`tools/TernaryAlu.Runner` is a separate hybrid execution adapter: it runs
validated TIR through `TirInterpreter`, routes checked `ti<N>` arithmetic,
three-way comparison, and `tf<P,E>` addition, subtraction, multiplication, and
division through digit-level ALU models, and leaves other TIR operations in the
interpreter. TIR values are converted at this boundary; conversion counts and
integer/float ALU algorithm counters are reported separately. This runner is a
research integration, not a compiler target, native REBEL6 execution path, or
change to language semantics.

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
does not collapse `trit` and `ti<1>` into the same source-language type. The
[packed-representation evaluation](packed-representation-evaluation.md) records
storage and conversion evidence without changing this unpacked simulator
contract.

## Reference semantics

The oracle is `TirInterpreter` running validated TIR. `ti<N>` has the symmetric
range `[-M, M]`, where `M = (3^N - 1) / 2`; arithmetic operands and results use
the same `ti<N>` type. Three-way comparison takes same-width operands and
returns a numerical `trit`; Boolean comparisons on `ti<N>` values derive their
`bool` results from that comparison rather than requiring separate digit-level
comparison algorithms. Exact arithmetic is followed by destination-range
validation. The simulator must match these result and trap categories:

| Operation | Existing TRIAD behavior |
|---|---|
| Add, subtract, multiply | Exact integer result; out-of-range result traps with checked overflow |
| Negate | Exact sign inversion; always representable because the range is symmetric |
| Divide | Truncates toward zero; zero divisor traps; minimum divided by -1 is representable |
| Remainder | `a - (a / b) * b`; zero divisor traps; nonzero remainder has the dividend's sign |
| Compare | Returns numerical `trit` -1, 0, or +1; it is not a `ti<1>` result |

These are already implemented by the
[TIR interpreter](../src/TIR.Core/Interpreter.cs), with width bounds in
[`TirType` and `TirValue`](../src/TIR.Core/Ir.cs). The
[arithmetic tests](../tests/TIR.Tests/ArithmeticTests.cs) compare interpreter
results and traps against integer arithmetic, and
[property tests](../tests/TIR.Tests/PropertyTests.cs) exercise deterministic
cases across widths 1 through 256. The ALU engine may use larger *digit-vector
workspaces* internally, but must not use `BigInteger`, source `ti<N>` arithmetic,
or `stdTernary.IntT` to perform its operations. Those may be used only by tests
and oracle comparisons.

## Initial operation set

Per the selected research scope, the initial model covers the full current
checked `ti<N>` arithmetic set and a three-way comparison primitive:

- addition and subtraction;
- multiplication;
- division and remainder;
- unary negation;
- numerical three-way comparison, including the -1/0/+1 result used by `<=>`.

The source Boolean comparisons `<`, `<=`, `>`, `>=`, `==`, and `!=` on `ti<N>`
values are derived by testing this result against -1, 0, and +1. They return
`bool` at the source level, but are not additional digit-level ALU operations.

These are simulator algorithms for existing TRIAD behavior, not new language
operators. Digitwise trit operations such as `trit.min` and `trit.sum`, shifts,
and rotations are outside this integer model. Floating-point arithmetic uses
the separate extension below.

## Floating-point arithmetic extension

The simulator supports the existing four rounded `tf<P,E>` arithmetic
operations: add, subtract, multiply, and divide. Supported formats match TIR:
`2 <= P <= 256` and `2 <= E <= 9`. Float comparison predicates, classification,
integer/float conversions, and float-format conversions remain interpreter
fallbacks in the hybrid runner.

A finite value is a signed P-trit significand `m` and bounded exponent `e`,
representing `m * 3^(e - (P - 1))`. Let `H = (3^P - 1)/2` and
`L = (3^(P - 1) + 1)/2`. The exponent range is
`Emin = -(3^E - 1)/2` through `Emax = -Emin - 1`. Finite significands satisfy
`|m| <= H`; nonzero values with `e > Emin` require `|m| >= L`. Smaller
significands are subnormal and are allowed only at `Emin`. Zero is canonical
and has no sign.

The ALU performs significand arithmetic on balanced digit vectors:

- Addition and subtraction align operands to a common exponent with radix-3
  digit shifts, then add with the balanced full-adder.
- Multiplication uses schoolbook trit products and carry propagation in a
  double-width significand workspace.
- Division uses radix-3 shifted-subtraction division, retaining the exact
  remainder for final rounding.
- Every finite result is rounded once to the destination format. Exponent
  selection, subnormal handling, midpoint selection, and overflow thresholds
  match [`FloatRounder`](../src/TRIAD.Float/FloatRounder.cs). `evenrank` selects
  the even-ranked encoding at an exact midpoint; `towardzero` selects the
  smaller magnitude only at an exact tie. Neither mode is directed rounding.

NaN, signed infinities, zero, underflow, overflow, and divide-by-zero follow
[`FloatArithmetic`](../src/TRIAD.Float/FloatArithmetic.cs) and
[`floating-point.md`](floating-point.md). In particular, float divide-by-zero
returns the specified infinity or NaN; it is not an integer-style trap. The
float ALU core has no dependency on `TRIAD.Float`, TIR, or `BigInteger`.
The runner converts significands at the TIR/ALU boundary; the existing
`TRIAD.Float` implementation remains the correctness oracle.

Float algorithm metrics separately report full-adder steps, trit products,
digit comparisons, digitwise negations, division subtractions, shifted trit
positions, and bounded exponent operations. These are algorithmic work counts,
not target instructions, physical cycles, timing, switching, or energy.

## Complex arithmetic extension (CX5B1)

The standalone [complex ALU](complex-cx5b1-alu.md) supports pairs of
canonical tf<18,9> or tf<21,6> components. It reuses the digit kernel
but aligns and combines **unrounded** products before final normalization;
division retains an exact squared norm and radix-3 remainder. It implements
the [CX1 contract](complex-numbers-cx1.md), with separate complex work
and maximum individual-vector metrics. The hybrid runner and VM have
not been extended to route complex operations through this ALU.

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
zero carry. A nonzero carry beyond digit N-1 is checked overflow. Subtraction
digitwise negates the right operand and adds it to the left with the same
full-adder. Unary negation digitwise flips every trit; it cannot overflow in
the symmetric `ti<N` range.

For example, `(+,-)` is 2 and `(0,+)` is 1, with digits written most
significant first. At index 0, `-1 + +1 + 0` produces digit 0 and carry 0; at
index 1, `+1 + 0 + 0` produces digit +1. The result `(+,0)` is 3.

For `ti<2>`, `4` is `(+,+)` and `1` is `(0,+)`. Their sum is 5, outside
`[-4,4]`; the carry out of the most-significant digit therefore reports checked
overflow, matching the interpreter.

## Multiplication, division, and comparison algorithms

**Single-trit multiplication** uses the direct digit table:

| `a \\ b` | -1 | 0 | +1 |
|---:|---:|---:|---:|
| -1 | +1 | 0 | -1 |
| 0 | 0 | 0 | 0 |
| +1 | -1 | 0 | +1 |

**Multiplication** uses schoolbook partial products in a `2N`-trit work vector,
initially zero. For each input pair in increasing `(i, j)` order, multiply
`d[i]` and `e[j]` using the single-trit table, add that one-trit term at
position `i+j`, and propagate carries upward with the full-adder. The
accumulator remains a canonical balanced representation after each term. A
`2N`-trit workspace is sufficient: the absolute sum of all partial-product
weights is at most `M^2`, and `M^2 < (3^(2N)-1)/2`. After accumulation, any
nonzero trit at an index `N` or higher means the exact product is outside
`ti<N>` and traps with checked overflow; otherwise the low `N` trits are the
result. The engine does not multiply the represented integers using a host
integer operation.

**Division and remainder** first trap on a zero divisor. Digitwise negate
negative operands to obtain nonnegative magnitudes `n = |a|` and `d = |b|`.
Use `2N`-trit work vectors for the running remainder and shifted divisor. For
each position `k` from `N-1` down to 0:

1. Shift the digit vector for `d` left by `k` trits to form `d * 3^k`.
2. Subtract that shifted vector from the running remainder while the remainder
   is at least as large; record the number of subtractions as the raw quotient
   digit `q[k]`.

At the start of position `k`, the remainder is less than `d * 3^(k+1)`, so at
most two subtractions are possible and each raw quotient digit is 0, 1, or 2.
At the first position this follows from `n <= M < 3^N <= d * 3^N`; after each
position the remainder is smaller than the current shifted divisor, establishing
the invariant for the next position. Normalize the raw base-3 quotient digits
from least to most significant: with carry 0 or 1, a total of 0 or 1 is emitted
unchanged, 2 emits -1 and carry 1, and 3 emits 0 and carry 1. The final carry
must be zero because `|a / b| <= |a| <= M`. The final remainder magnitude is
less than `d`.

Apply the quotient sign from both operands and the remainder sign from the
dividend by digitwise negation. This produces the interpreter's
truncation-toward-zero quotient and dividend-signed remainder. For example,
`-7 / 3` is `-2` and `-7 % 3` is `-1`. The quotient and remainder fit `ti<N>`;
the symmetric range means minimum divided by -1 is representable. Each shifted
divisor fits the `2N` workspace because `k <= N-1`.

**Comparison** scans from the most-significant trit toward index 0 and returns
the sign of the first differing pair, or zero when all digits match. This is
valid because a differing trit at position `k` outweighs the maximum possible
difference of all lower positions (`3^k - 1`).

## Results, traps, and evidence

Arithmetic succeeds with a `ti<N>` value or traps with checked overflow;
division and remainder also trap on a zero divisor. Three-way comparison
succeeds with a numerical `trit`; derived Boolean comparisons succeed with a
`bool`. Neither comparison form can overflow. No arithmetic operation wraps or
saturates. Addition and multiplication may expose digit/carry traces for
research, but traces and step counts are simulator metrics, not TRIAD program
results or target instruction counts.

For the design review, the 27 entries in the full-adder table were checked
against `t = a + b + c = s + 3*carryOut`; the examples above follow the same
rule. Existing interpreter evidence includes exhaustive width-3 input pairs for
subtraction, multiplication, division, and remainder, deterministic
reference-checked cases for every operation through width 256, and randomized
digit-wise addition at every width. See the linked `ArithmeticTests` and
`PropertyTests`.

The original issue #15 acceptance criteria were:

- all 27 full-adder input combinations;
- exhaustive operand pairs for widths 1 through 4 for addition, subtraction,
  multiplication, division, remainder, and three-way comparison; exhaustive
  values for unary negation at those widths. Verify each derived Boolean
  comparison for all three `Cmp3` results;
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
- **Choose multiplication and division algorithms:** use deterministic
  schoolbook multiplication and radix-3 shifted-subtraction division first.
  Faster algorithms and alternate division strategies are deferred until the
  digit-level reference is correct and measured.
- **Use the full arithmetic set:** use the existing `ti<N>` arithmetic and
  three-way comparison set listed above, as selected for this research phase.
  Boolean comparisons are derived as described above. This is not a request to
  add source-language features.
- **Reconciliation status:** issue #2 is closed. Its current width, overflow,
  and trap contracts are reflected above. If implementation uncovers a real
  discrepancy, record it and resolve the contract before changing TRIAD
  semantics; do not silently make the simulator the new language oracle.
- **Define algorithm metrics:** issue #15 records separate counters for
  full-adder applications, single-trit product lookups, comparison digit
  checks, sign digit checks, digitwise negations, and shifted-divisor
  subtractions in the [simulator README](../tools/TernaryAlu/README.md). These
  must not be presented as physical cycles, timing, switching, or energy
  without a separate measurement model.

## Remaining research boundaries

- Selecting a production ALU storage representation. The separate [packed representation evaluation](packed-representation-evaluation.md) studies alternatives; the packed heap descriptor is a distinct architectural format.
- SIMD, general hybrid-runner float comparison/conversion routing, direct native REBEL6 execution, and physical hardware implementation. The VM-specific float helpers below are implemented.
- A production `stdTernary` package dependency. Its current project is an
  executable with benchmark dependencies; reuse as a runtime library would
  require a separately designed library/package boundary.
- Any change to TRIAD language semantics, type distinctions, or target support.


## VM float helpers

The float ALU also exposes digit-level FromInteger, ToInteger (finite values,
truncation toward zero), Negate, and Compare helpers for version-2 VM execution.
ToInteger returns a null value on destination-width overflow; nonfinite inputs
are invalid arguments. Compare returns a null comparison for unordered NaNs.
Each helper returns separate float metrics. They retain the ALU's dependency
boundary: no TRIAD.Float, TIR, BigInteger, or host binary floating-point runtime
arithmetic. The VM maps invalid float conversions and range failures to its
documented traps.

## Current field-routing and integration contract (Phase 4E)

`TritFieldAlu` implements immutable extract, insert, pack and unpack over digit vectors of 1–256 trits. See [field routing](ternary-alu-trit-fields.md) for zero-extension, checked insertion and range rules. These operations are not synonymous with the single-digit TIR operations in [DIGIT-OPERATIONS](../DIGIT-OPERATIONS.md). The [version-3 VM instructions](ternary-vm-trit-fields.md) use the shared routing model, and the [compact reference codec](ternary-vm-compact-field-routing.md) uses pack/unpack without changing its ABI. The [packed heap descriptor codec](ternary-packed-allocator-codec.md) uses these primitives alongside host scalar centered-residue conversion.

The VM has its own fetch/decode loop; its ALU executes digit algorithms, but monitor code, address/index arithmetic and metadata control are still software. The [metadata ALU profile](ternary-packed-allocator-alu-profile.md) counts logical routing and conversion work, not physical ALU cycles. Its counters must not be added to overlapping routing widths as a cycle estimate.

The checked-in `tests/TernaryAlu.Tests` contains integer, float, hybrid-runner, packed-representation and field-routing tests. Run `dotnet test tests/TernaryAlu.Tests -c Release` and the full solution before changing this contract. The [research baseline](research-results.md) records VM evidence separately from the ALU design criteria above.
