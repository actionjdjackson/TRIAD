using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;

namespace Triad.Float.Tests;

[TestClass]
public class FloatingPointV04Tests
{
    private static readonly FloatFormat Small = new(2, 2);
    private static readonly FloatFormat Default = new(18, 9);

    private static Rational Q(long n, long d = 1) =>
        new Rational(n, d);

    private static TernaryFloat R(
        Rational value,
        FloatFormat? format = null,
        TieMode mode = TieMode.EvenRank) =>
        FloatRounder.Round(
            value, format ?? Small, mode);

    [TestMethod]
    public void DefaultFormatHas27Trits()
    {
        Assert.AreEqual(27, Default.P + Default.E);
        Assert.AreEqual(new BigInteger(193710244), Default.H);
        Assert.AreEqual(new BigInteger(64570082), Default.L);
        Assert.AreEqual(-9841, Default.Emin);
        Assert.AreEqual(9840, Default.Emax);
    }

    [TestMethod]
    public void OneThirdIsExactInRadixThree()
    {
        var value = R(Q(1, 3), Default);

        Assert.AreEqual(0,
            value.ToExactRational().CompareTo(Q(1, 3)));
    }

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

    [TestMethod]
    public void MidpointTowardZeroChoosesLowerMagnitude()
    {
        // 4 and 6 are adjacent in tf<2,2>.
        var result = R(
            Q(5), Small, TieMode.TowardZero);

        Assert.AreEqual(0,
            result.ToExactRational().CompareTo(Q(4)));
    }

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

    [TestMethod]
    public void LargeMagnitudeOverflowsToInfinity()
    {
        var result = R(Q(100000));

        Assert.AreEqual(
            FloatKind.PositiveInfinity, result.Kind);
    }

    [TestMethod]
    public void NegativeLargeMagnitudeOverflowsToInfinity()
    {
        var result = R(Q(-100000));

        Assert.AreEqual(
            FloatKind.NegativeInfinity, result.Kind);
    }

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
