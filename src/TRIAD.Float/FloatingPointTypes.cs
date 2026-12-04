
using System;
using System.Numerics;

namespace Triad.Float;

public enum TieMode
{
    EvenRank,
    TowardZero
}

public enum FloatKind
{
    Finite,
    PositiveInfinity,
    NegativeInfinity,
    NaN
}

public sealed record FloatFormat(int P, int E)
{
    public BigInteger H => (BigInteger.Pow(3, P) - 1) / 2;

    public BigInteger L =>
        (BigInteger.Pow(3, P - 1) + 1) / 2;

    public int Emin =>
        -checked((int)((BigInteger.Pow(3, E) - 1) / 2));

    // Highest exponent reserved for special values.
    public int Emax => -Emin - 1;

    public BigInteger NormalCountPerExponent =>
        BigInteger.Pow(3, P - 1);

    public void Validate()
    {
        if (P < 2 || E < 2)
            throw new ArgumentOutOfRangeException(
                "Floating-point widths must be >= 2.");

        // This reference uses an int exponent.
        if (BigInteger.Pow(3, E) > int.MaxValue)
            throw new NotSupportedException(
                "Exponent width exceeds reference implementation limit.");
    }

    public BigInteger PositiveRank(int e, BigInteger m)
    {
        if (e == Emin)
            return m;

        return H + (e - Emin - 1) *
            NormalCountPerExponent + (m - L + 1);
    }
}

public readonly record struct Rational(
    BigInteger Numerator,
    BigInteger Denominator)
{
    public Rational Normalize()
    {
        if (Denominator.IsZero)
            throw new DivideByZeroException();

        var n = Numerator;
        var d = Denominator;

        if (d.Sign < 0)
        {
            n = -n;
            d = -d;
        }

        var gcd = BigInteger.GreatestCommonDivisor(
            BigInteger.Abs(n), d);

        return new Rational(n / gcd, d / gcd);
    }

    public static Rational FromInteger(BigInteger n) =>
        new(n, BigInteger.One);

    public static Rational operator +(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator +
            b.Numerator * a.Denominator,
            a.Denominator * b.Denominator).Normalize();

    public static Rational operator -(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator -
            b.Numerator * a.Denominator,
            a.Denominator * b.Denominator).Normalize();

    public static Rational operator *(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Numerator,
            a.Denominator * b.Denominator).Normalize();

    public static Rational operator /(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator,
            a.Denominator * b.Numerator).Normalize();

    public int CompareTo(Rational other) =>
        (Numerator * other.Denominator)
            .CompareTo(other.Numerator * Denominator);
}

public readonly record struct TernaryFloat(
    FloatFormat Format,
    BigInteger Significand,
    int Exponent,
    FloatKind Kind = FloatKind.Finite)
{
    public bool IsZero =>
        Kind == FloatKind.Finite && Significand.IsZero;

    public Rational ToExactRational()
    {
        if (Kind != FloatKind.Finite)
            throw new InvalidOperationException(
                "Nonfinite value has no rational value.");

        int power = Exponent - (Format.P - 1);

        return power >= 0
            ? Rational.FromInteger(
                Significand * BigInteger.Pow(3, power))
            : new Rational(
                Significand, BigInteger.Pow(3, -power));
    }
}
