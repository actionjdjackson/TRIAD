
using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;

namespace Triad.Float.Tests;
/// <summary>Contains rounding boundary behavior and validates the documented test or verification contract.</summary>

[TestClass]
public class RoundingBoundaryTests
{
    /// <summary>Verifies q behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Rational Q(long n, long d = 1)
        => new(n, d);
    /// <summary>Verifies enumerate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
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
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <param name="input">The input the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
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
    /// <summary>Verifies exhaustive boundary rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExhaustiveBoundaryRounding()
    {
        ExhaustiveBoundaryRounding(2, 2);
        ExhaustiveBoundaryRounding(3, 2);
        ExhaustiveBoundaryRounding(4, 2);
    }
    /// <summary>Verifies exhaustive boundary rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="e">The e the scenario value supplied by this test or contract helper.</param>
    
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
    /// <summary>Verifies subnormal to normal transition behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies normalization boundary tie behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
