
using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;

namespace Triad.Float.Tests;

[TestClass]
public class RoundingBoundaryTests
{
    private static Rational Q(long n, long d = 1)
        => new(n, d);

    // Independently enumerate every nonnegative
    // representable finite value in a small format.
    private static List<TernaryFloat> Enumerate(FloatFormat f)
    {
        var values = new List<TernaryFloat>
        {
            TernaryFloat.Finite(f, 0, f.Emin)
        };

        for (int e = f.Emin; e <= f.Emax; e++)
        {
            BigInteger first = e == f.Emin
                ? BigInteger.One
                : f.L;

            for (BigInteger m = first; m <= f.H; m++)
                values.Add(TernaryFloat.Finite(f, m, e));
        }

        return values;
    }

    // This oracle does not search exponents or perform
    // significand rounding. It uses exact enumeration
    // to identify the expected nearest result.
    private static void Check(
        FloatFormat f,
        Rational input,
        TernaryFloat expected,
        TieMode mode)
    {
        var actual = FloatRounder.Round(input, f, mode);

        string context =
            $"Format=tf<{f.P},{f.E}>, " +
            $"Input={input.Numerator}/{input.Denominator}, " +
            $"Mode={mode}";

        Assert.AreEqual(
            expected.Significand,
            actual.Significand,
            context + " significand");

        Assert.AreEqual(
            expected.Exponent,
            actual.Exponent,
            context + " exponent");

        Assert.AreEqual(
            expected.Kind,
            actual.Kind,
            context + " classification");
    }

    [TestMethod]
    public void ExhaustiveBoundaryRounding()
    {
        ExhaustiveBoundaryRounding(2, 2);
        ExhaustiveBoundaryRounding(3, 2);
        ExhaustiveBoundaryRounding(4, 2);
    }

    private void ExhaustiveBoundaryRounding(int p, int e)
    {
        var f = new FloatFormat(p, e);
        var values = Enumerate(f);

        Rational two = Q(2);
        Rational three = Q(3);
        Rational four = Q(4);

        foreach (TieMode mode in Enum.GetValues<TieMode>())
        {
            for (int i = 0; i < values.Count - 1; i++)
            {
                var lowerValue = values[i];
                var upperValue = values[i + 1];

                Rational a = lowerValue.ToExactRational();
                Rational b = upperValue.ToExactRational();

                // Exact endpoints, both quarter points,
                // and the exact midpoint.
                Rational[] inputs =
                {
                    a,
                    (three * a + b) / four,
                    (a + b) / two,
                    (a + three * b) / four,
                    b
                };

                for (int position = 0;
                     position < inputs.Length;
                     position++)
                {
                    bool chooseUpper = position > 2;

                    if (position == 2)
                    {
                        chooseUpper =
                            mode == TieMode.EvenRank &&
                            (i % 2 != 0);
                    }

                    var candidate = chooseUpper
                        ? upperValue
                        : lowerValue;

                    foreach (int sign in new[] { -1, 1 })
                    {
                        var signedInput =
                            Q(sign) * inputs[position];

                        var expected = TernaryFloat.Finite(
                            f,
                            sign * candidate.Significand,
                            candidate.Exponent);

                        Check(f, signedInput, expected, mode);
                    }
                }
            }
        }
    }

    [TestMethod]
    public void SubnormalToNormalTransition()
    {
        var f = new FloatFormat(2, 2);

        // Largest positive subnormal: 1/243.
        // Smallest normal: 2/243.
        var midpoint = Q(1, 162);

        var even = FloatRounder.Round(
            midpoint, f, TieMode.EvenRank);

        var zero = FloatRounder.Round(
            midpoint, f, TieMode.TowardZero);

        Assert.AreEqual(
            0, even.ToExactRational()
                .CompareTo(Q(2, 243)));

        Assert.AreEqual(
            0, zero.ToExactRational()
                .CompareTo(Q(1, 243)));
    }

    [TestMethod]
    public void NormalizationBoundaryTie()
    {
        var f = new FloatFormat(2, 2);

        var even = FloatRounder.Round(
            Q(5), f, TieMode.EvenRank);

        var towardZero = FloatRounder.Round(
            Q(5), f, TieMode.TowardZero);

        Assert.AreEqual(
            0, even.ToExactRational().CompareTo(Q(6)));

        Assert.AreEqual(
            0, towardZero.ToExactRational()
                .CompareTo(Q(4)));
    }
}
