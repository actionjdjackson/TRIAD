using System.Numerics;
using Triad.Float;
using Triad.TernaryAlu;

namespace TernaryAlu.Tests;
/// <summary>Contains ternary float alu behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryFloatAluTests
{
    private static readonly (TernaryFloatAluOperation Alu, Func<TernaryFloat, TernaryFloat, TieMode, TernaryFloat> Reference)[] Operations =
    [
        (TernaryFloatAluOperation.Add, FloatArithmetic.Add),
        (TernaryFloatAluOperation.Subtract, FloatArithmetic.Subtract),
        (TernaryFloatAluOperation.Multiply, FloatArithmetic.Multiply),
        (TernaryFloatAluOperation.Divide, FloatArithmetic.Divide)
    ];
    /// <summary>Verifies special float encodings are canonical behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpecialFloatEncodingsAreCanonical()
    {
        var format = new TernaryFloatFormat(5, 3);

        Assert.AreEqual(new string('+', 5), TernaryFloatValue.PositiveInfinity(format).Significand.ToString());
        Assert.AreEqual(new string('-', 5), TernaryFloatValue.NegativeInfinity(format).Significand.ToString());
        Assert.AreEqual(new string('0', 5), TernaryFloatValue.NaN(format).Significand.ToString());
    }
    /// <summary>Verifies exhaustive small format arithmetic matches exact reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExhaustiveSmallFormatArithmeticMatchesExactReference()
    {
        var format = new FloatFormat(2, 2);
        var values = AllFiniteValues(format);
        foreach (var rounding in Enum.GetValues<TieMode>())
        foreach (var (operation, reference) in Operations)
        foreach (var left in values)
        foreach (var right in values)
        {
            var actual = BalancedTernaryFloatAlu.Run(
                operation,
                FromReference(left),
                FromReference(right),
                ToAluRounding(rounding));
            var expected = reference(left, right, rounding);
            AssertSame(expected, ToReference(actual.Value, format), $"{operation}, {rounding}, {left.Kind}:{left.Significand}@{left.Exponent}, {right.Kind}:{right.Significand}@{right.Exponent}");
        }
    }
    /// <summary>Verifies special values and rounding boundaries match reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpecialValuesAndRoundingBoundariesMatchReference()
    {
        var format = new FloatFormat(2, 2);
        var values = AllFiniteValues(format).Where(value =>
                value.IsZero ||
                value.Kind != FloatKind.Finite ||
                value.ToExactRational().CompareTo(Rational.FromInteger(-1)) == 0 ||
                value.ToExactRational().CompareTo(Rational.FromInteger(1)) == 0)
            .Concat([
                TernaryFloat.PositiveInfinity(format),
                TernaryFloat.NegativeInfinity(format),
                TernaryFloat.NaN(format)
            ])
            .DistinctBy(value => (value.Kind, value.Significand, value.Exponent))
            .ToArray();

        foreach (var rounding in Enum.GetValues<TieMode>())
        foreach (var (operation, reference) in Operations)
        foreach (var left in values)
        foreach (var right in values)
        {
            var actual = BalancedTernaryFloatAlu.Run(
                operation,
                FromReference(left),
                FromReference(right),
                ToAluRounding(rounding));
            AssertSame(reference(left, right, rounding), ToReference(actual.Value, format),
                $"{operation}, {rounding}, {left.Kind}:{left.Significand}@{left.Exponent}, {right.Kind}:{right.Significand}@{right.Exponent}");
        }
    }
    /// <summary>Verifies large format cases match reference and expose digit metrics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LargeFormatCasesMatchReferenceAndExposeDigitMetrics()
    {
        var random = new Random(0x54464C54);
        foreach (var (precision, exponentWidth) in new[] { (2, 9), (3, 2), (18, 9), (64, 2), (256, 9) })
        {
            var format = new FloatFormat(precision, exponentWidth);
            var values = new List<TernaryFloat>
            {
                FloatRounder.Round(new Rational(1, 3), format, TieMode.EvenRank),
                FloatRounder.Round(new Rational(-7, 11), format, TieMode.TowardZero),
                FloatRounder.Round(new Rational(BigInteger.Pow(3, precision * 4), 7), format, TieMode.EvenRank),
                FloatRounder.Round(new Rational(1, BigInteger.Pow(3, precision * 4)), format, TieMode.TowardZero),
                TernaryFloat.Finite(format, format.H, format.Emax),
                TernaryFloat.Finite(format, format.L, format.Emin),
                TernaryFloat.Finite(format, 1, format.Emin),
                TernaryFloat.Finite(format, 0, format.Emin)
            };
            for (int i = 0; i < 4; i++)
                values.Add(FloatRounder.Round(
                    new Rational(random.Next(-1_000_000, 1_000_001), random.Next(1, 1_000_001)),
                    format,
                    Enum.GetValues<TieMode>()[i % 2]));

            var sample = FromReference(values[0]);
            Assert.IsGreaterThan(0L, BalancedTernaryFloatAlu.Run(
                TernaryFloatAluOperation.Add, sample, sample, TernaryFloatTieMode.EvenRank).Metrics.FullAdderSteps);
            Assert.IsGreaterThan(0L, BalancedTernaryFloatAlu.Run(
                TernaryFloatAluOperation.Multiply, sample, sample, TernaryFloatTieMode.EvenRank).Metrics.TritProducts);
            Assert.IsGreaterThan(0L, BalancedTernaryFloatAlu.Run(
                TernaryFloatAluOperation.Divide, sample, sample, TernaryFloatTieMode.EvenRank).Metrics.DivisionSubtractions);

            foreach (var rounding in Enum.GetValues<TieMode>())
            foreach (var (operation, reference) in Operations)
            foreach (var left in values)
            foreach (var right in values)
            {
                var actual = BalancedTernaryFloatAlu.Run(
                    operation,
                    FromReference(left),
                    FromReference(right),
                    ToAluRounding(rounding));
                AssertSame(reference(left, right, rounding), ToReference(actual.Value, format),
                    $"tf<{precision},{exponentWidth}> {operation}, {rounding}, {left.Significand}@{left.Exponent}, {right.Significand}@{right.Exponent}");
            }
        }
    }
    /// <summary>Verifies all finite values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloat[] AllFiniteValues(FloatFormat format)
    {
        var values = new List<TernaryFloat>();
        for (int exponent = format.Emin; exponent <= format.Emax; exponent++)
        for (BigInteger significand = -format.H; significand <= format.H; significand++)
        {
            if (significand.IsZero && exponent != format.Emin)
                continue;
            if (exponent != format.Emin && BigInteger.Abs(significand) < format.L)
                continue;
            values.Add(TernaryFloat.Finite(format, significand, exponent));
        }
        return values.ToArray();
    }
    /// <summary>Verifies from reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloatValue FromReference(TernaryFloat value)
    {
        var format = new TernaryFloatFormat(value.Format.P, value.Format.E);
        return value.Kind switch
        {
            FloatKind.Finite => TernaryFloatValue.Finite(
                format,
                ToTritNumber(value.Significand, format.Precision),
                value.Exponent),
            FloatKind.PositiveInfinity => TernaryFloatValue.PositiveInfinity(format),
            FloatKind.NegativeInfinity => TernaryFloatValue.NegativeInfinity(format),
            FloatKind.NaN => TernaryFloatValue.NaN(format),
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };
    }
    /// <summary>Verifies to reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloat ToReference(TernaryFloatValue value, FloatFormat format) =>
        value.Kind switch
        {
            TernaryFloatAluKind.Finite => TernaryFloat.Finite(
                format,
                ToBigInteger(value.Significand),
                value.Exponent),
            TernaryFloatAluKind.PositiveInfinity => TernaryFloat.PositiveInfinity(format),
            TernaryFloatAluKind.NegativeInfinity => TernaryFloat.NegativeInfinity(format),
            TernaryFloatAluKind.NaN => TernaryFloat.NaN(format),
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };
    /// <summary>Verifies to trit number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber ToTritNumber(BigInteger value, int width)
    {
        var digits = new char[width];
        for (int index = 0; index < width; index++)
        {
            BigInteger quotient = BigInteger.DivRem(value, 3, out BigInteger remainder);
            if (remainder > 1)
            {
                remainder -= 3;
                quotient += 1;
            }
            else if (remainder < -1)
            {
                remainder += 3;
                quotient -= 1;
            }
            digits[width - index - 1] = remainder == -1 ? '-' : remainder.IsZero ? '0' : '+';
            value = quotient;
        }
        Assert.AreEqual(BigInteger.Zero, value);
        return TritNumber.Parse(new string(digits));
    }
    /// <summary>Verifies to big integer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static BigInteger ToBigInteger(TritNumber value)
    {
        BigInteger result = BigInteger.Zero;
        for (int index = value.Width - 1; index >= 0; index--)
            result = result * 3 + value.GetDigit(index);
        return result;
    }
    /// <summary>Verifies to alu rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloatTieMode ToAluRounding(TieMode mode) => mode switch
    {
        TieMode.EvenRank => TernaryFloatTieMode.EvenRank,
        TieMode.TowardZero => TernaryFloatTieMode.TowardZero,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
    /// <summary>Verifies assert same behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="context">The context the scenario value supplied by this test or contract helper.</param>
    
    private static void AssertSame(TernaryFloat expected, TernaryFloat actual, string context)
    {
        Assert.AreEqual(expected.Format, actual.Format, context);
        Assert.AreEqual(expected.Kind, actual.Kind, context);
        Assert.AreEqual(expected.Significand, actual.Significand, context);
        Assert.AreEqual(expected.Exponent, actual.Exponent, context);
    }
}
