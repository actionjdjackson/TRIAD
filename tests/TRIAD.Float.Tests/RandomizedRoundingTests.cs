
using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;

namespace Triad.Float.Tests;
/// <summary>Contains randomized rounding behavior and validates the documented test or verification contract.</summary>

[TestClass]
public class RandomizedRoundingTests
{
    private const int Seed = 20261203;
    private const int CasesPerFormat = 1000;
    /// <summary>Verifies q behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rational Q(long n, long d = 1)
        => new Rational(n, d);
    /// <summary>Verifies exact value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <param name="exponent">The exponent the scenario value supplied by this test or contract helper.</param>
    /// <param name="significand">The significand the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rational ExactValue(
        FloatFormat format,
        int exponent,
        BigInteger significand)
    {
        return TernaryFloat.Finite(
            format, significand, exponent)
            .ToExactRational();
    }
    /// <summary>Verifies assert encoding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="context">The context the scenario value supplied by this test or contract helper.</param>
    
    private static void AssertEncoding(
        TernaryFloat expected,
        TernaryFloat actual,
        string context)
    {
        Assert.AreEqual(
            expected.Kind, actual.Kind,
            context + ": classification");

        Assert.AreEqual(
            expected.Significand,
            actual.Significand,
            context + ": significand");

        Assert.AreEqual(
            expected.Exponent,
            actual.Exponent,
            context + ": exponent");
    }
    /// <summary>Verifies randomized adjacent value rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="precision">The precision the scenario value supplied by this test or contract helper.</param>
    /// <param name="exponentWidth">The exponent width the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(2, 2)]
    [DataRow(3, 2)]
    [DataRow(4, 3)]
    [DataRow(18, 9)]
    public void RandomizedAdjacentValueRounding(
        int precision,
        int exponentWidth)
    {
        var format = new FloatFormat(
            precision, exponentWidth);

        var random = new Random(
            Seed + precision * 100 + exponentWidth);

        int[] denominators =
        {
            2, 3, 4, 7, 10, 11, 100
        };

        // Exponents deliberately emphasize boundaries.
        int[] specialExponents =
        {
            format.Emin,
            format.Emin + 1,
            -1,
            0,
            1,
            format.Emax - 1,
            format.Emax
        };

        for (int iteration = 0;
             iteration < CasesPerFormat;
             iteration++)
        {
            int exponent;

            if (iteration % 2 == 0)
            {
                exponent = specialExponents[
                    random.Next(specialExponents.Length)];
            }
            else
            {
                exponent = random.Next(
                    format.Emin,
                    format.Emax + 1);
            }

            BigInteger first = exponent == format.Emin
                ? BigInteger.Zero
                : format.L;

            long lowerM = random.NextInt64(
                (long)first,
                (long)format.H + 1);

            // Exclude the largest finite value:
            // overflow is tested separately.
            if (exponent == format.Emax &&
                lowerM == (long)format.H)
            {
                lowerM--;
            }

            int upperExponent = exponent;
            BigInteger upperM = lowerM + 1;

            // Crossing a normalization boundary.
            if (upperM > format.H)
            {
                upperExponent++;
                upperM = format.L;
            }

            var lower = ExactValue(
                format, exponent, lowerM);

            var upper = ExactValue(
                format, upperExponent, upperM);

            // Generate an exact value strictly
            // between the adjacent candidates.
            int denominator = denominators[
                random.Next(denominators.Length)];

            int numerator = random.Next(1, denominator);

            Rational fraction =
                Q(numerator, denominator);

            Rational exact =
                lower + (upper - lower) * fraction;

            // Independently determine which
            // candidate is mathematically closer.
            int position = (2 * numerator)
                .CompareTo(denominator);

            BigInteger lowerRank =
                format.PositiveRank(
                    exponent, lowerM);

            foreach (TieMode mode in
                     Enum.GetValues<TieMode>())
            {
                bool chooseUpper;

                if (position < 0)
                {
                    chooseUpper = false;
                }
                else if (position > 0)
                {
                    chooseUpper = true;
                }
                else
                {
                    // Exact midpoint.
                    chooseUpper =
                        mode == TieMode.EvenRank &&
                        !lowerRank.IsEven;
                }

                int expectedExponent =
                    chooseUpper
                        ? upperExponent
                        : exponent;

                BigInteger expectedM =
                    chooseUpper
                        ? upperM
                        : lowerM;

                foreach (int sign in new[] { -1, 1 })
                {
                    Rational signedExact =
                        Q(sign) * exact;

                    var expected =
                        TernaryFloat.Finite(
                            format,
                            sign * expectedM,
                            expectedExponent);

                    var actual =
                        FloatRounder.Round(
                            signedExact,
                            format,
                            mode);

                    string context =
                        $"tf<{precision},{exponentWidth}> " +
                        $"iteration={iteration}, " +
                        $"exponent={exponent}, " +
                        $"lowerM={lowerM}, " +
                        $"fraction={numerator}/{denominator}, " +
                        $"sign={sign}, mode={mode}";

                    AssertEncoding(
                        expected, actual, context);
                }
            }
        }
    }
    /// <summary>Verifies randomized overflow boundary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="precision">The precision the scenario value supplied by this test or contract helper.</param>
    /// <param name="exponentWidth">The exponent width the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(2, 2)]
    [DataRow(3, 2)]
    [DataRow(18, 9)]
    public void RandomizedOverflowBoundary(
        int precision,
        int exponentWidth)
    {
        var format = new FloatFormat(
            precision, exponentWidth);

        var largest = ExactValue(
            format, format.Emax, format.H);

        // Hypothetical first value in the next
        // exponent range (not a legal finite encoding).
        BigInteger hypotheticalM =
            format.L;

        int hypotheticalExponent =
            format.Emax + 1;

        int power = hypotheticalExponent -
                    (format.P - 1);

        Rational hypotheticalNext =
            power >= 0
                ? Rational.FromInteger(
                    hypotheticalM *
                    BigInteger.Pow(3, power))
                : new Rational(
                    hypotheticalM,
                    BigInteger.Pow(3, -power));

        Rational midpoint =
            (largest + hypotheticalNext) / Q(2);

        Rational quarterGap =
            (hypotheticalNext - largest) / Q(4);

        var random = new Random(
            Seed + precision + exponentWidth);

        for (int i = 0; i < 500; i++)
        {
            // Values near and on both sides
            // of the overflow midpoint.
            int offset = random.Next(-3, 4);

            Rational exact =
                midpoint + quarterGap * Q(offset, 4);

            foreach (TieMode mode in
                     Enum.GetValues<TieMode>())
            {
                foreach (int sign in new[] { -1, 1 })
                {
                    Rational signed = Q(sign) * exact;

                    var result = FloatRounder.Round(
                        signed, format, mode);

                    int cmp = exact.CompareTo(midpoint);

                    bool overflow = cmp > 0;

                    if (cmp == 0 &&
                        mode == TieMode.EvenRank)
                    {
                        BigInteger lastRank =
                            format.PositiveRank(
                                format.Emax,
                                format.H);

                        overflow = !lastRank.IsEven;
                    }

                    FloatKind expectedKind =
                        !overflow
                            ? FloatKind.Finite
                            : sign > 0
                                ? FloatKind.PositiveInfinity
                                : FloatKind.NegativeInfinity;

                    Assert.AreEqual(
                        expectedKind,
                        result.Kind,
                        $"tf<{precision},{exponentWidth}> " +
                        $"offset={offset}, mode={mode}, " +
                        $"sign={sign}");

                    if (!overflow)
                    {
                        Assert.AreEqual(
                            sign * format.H,
                            result.Significand);

                        Assert.AreEqual(
                            format.Emax,
                            result.Exponent);
                    }
                }
            }
        }
    }
}
