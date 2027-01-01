
using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;

namespace Triad.Float.Tests;
/// <summary>Contains floating point property behavior and validates the documented test or verification contract.</summary>

[TestClass]
public class FloatingPointPropertyTests
{
    private const int Seed = 20261203;
    private const int RandomCases = 5000;

    private static readonly FloatFormat[] Formats =
    {
        new(2, 2),
        new(3, 2),
        new(4, 3),
        new(18, 9)
    };
    /// <summary>Verifies q behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rational Q(long n, long d = 1)
        => new(n, d);
    /// <summary>Verifies negate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="x">The x the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rational Negate(Rational x)
        => new(-x.Numerator, x.Denominator);
    /// <summary>Verifies random rational behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="random">The random the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rational RandomRational(Random random)
    {
        long numerator = random.NextInt64(
            -1_000_000, 1_000_001);

        long denominator = random.NextInt64(
            1, 1_000_001);

        return Q(numerator, denominator);
    }
    /// <summary>Verifies round behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloat Round(
        Rational value,
        FloatFormat format,
        TieMode mode)
        => FloatRounder.Round(value, format, mode);
    /// <summary>Verifies assert same encoding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="context">The context the scenario value supplied by this test or contract helper.</param>
    
    private static void AssertSameEncoding(
        TernaryFloat a,
        TernaryFloat b,
        string context)
    {
        Assert.AreEqual(a.Kind, b.Kind, context);
        Assert.AreEqual(
            a.Significand, b.Significand, context);
        Assert.AreEqual(
            a.Exponent, b.Exponent, context);
    }
    /// <summary>Verifies negation symmetry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    // Property 1:
    // round(-x) = -round(x)
    [TestMethod]
    public void NegationSymmetry()
    {
        foreach (var f in Formats)
        {
            var random = new Random(Seed + f.P);

            foreach (TieMode mode in Enum.GetValues<TieMode>())
            {
                for (int i = 0; i < RandomCases; i++)
                {
                    var x = RandomRational(random);

                    var positive = Round(x, f, mode);
                    var negative = Round(Negate(x), f, mode);

                    if (positive.Kind == FloatKind.Finite)
                    {
                        Assert.AreEqual(
                            FloatKind.Finite, negative.Kind);

                        Assert.AreEqual(
                            -positive.Significand,
                            negative.Significand);

                        Assert.AreEqual(
                            positive.Exponent,
                            negative.Exponent);
                    }
                    else
                    {
                        // Overflow must preserve symmetry.
                        var expected = positive.Kind ==
                            FloatKind.PositiveInfinity
                            ? FloatKind.NegativeInfinity
                            : FloatKind.PositiveInfinity;

                        Assert.AreEqual(expected, negative.Kind);
                    }
                }
            }
        }
    }
    /// <summary>Verifies rounding is monotonic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    // Property 2:
    // x <= y implies round(x) <= round(y).
    [TestMethod]
    public void RoundingIsMonotonic()
    {
        foreach (var f in Formats)
        {
            var random = new Random(Seed + f.E);

            foreach (TieMode mode in Enum.GetValues<TieMode>())
            {
                for (int i = 0; i < RandomCases; i++)
                {
                    var a = RandomRational(random);
                    var b = RandomRational(random);

                    if (a.CompareTo(b) > 0)
                        (a, b) = (b, a);

                    var roundedA = Round(a, f, mode);
                    var roundedB = Round(b, f, mode);

                    // Compare finite results.
                    // Overflow ordering is tested separately.
                    if (roundedA.Kind != FloatKind.Finite ||
                        roundedB.Kind != FloatKind.Finite)
                        continue;

                    int comparison =
                        roundedA.ToExactRational().CompareTo(
                            roundedB.ToExactRational());

                    Assert.IsLessThanOrEqualTo(
                        0, comparison,
                        $"Monotonicity failed for tf<{f.P},{f.E}>");
                }
            }
        }
    }
    /// <summary>Verifies representable values are fixed points behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="e">The e the scenario value supplied by this test or contract helper.</param>
    
    // Property 3:
    // Every representable value rounds to itself.
    [TestMethod]
    [DataRow(2, 2)]
    [DataRow(3, 2)]
    [DataRow(4, 2)]
    public void RepresentableValuesAreFixedPoints(
        int p, int e)
    {
        var f = new FloatFormat(p, e);

        foreach (TieMode mode in Enum.GetValues<TieMode>())
        {
            // Include canonical zero.
            var zero = TernaryFloat.Finite(
                f, 0, f.Emin);

            AssertSameEncoding(
                zero,
                Round(zero.ToExactRational(), f, mode),
                "Zero fixed point");

            // Enumerate all finite representations.
            for (int exponent = f.Emin;
                 exponent <= f.Emax; exponent++)
            {
                BigInteger first = exponent == f.Emin
                    ? BigInteger.One
                    : f.L;

                for (BigInteger m = first; m <= f.H; m++)
                {
                    foreach (int sign in new[] { -1, 1 })
                    {
                        var original = TernaryFloat.Finite(
                            f, sign * m, exponent);

                        var result = Round(
                            original.ToExactRational(),
                            f, mode);

                        AssertSameEncoding(
                            original, result,
                            $"Fixed point: e={exponent}, m={m}");
                    }
                }
            }
        }
    }
    /// <summary>Verifies rounding is idempotent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    // Property 4:
    // Rounding a rounded finite value changes nothing.
    [TestMethod]
    public void RoundingIsIdempotent()
    {
        foreach (var f in Formats)
        {
            var random = new Random(Seed + f.P + f.E);

            foreach (TieMode mode in Enum.GetValues<TieMode>())
            {
                for (int i = 0; i < RandomCases; i++)
                {
                    var x = RandomRational(random);

                    var once = Round(x, f, mode);

                    if (once.Kind != FloatKind.Finite)
                        continue;

                    var twice = Round(
                        once.ToExactRational(), f, mode);

                    AssertSameEncoding(
                        once, twice,
                        $"Idempotence: tf<{f.P},{f.E}>");
                }
            }
        }
    }
    /// <summary>Verifies zero is canonical behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    // Property 5:
    // Exact zero always produces the one canonical zero.
    [TestMethod]
    public void ZeroIsCanonical()
    {
        foreach (var f in Formats)
        {
            foreach (TieMode mode in Enum.GetValues<TieMode>())
            {
                var zero = Round(Q(0), f, mode);

                Assert.AreEqual(FloatKind.Finite, zero.Kind);
                Assert.AreEqual(BigInteger.Zero, zero.Significand);
                Assert.AreEqual(f.Emin, zero.Exponent);
                Assert.IsTrue(zero.IsZero);
            }
        }
    }
    /// <summary>Verifies rounded values are canonical behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    // Property 6:
    // Every finite rounded value has a valid canonical encoding.
    [TestMethod]
    public void RoundedValuesAreCanonical()
    {
        foreach (var f in Formats)
        {
            var random = new Random(Seed + f.P * 10);

            foreach (TieMode mode in Enum.GetValues<TieMode>())
            {
                for (int i = 0; i < RandomCases; i++)
                {
                    var result = Round(
                        RandomRational(random), f, mode);

                    if (result.Kind != FloatKind.Finite)
                        continue;

                    // Reconstruct through the validating factory.
                    var validated = TernaryFloat.Finite(
                        f,
                        result.Significand,
                        result.Exponent);

                    AssertSameEncoding(
                        result, validated,
                        "Canonical encoding validation");
                }
            }
        }
    }
}
