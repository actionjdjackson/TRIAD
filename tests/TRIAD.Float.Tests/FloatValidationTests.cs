
using System;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;

namespace Triad.Float.Tests;
/// <summary>Contains float validation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public class FloatValidationTests
{
    private static readonly FloatFormat Small = new(2, 2);
    private static readonly FloatFormat OddPrecision = new(3, 2);
    /// <summary>Verifies q behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rational Q(long n, long d = 1)
        => new Rational(n, d);
    /// <summary>Verifies rejects significand overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsSignificandOverflow()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => TernaryFloat.Finite(
                Small, Small.H + 1, Small.Emin));
    }
    /// <summary>Verifies rejects invalid exponent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsInvalidExponent()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => TernaryFloat.Finite(
                Small, Small.L, Small.Emax + 1));
    }
    /// <summary>Verifies rejects noncanonical normal behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsNoncanonicalNormal()
    {
        Assert.ThrowsExactly<ArgumentException>(
            () => TernaryFloat.Finite(
                Small, 1, Small.Emin + 1));
    }
    /// <summary>Verifies rejects noncanonical zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsNoncanonicalZero()
    {
        Assert.ThrowsExactly<ArgumentException>(
            () => TernaryFloat.Finite(
                Small, 0, Small.Emin + 1));
    }
    /// <summary>Verifies accepts subnormal behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AcceptsSubnormal()
    {
        var value = TernaryFloat.Finite(
            Small, 1, Small.Emin);

        Assert.IsTrue(value.IsSubnormal);
        Assert.IsFalse(value.IsNormal);
    }
    /// <summary>Verifies accepts smallest normal behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AcceptsSmallestNormal()
    {
        var value = TernaryFloat.Finite(
            Small, Small.L, Small.Emin);

        Assert.IsTrue(value.IsNormal);
        Assert.IsFalse(value.IsSubnormal);
    }
    /// <summary>Verifies canonical special values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CanonicalSpecialValues()
    {
        var pos = TernaryFloat.PositiveInfinity(Small);
        var neg = TernaryFloat.NegativeInfinity(Small);
        var nan = TernaryFloat.NaN(Small);

        Assert.AreEqual(
            FloatKind.PositiveInfinity, pos.Kind);

        Assert.AreEqual(
            FloatKind.NegativeInfinity, neg.Kind);

        Assert.AreEqual(FloatKind.NaN, nan.Kind);

        Assert.AreEqual(Small.Emax + 1, pos.Exponent);
        Assert.AreEqual(Small.H, pos.Significand);
        Assert.AreEqual(-Small.H, neg.Significand);
        Assert.AreEqual(BigInteger.Zero, nan.Significand);
    }
    /// <summary>Verifies just above maximum rounds to maximum behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void JustAboveMaximumRoundsToMaximum()
    {
        // tf<2,2>: largest finite = 36.
        var result = FloatRounder.Round(
            Q(40), Small, TieMode.EvenRank);

        Assert.AreEqual(FloatKind.Finite, result.Kind);

        Assert.AreEqual(0,
            result.ToExactRational().CompareTo(Q(36)));
    }
    /// <summary>Verifies beyond overflow midpoint returns infinity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BeyondOverflowMidpointReturnsInfinity()
    {
        // tf<2,2>: hypothetical next = 54,
        // so midpoint = 45.
        var result = FloatRounder.Round(
            Q(46), Small, TieMode.EvenRank);

        Assert.AreEqual(
            FloatKind.PositiveInfinity, result.Kind);
    }
    /// <summary>Verifies even rank midpoint overflows for even precision behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EvenRankMidpointOverflowsForEvenPrecision()
    {
        // tf<2,2>: maximum finite rank = 25 (odd).
        // Hypothetical next rank = 26 (even).
        var result = FloatRounder.Round(
            Q(45), Small, TieMode.EvenRank);

        Assert.AreEqual(
            FloatKind.PositiveInfinity, result.Kind);
    }
    /// <summary>Verifies toward zero midpoint stays finite behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TowardZeroMidpointStaysFinite()
    {
        var result = FloatRounder.Round(
            Q(45), Small, TieMode.TowardZero);

        Assert.AreEqual(FloatKind.Finite, result.Kind);

        Assert.AreEqual(0,
            result.ToExactRational().CompareTo(Q(36)));
    }
    /// <summary>Verifies even rank midpoint stays finite for odd precision behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EvenRankMidpointStaysFiniteForOddPrecision()
    {
        // tf<3,2>: max finite = 39,
        // hypothetical next = 45, midpoint = 42.
        // Maximum finite rank = 76 (even).
        var result = FloatRounder.Round(
            Q(42), OddPrecision, TieMode.EvenRank);

        Assert.AreEqual(FloatKind.Finite, result.Kind);

        Assert.AreEqual(0,
            result.ToExactRational().CompareTo(Q(39)));
    }
    /// <summary>Verifies negative overflow preserves sign behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NegativeOverflowPreservesSign()
    {
        var result = FloatRounder.Round(
            Q(-46), Small, TieMode.EvenRank);

        Assert.AreEqual(
            FloatKind.NegativeInfinity, result.Kind);
    }
    /// <summary>Verifies default format has expected boundary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DefaultFormatHasExpectedBoundary()
    {
        var f = new FloatFormat(18, 9);

        var largest = TernaryFloat.Finite(
            f, f.H, f.Emax);

        Assert.IsTrue(largest.IsNormal);
        Assert.AreEqual(f.Emax, largest.Exponent);

        // A canonical NaN uses the reserved exponent.
        var nan = TernaryFloat.NaN(f);

        Assert.AreEqual(f.Emax + 1, nan.Exponent);
    }
}
