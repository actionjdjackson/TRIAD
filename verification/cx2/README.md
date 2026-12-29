# CX2 · Independent complex arithmetic checks

Run from the repository root with Python 3 and .NET 10.

```sh
python3 -B verification/cx2/oracle.py | diff -u verification/cx2/vectors.tsv -
dotnet test tests/TRIAD.Float.Tests -c Release --filter FullyQualifiedName~ComplexArithmeticTests
dotnet test TRIAD.slnx -c Release
```

The Python generator uses exact fractions, three-product multiplication,
division by elimination and binary search over ordered positive encodings.
It neither invokes the C# library nor consumes its results. For each format
it evaluates 11 boundary cases and 32 seeded inputs (seed 20261226 + P)
in both nearest tie modes. The 172 rows produce 1,892 scalar comparisons.
The vectors include very small and very large equal operands, cancellation,
subnormal ties and finite inputs with overflow. The generator checks the
unrounded quotient by multiplying back. Keep a failing row with its format
and mode when investigating a discrepancy.

Each tab-separated row contains precision, tie mode, four input components
(a,b,c,d), then paired results for sum, difference, product and quotient,
followed by squared magnitude of the first operand and its conjugate pair.
E = 27 − P. A finite field is signed significand:exponent. Overflow fields
use +inf or -inf. The MSTest consumer checks the format and encoded fields.

Handwritten .NET tests separately exercise validation and special values.
The finite oracle excludes division by zero and nonfinite inputs. This
checkpoint supplies no compiler, physical hardware or performance claims.
