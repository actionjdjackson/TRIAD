using System.Globalization;
using System.Numerics;
using Triad.Float;
using Triad.TernaryAlu;

namespace TernaryAlu.Tests;
/// <summary>Contains ternary complex alu behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryComplexAluTests
{
    private static readonly TernaryComplexAluOperation[] Operations = Enum.GetValues<TernaryComplexAluOperation>();
    /// <summary>Verifies replay independent cx2 vectors and report digit work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplayIndependentCx2VectorsAndReportDigitWork()
    {
        string[] rows = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "complex-oracle.tsv"));
        Assert.HasCount(172, rows);
        var totals = new Dictionary<(int Precision, string Operation), (int Cases, int Exact, int Vector, long Products, long Adders, long Division)>();
        int checks = 0;
        // Executes a local helper step used by the surrounding test scenario.
                void Observe(int precision, string op, TernaryComplexAluMetrics m)
        {
            var key = (precision, op);
            totals.TryGetValue(key, out var old);
            totals[key] = (old.Cases + 1, Math.Max(old.Exact, m.LargestProductSumCoefficientTrits),
                Math.Max(old.Vector, m.LargestVectorTrits), old.Products + m.DigitWork.TritProducts,
                old.Adders + m.DigitWork.FullAdderSteps, old.Division + m.DigitWork.DivisionSubtractions);
            Assert.IsGreaterThanOrEqualTo(m.LargestProductSumCoefficientTrits, m.LargestVectorTrits);
            Assert.IsLessThan(100_000, m.LargestVectorTrits);
        }

        foreach (string row in rows)
        {
            string[] fields = row.Split('\t');
            int precision = int.Parse(fields[0], CultureInfo.InvariantCulture);
            var format = new TernaryFloatFormat(precision, 27 - precision);
            var rounding = Enum.Parse<TernaryFloatTieMode>(fields[1]);
            var x = new TernaryComplexValue(Decode(fields[2], format), Decode(fields[3], format));
            var y = new TernaryComplexValue(Decode(fields[4], format), Decode(fields[5], format));
            int i = 6;
            // Executes a local helper step used by the surrounding test scenario.
                        void Check(TernaryFloatValue value)
            {
                Assert.AreEqual(fields[i++], Encode(value), row);
                checks++;
            }
            foreach (var op in Operations)
            {
                var actual = BalancedTernaryComplexAlu.Run(op, x, y, rounding);
                Check(actual.Value.Real);
                Check(actual.Value.Imaginary);
                Observe(precision, op.ToString(), actual.Metrics);
            }
            var norm = BalancedTernaryComplexAlu.AbsSquared(x, rounding);
            Check(norm.Value);
            Observe(precision, "AbsSquared", norm.Metrics);
            var conjugate = BalancedTernaryComplexAlu.Conjugate(x);
            Check(conjugate.Value.Real);
            Check(conjugate.Value.Imaginary);
            Observe(precision, "Conjugate", conjugate.Metrics);
            Assert.AreEqual(fields.Length, i);
        }
        Assert.AreEqual(1892, checks);
        Console.WriteLine("P,operation,cases,max_exact_product_sum_trits,max_vector_trits,trit_products,full_adder_steps,division_subtractions");
        foreach (var (key, t) in totals.OrderBy(x => x.Key.Precision).ThenBy(x => x.Key.Operation))
            Console.WriteLine($"{key.Precision},{key.Operation},{t.Cases},{t.Exact},{t.Vector},{t.Products},{t.Adders},{t.Division}");
    }
    /// <summary>Verifies special value matrix matches reference and na n equality behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpecialValueMatrixMatchesReferenceAndNaNEquality()
    {
        // Full cross-product of canonical zero, ±1, ±infinity and NaN.
        // Skip all-finite quadruples here; independent CX2 vectors cover them.
        foreach (int precision in new[] { 18, 21 })
        {
            var fmt = new FloatFormat(precision, 27 - precision);
            var one = TernaryFloat.Finite(fmt, BigInteger.Pow(3, precision - 1), 0);
            var values = new[] { TernaryFloat.Finite(fmt, 0, fmt.Emin), one,
                TernaryFloat.Finite(fmt, -one.Significand, 0),
                TernaryFloat.PositiveInfinity(fmt), TernaryFloat.NegativeInfinity(fmt), TernaryFloat.NaN(fmt) };
            var pairs = (from a in values from b in values select new TernaryComplex(a, b))
                .Select(z => (Reference: z, Alu: Convert(z))).ToArray();
            foreach (var rounding in Enum.GetValues<TieMode>())
            foreach (var x in pairs)
            {
                var conj = BalancedTernaryComplexAlu.Conjugate(x.Alu);
                AssertSame(x.Reference.Conjugate(), conj.Value, "conjugate");
                var neg = BalancedTernaryComplexAlu.Negate(x.Alu);
                var zero = new TernaryComplex(values[0], values[0]);
                AssertSame(TernaryComplex.Subtract(zero, x.Reference, rounding), neg.Value, "negate");
                Assert.AreEqual(Encode(x.Reference.AbsSquared(rounding)),
                    Encode(BalancedTernaryComplexAlu.AbsSquared(x.Alu, ToAluMode(rounding)).Value));
                foreach (var y in pairs)
                {
                    Assert.AreEqual(TernaryComplex.NumericEquals(x.Reference, y.Reference),
                        BalancedTernaryComplexAlu.NumericEquals(x.Alu, y.Alu).Value);
                    if (IsFinite(x.Reference) && IsFinite(y.Reference)) continue;
                    foreach (var op in Operations)
                        AssertSame(Reference(op, x.Reference, y.Reference, rounding),
                            BalancedTernaryComplexAlu.Run(op, x.Alu, y.Alu, ToAluMode(rounding)).Value,
                            $"{precision} {rounding} {op} {Encode(x.Reference.Real)},{Encode(x.Reference.Imaginary)} ; {Encode(y.Reference.Real)},{Encode(y.Reference.Imaginary)}");
                }
            }
        }
    }
    /// <summary>Verifies wide exponent alignment does not round products or denominator behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WideExponentAlignmentDoesNotRoundProductsOrDenominator()
    {
        foreach (int precision in new[] { 18, 21 })
        {
            var format = new TernaryFloatFormat(precision, 27 - precision);
            var max = TernaryFloatValue.Finite(format, format.MaximumSignificand, format.MaximumExponent);
            var tiny = TernaryFloatValue.Finite(format, TritNumber.Parse(new string('0', precision - 1) + "+"), format.MinimumExponent);
            var huge = new TernaryComplexValue(max, max);
            var spread = new TernaryComplexValue(max, tiny);
            var special = new TernaryComplexValue(TernaryFloatValue.PositiveInfinity(format), max);
            var one = Decode($"{BigInteger.Pow(3, precision - 1)}:0", format);

            foreach (var mode in Enum.GetValues<TernaryFloatTieMode>())
            {
                var square = BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Multiply, huge, huge, mode);
                Assert.AreEqual($"0:{format.MinimumExponent}", Encode(square.Value.Real));
                Assert.AreEqual("+inf", Encode(square.Value.Imaginary));
                var quotient = BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Divide, huge, huge, mode);
                Assert.AreEqual(Encode(one), Encode(quotient.Value.Real));
                Assert.AreEqual($"0:{format.MinimumExponent}", Encode(quotient.Value.Imaginary));

                var wide = BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Divide, spread, spread, mode);
                Assert.AreEqual(Encode(one), Encode(wide.Value.Real));
                Assert.AreEqual($"0:{format.MinimumExponent}", Encode(wide.Value.Imaginary));
                Assert.IsGreaterThan(2 * (format.MaximumExponent - format.MinimumExponent), wide.Metrics.LargestProductSumCoefficientTrits);
                Assert.IsGreaterThanOrEqualTo(wide.Metrics.LargestProductSumCoefficientTrits, wide.Metrics.LargestVectorTrits);
                Assert.IsGreaterThan(0L, wide.Metrics.DigitWork.TritProducts);
                Assert.IsGreaterThan(0L, wide.Metrics.DigitWork.FullAdderSteps);
                Assert.IsGreaterThan(0L, wide.Metrics.DigitWork.CompareDigitChecks);
                Assert.IsGreaterThan(0L, wide.Metrics.DigitWork.DivisionSubtractions);
                Assert.IsGreaterThan(0L, wide.Metrics.DigitWork.TritShiftPositions);

                // A finite product that would overflow if rounded must not
                // turn its infinite companion into an opposing infinity.
                var result = BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Multiply, special,
                    new(one, max), mode);
                Assert.AreEqual("+inf", Encode(result.Value.Real));
            }
        }
    }
    /// <summary>Verifies approved divisor and midpoint rules have explicit expected encodings behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ApprovedDivisorAndMidpointRulesHaveExplicitExpectedEncodings()
    {
        foreach (int precision in new[] { 18, 21 })
        {
            var f = new TernaryFloatFormat(precision, 27 - precision);
            var zero = Decode($"0:{f.MinimumExponent}", f);
            var one = Decode($"{BigInteger.Pow(3, precision - 1)}:0", f);
            var two = Decode($"{2 * BigInteger.Pow(3, precision - 2)}:1", f);
            var z = new TernaryComplexValue(one, one);
            var inf = new TernaryComplexValue(TernaryFloatValue.PositiveInfinity(f), one);
            var nanInf = new TernaryComplexValue(TernaryFloatValue.NaN(f), TernaryFloatValue.PositiveInfinity(f));
            var numerator = new TernaryComplexValue(Decode($"3:{f.MinimumExponent}", f),
                Decode($"-3:{f.MinimumExponent}", f));
            foreach (var mode in Enum.GetValues<TernaryFloatTieMode>())
            {
                // Executes a local helper step used by the surrounding test scenario.
                                TernaryComplexValue Divide(TernaryComplexValue a, TernaryComplexValue b) =>
                    BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Divide, a, b, mode).Value;
                // Executes a local helper step used by the surrounding test scenario.
                                void Check(TernaryComplexValue actual, string real, string imaginary)
                {
                    Assert.AreEqual(real, Encode(actual.Real));
                    Assert.AreEqual(imaginary, Encode(actual.Imaginary));
                }
                Check(Divide(z, new(zero, zero)), "nan", "nan");
                Check(Divide(z, nanInf), "nan", "nan");
                Check(Divide(inf, inf), "nan", "nan");
                Check(Divide(z, inf), Encode(zero), Encode(zero));
                int magnitude = mode == TernaryFloatTieMode.EvenRank ? 2 : 1;
                Check(Divide(numerator, new(two, zero)), $"{magnitude}:{f.MinimumExponent}",
                    $"-{magnitude}:{f.MinimumExponent}");
            }
        }
    }
    /// <summary>Verifies seeded full exponent range matches reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SeededFullExponentRangeMatchesReference()
    {
        var random = new Random(20261226);
        foreach (int precision in new[] { 18, 21 })
        {
            var format = new FloatFormat(precision, 27 - precision);
            // Executes a local helper step used by the surrounding test scenario.
                        TernaryFloat Sample(int i)
            {
                int exponent = (i % 4) switch
                {
                    0 => format.Emin,
                    1 => format.Emax,
                    _ => random.Next(format.Emin, format.Emax + 1)
                };
                long magnitude = random.NextInt64(exponent == format.Emin ? 1 : (long)format.L, (long)format.H + 1);
                return TernaryFloat.Finite(format, random.Next(2) == 0 ? -magnitude : magnitude, exponent);
            }
            for (int i = 0; i < 16; i++)
            {
                var x = new TernaryComplex(Sample(i), Sample(i + 1));
                var y = new TernaryComplex(Sample(i + 2), Sample(i + 3));
                var a = Convert(x); var b = Convert(y);
                foreach (var mode in Enum.GetValues<TieMode>())
                {
                    foreach (var op in Operations)
                        AssertSame(Reference(op, x, y, mode),
                            BalancedTernaryComplexAlu.Run(op, a, b, ToAluMode(mode)).Value,
                            $"seed 20261226, P={precision}, case={i}, {mode}, {op}");
                    Assert.AreEqual(Encode(x.AbsSquared(mode)),
                        Encode(BalancedTernaryComplexAlu.AbsSquared(a, ToAluMode(mode)).Value));
                }
            }
        }
    }
    /// <summary>Verifies reject invalid inputs and expose consistent metrics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectInvalidInputsAndExposeConsistentMetrics()
    {
        var format = new TernaryFloatFormat(18, 9);
        var zero = Decode($"0:{format.MinimumExponent}", format);
        var one = Decode($"{BigInteger.Pow(3, 17)}:0", format);
        var z = new TernaryComplexValue(one, zero);
        var other = TernaryFloatValue.NaN(new TernaryFloatFormat(21, 6));
        var w = new TernaryComplexValue(other, other);
        Assert.ThrowsExactly<ArgumentException>(() => new TernaryComplexValue(one, other));
        var unsupported = TernaryFloatValue.NaN(new TernaryFloatFormat(3, 3));
        Assert.ThrowsExactly<NotSupportedException>(() => new TernaryComplexValue(unsupported, unsupported));
        Assert.ThrowsExactly<ArgumentNullException>(() => new TernaryComplexValue(null!, zero));
        Assert.ThrowsExactly<ArgumentException>(() => BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Add, z, w, TernaryFloatTieMode.EvenRank));
        Assert.ThrowsExactly<ArgumentException>(() => BalancedTernaryComplexAlu.NumericEquals(z, w));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => BalancedTernaryComplexAlu.Run((TernaryComplexAluOperation)99, z, z, TernaryFloatTieMode.EvenRank));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Divide, w, w, (TernaryFloatTieMode)99));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => BalancedTernaryComplexAlu.AbsSquared(w, (TernaryFloatTieMode)99));
        Assert.ThrowsExactly<ArgumentNullException>(() => BalancedTernaryComplexAlu.Negate(null!));
        var equality = BalancedTernaryComplexAlu.NumericEquals(z, z);
        Assert.IsTrue(equality.Value);
        Assert.AreEqual(36L, equality.Metrics.DigitWork.CompareDigitChecks);
        Assert.AreEqual(2L, equality.Metrics.DigitWork.ExponentOperations);
        Assert.IsFalse(BalancedTernaryComplexAlu.NumericEquals(w, w).Value);
        var add = BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Add, z, z, TernaryFloatTieMode.EvenRank);
        var repeat = BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Add, z, z, TernaryFloatTieMode.EvenRank);
        Assert.AreEqual(add.Metrics, repeat.Metrics);
        var real = BalancedTernaryFloatAlu.Run(TernaryFloatAluOperation.Add, one, one, TernaryFloatTieMode.EvenRank);
        var imag = BalancedTernaryFloatAlu.Run(TernaryFloatAluOperation.Add, zero, zero, TernaryFloatTieMode.EvenRank);
        Assert.AreEqual(real.Metrics.FullAdderSteps + imag.Metrics.FullAdderSteps, add.Metrics.DigitWork.FullAdderSteps);
        Assert.AreEqual(real.Metrics.TritProducts + imag.Metrics.TritProducts, add.Metrics.DigitWork.TritProducts);
        CollectionAssert.DoesNotContain(typeof(BalancedTernaryComplexAlu).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name).ToArray(), "TRIAD.Float");
    }
    /// <summary>Verifies is finite behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static bool IsFinite(TernaryComplex value) => value.Real.Kind == FloatKind.Finite && value.Imaginary.Kind == FloatKind.Finite;
    /// <summary>Verifies reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="x">The x the scenario value supplied by this test or contract helper.</param>
    /// <param name="y">The y the scenario value supplied by this test or contract helper.</param>
    /// <param name="rounding">The rounding the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryComplex Reference(TernaryComplexAluOperation op, TernaryComplex x, TernaryComplex y, TieMode rounding) =>
        op switch
        {
            TernaryComplexAluOperation.Add => TernaryComplex.Add(x, y, rounding),
            TernaryComplexAluOperation.Subtract => TernaryComplex.Subtract(x, y, rounding),
            TernaryComplexAluOperation.Multiply => TernaryComplex.Multiply(x, y, rounding),
            TernaryComplexAluOperation.Divide => TernaryComplex.Divide(x, y, rounding),
            _ => throw new ArgumentOutOfRangeException(nameof(op))
        };
    /// <summary>Verifies to alu mode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloatTieMode ToAluMode(TieMode mode) =>
        mode == TieMode.EvenRank ? TernaryFloatTieMode.EvenRank : TernaryFloatTieMode.TowardZero;
    /// <summary>Verifies convert behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="z">The z the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryComplexValue Convert(TernaryComplex z)
    {
        var format = new TernaryFloatFormat(z.Format.P, z.Format.E);
        return new(Decode(Encode(z.Real), format), Decode(Encode(z.Imaginary), format));
    }
    /// <summary>Verifies encode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string Encode(TernaryFloat value) => value.Kind switch
    {
        FloatKind.Finite => FormattableString.Invariant($"{value.Significand}:{value.Exponent}"),
        FloatKind.NaN => "nan", FloatKind.PositiveInfinity => "+inf", _ => "-inf"
    };
    /// <summary>Verifies encode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string Encode(TernaryFloatValue value)
    {
        if (value.Kind != TernaryFloatAluKind.Finite)
            return value.Kind switch { TernaryFloatAluKind.NaN => "nan", TernaryFloatAluKind.PositiveInfinity => "+inf", _ => "-inf" };
        BigInteger result = 0;
        for (int i = value.Significand.Width - 1; i >= 0; i--)
            result = result * 3 + value.Significand.GetDigit(i);
        return FormattableString.Invariant($"{result}:{value.Exponent}");
    }
    /// <summary>Verifies decode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="field">The field the scenario value supplied by this test or contract helper.</param>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloatValue Decode(string field, TernaryFloatFormat format)
    {
        if (field == "nan") return TernaryFloatValue.NaN(format);
        if (field == "+inf") return TernaryFloatValue.PositiveInfinity(format);
        if (field == "-inf") return TernaryFloatValue.NegativeInfinity(format);
        string[] pair = field.Split(':');
        var number = BigInteger.Parse(pair[0], CultureInfo.InvariantCulture);
        var digits = new sbyte[format.Precision];
        for (int i = 0; i < digits.Length; i++)
        {
            number = BigInteger.DivRem(number, 3, out var remainder);
            if (remainder > 1) { remainder -= 3; number++; }
            if (remainder < -1) { remainder += 3; number--; }
            digits[i] = (sbyte)remainder;
        }
        Assert.AreEqual(BigInteger.Zero, number);
        return TernaryFloatValue.Finite(format, TritNumber.FromLeastSignificantFirst(digits),
            int.Parse(pair[1], CultureInfo.InvariantCulture));
    }
    /// <summary>Verifies assert same behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="context">The context the scenario value supplied by this test or contract helper.</param>
    
    private static void AssertSame(TernaryComplex expected, TernaryComplexValue actual, string context)
    {
        Assert.AreEqual(expected.Format.P, actual.Format.Precision, context);
        Assert.AreEqual(expected.Format.E, actual.Format.ExponentWidth, context);
        Assert.AreEqual(Encode(expected.Real), Encode(actual.Real), context + " real");
        Assert.AreEqual(Encode(expected.Imaginary), Encode(actual.Imaginary), context + " imaginary");
    }
}
