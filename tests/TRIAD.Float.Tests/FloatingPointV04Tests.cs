using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;

namespace Triad.Float.Tests;
/// <summary>Contains floating point v04 behavior and validates the documented test or verification contract.</summary>

[TestClass]
public class FloatingPointV04Tests
{
    private static readonly FloatFormat Small = new(2, 2);
    private static readonly FloatFormat Default = new(18, 9);
    /// <summary>Verifies q behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rational Q(long n, long d = 1) =>
        new Rational(n, d);
    /// <summary>Verifies r behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloat R(
        Rational value,
        FloatFormat? format = null,
        TieMode mode = TieMode.EvenRank) =>
        FloatRounder.Round(
            value, format ?? Small, mode);
    /// <summary>Verifies default format has27 trits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DefaultFormatHas27Trits()
    {
        Assert.AreEqual(27, Default.P + Default.E);
        Assert.AreEqual(new BigInteger(193710244), Default.H);
        Assert.AreEqual(new BigInteger(64570082), Default.L);
        Assert.AreEqual(-9841, Default.Emin);
        Assert.AreEqual(9840, Default.Emax);
    }
    /// <summary>Verifies one third is exact in radix three behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OneThirdIsExactInRadixThree()
    {
        var value = R(Q(1, 3), Default);

        Assert.AreEqual(0,
            value.ToExactRational().CompareTo(Q(1, 3)));
    }
    /// <summary>Verifies canonical zero is unique behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CanonicalZeroIsUnique()
    {
        var positiveZero = R(Q(0));
        var negativeUnderflow = R(
            Q(-1, 1000000));

        Assert.IsTrue(positiveZero.IsZero);
        Assert.IsTrue(negativeUnderflow.IsZero);
        Assert.AreEqual(BigInteger.Zero,
            negativeUnderflow.Significand);
        Assert.AreEqual(Small.Emin,
            negativeUnderflow.Exponent);
    }
    /// <summary>Verifies smallest positive subnormal is representable behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SmallestPositiveSubnormalIsRepresentable()
    {
        // tf<2,2> has Emin=-4 and P=2:
        // minimum positive value = 3^(-5) = 1/243.
        var smallest = R(Q(1, 243));

        Assert.AreEqual(BigInteger.One,
            smallest.Significand);
        Assert.AreEqual(Small.Emin, smallest.Exponent);

        Assert.AreEqual(0,
            smallest.ToExactRational().CompareTo(Q(1, 243)));
    }
    /// <summary>Verifies midpoint toward zero chooses lower magnitude behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MidpointTowardZeroChoosesLowerMagnitude()
    {
        // 4 and 6 are adjacent in tf<2,2>.
        var result = R(
            Q(5), Small, TieMode.TowardZero);

        Assert.AreEqual(0,
            result.ToExactRational().CompareTo(Q(4)));
    }
    /// <summary>Verifies midpoint even rank chooses upper here behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MidpointEvenRankChoosesUpperHere()
    {
        // In tf<2,2>, positive value 4 has rank 19
        // and value 6 has rank 20.
        var result = R(
            Q(5), Small, TieMode.EvenRank);

        Assert.AreEqual(0,
            result.ToExactRational().CompareTo(Q(6)));
    }
    /// <summary>Verifies negative tie is symmetric behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NegativeTieIsSymmetric()
    {
        var towardZero = R(
            Q(-5), Small, TieMode.TowardZero);

        var even = R(
            Q(-5), Small, TieMode.EvenRank);

        Assert.AreEqual(0,
            towardZero.ToExactRational().CompareTo(Q(-4)));

        Assert.AreEqual(0,
            even.ToExactRational().CompareTo(Q(-6)));
    }
    /// <summary>Verifies exponent boundary rounds correctly behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExponentBoundaryRoundsCorrectly()
    {
        // Exact and near-boundary cases.
        Assert.AreEqual(0,
            R(Q(4)).ToExactRational().CompareTo(Q(4)));

        Assert.AreEqual(0,
            R(Q(6)).ToExactRational().CompareTo(Q(6)));

        Assert.AreEqual(0,
            R(Q(51, 10)).ToExactRational().CompareTo(Q(6)));
    }
    /// <summary>Verifies large magnitude overflows to infinity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LargeMagnitudeOverflowsToInfinity()
    {
        var result = R(Q(100000));

        Assert.AreEqual(
            FloatKind.PositiveInfinity, result.Kind);
    }
    /// <summary>Verifies negative large magnitude overflows to infinity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NegativeLargeMagnitudeOverflowsToInfinity()
    {
        var result = R(Q(-100000));

        Assert.AreEqual(
            FloatKind.NegativeInfinity, result.Kind);
    }
    /// <summary>Verifies representation round trips exactly behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepresentationRoundTripsExactly()
    {
        // Exercise every positive finite encoding in
        // the small format, and its negative counterpart.
        for (int exponent = Small.Emin;
             exponent <= Small.Emax; exponent++)
        {
            BigInteger minM =
                exponent == Small.Emin ? 1 : Small.L;

            for (BigInteger m = minM; m <= Small.H; m++)
            {
                foreach (int sign in new[] { -1, 1 })
                {
                    var original = TernaryFloat.Finite(
                        Small, sign * m, exponent);

                    var restored = R(
                        original.ToExactRational());

                    Assert.AreEqual(
                        original.Significand,
                        restored.Significand);

                    Assert.AreEqual(
                        original.Exponent,
                        restored.Exponent);
                }
            }
        }
    }
    /// <summary>Verifies rounding is monotonic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RoundingIsMonotonic()
    {
        // Sweep a range of exact fractions.
        Rational? previous = null;

        for (int i = -1000; i <= 1000; i++)
        {
            var current = R(Q(i, 100))
                .ToExactRational();

            if (previous.HasValue)
                Assert.IsLessThanOrEqualTo(0, previous.Value.CompareTo(current));

            previous = current;
        }
    }
}
