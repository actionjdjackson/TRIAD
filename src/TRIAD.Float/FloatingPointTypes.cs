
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


public sealed class TernaryFloat
{
    public FloatFormat Format { get; }
    public BigInteger Significand { get; }
    public int Exponent { get; }
    public FloatKind Kind { get; }

    private TernaryFloat(
        FloatFormat format,
        BigInteger significand,
        int exponent,
        FloatKind kind)
    {
        Format = format;
        Significand = significand;
        Exponent = exponent;
        Kind = kind;
    }

    public bool IsZero =>
        Kind == FloatKind.Finite && Significand.IsZero;

    public bool IsSubnormal =>
        Kind == FloatKind.Finite &&
        !Significand.IsZero &&
        Exponent == Format.Emin &&
        BigInteger.Abs(Significand) < Format.L;

    public bool IsNormal =>
        Kind == FloatKind.Finite &&
        BigInteger.Abs(Significand) >= Format.L;

    public static TernaryFloat Finite(
        FloatFormat format,
        BigInteger significand,
        int exponent)
    {
        ArgumentNullException.ThrowIfNull(format);
        format.Validate();

        BigInteger magnitude =
            BigInteger.Abs(significand);

        // A single canonical representation for zero.
        if (magnitude.IsZero)
        {
            if (exponent != format.Emin)
                throw new ArgumentException(
                    "Zero must use the minimum exponent.");

            return new TernaryFloat(
                format, 0, format.Emin, FloatKind.Finite);
        }

        if (exponent < format.Emin ||
            exponent > format.Emax)
            throw new ArgumentOutOfRangeException(
                nameof(exponent));

        if (magnitude > format.H)
            throw new ArgumentOutOfRangeException(
                nameof(significand),
                "Significand exceeds the format width.");

        // Subnormal values are permitted only
        // at the minimum exponent.
        if (exponent != format.Emin &&
            magnitude < format.L)
            throw new ArgumentException(
                "Non-normal significand at nonminimum exponent.");

        return new TernaryFloat(
            format, significand, exponent, FloatKind.Finite);
    }

    public static TernaryFloat PositiveInfinity(
        FloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        format.Validate();

        return new TernaryFloat(
            format, format.H, format.Emax + 1,
            FloatKind.PositiveInfinity);
    }

    public static TernaryFloat NegativeInfinity(
        FloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        format.Validate();

        return new TernaryFloat(
            format, -format.H, format.Emax + 1,
            FloatKind.NegativeInfinity);
    }

    public static TernaryFloat NaN(FloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        format.Validate();

        return new TernaryFloat(
            format, 0, format.Emax + 1,
            FloatKind.NaN);
    }

    public Rational ToExactRational()
    {
        if (Kind != FloatKind.Finite)
            throw new InvalidOperationException(
                "Nonfinite values have no rational representation.");

        int power = Exponent - (Format.P - 1);

        return power >= 0
            ? Rational.FromInteger(
                Significand * BigInteger.Pow(3, power))
            : new Rational(
                Significand,
                BigInteger.Pow(3, -power));
    }
}
