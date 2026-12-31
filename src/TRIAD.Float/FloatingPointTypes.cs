
using System;
using System.Numerics;

namespace Triad.Float;

/// <summary>
/// Specifies how nearest rounding resolves exact midpoint ties; TowardZero is not a directed
/// rounding mode.
/// </summary>
public enum TieMode
{
    EvenRank,
    TowardZero
}

/// <summary>
/// Classifies finite values and the three supported nonfinite encodings.
/// </summary>
public enum FloatKind
{
    Finite,
    PositiveInfinity,
    NegativeInfinity,
    NaN
}

/// <summary>
/// Describes a balanced-ternary format with P significand trits and E exponent trits; the
/// highest exponent is reserved for special values.
/// </summary>
public sealed record FloatFormat(int P, int E)
{
    // H is the greatest magnitude of a P-trit significand; L is the
    // least normal magnitude at exponents above Emin.
    public BigInteger H => (BigInteger.Pow(3, P) - 1) / 2;

    public BigInteger L =>
        (BigInteger.Pow(3, P - 1) + 1) / 2;

    public int Emin =>
        -checked((int)((BigInteger.Pow(3, E) - 1) / 2));

    // Highest exponent reserved for special values.
    public int Emax => -Emin - 1;

    // Number of positive normal significands at each exponent above Emin;
    // Emin also admits smaller nonzero magnitudes (subnormals).
    public BigInteger NormalCountPerExponent =>
        BigInteger.Pow(3, P - 1);

    /// <summary>
    /// Check minimum widths and the reference implementation's host int exponent limit.
    /// </summary>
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

    /// <summary>
    /// Compute the ordinal of a nonnegative representable magnitude, starting with zero, for
    /// even-rank midpoint resolution. Expects a canonical magnitude and exponent.
    /// </summary>
    public BigInteger PositiveRank(int e, BigInteger m)
    {
        if (e == Emin)
            return m;

        return H + (e - Emin - 1) *
            NormalCountPerExponent + (m - L + 1);
    }
}

/// <summary>
/// Stores an exact ratio of arbitrary-precision integers. Normalize before comparisons to
/// establish a positive nonzero denominator and reduced fraction.
/// </summary>
public readonly record struct Rational(
    BigInteger Numerator,
    BigInteger Denominator)
{
    /// <summary>
    /// Reject a zero denominator, move its sign to the numerator and reduce by the greatest
    /// common divisor.
    /// </summary>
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

    /// <summary>
    /// Represent an exact integer with denominator one.
    /// </summary>
    public static Rational FromInteger(BigInteger n) =>
        new(n, BigInteger.One);

    /// <summary>
    /// Add by cross-multiplying numerators over a common denominator and reduce the result.
    /// </summary>
    public static Rational operator +(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator +
            b.Numerator * a.Denominator,
            a.Denominator * b.Denominator).Normalize();

    /// <summary>
    /// Subtract by cross-multiplying numerators over a common denominator and reduce the
    /// result.
    /// </summary>
    public static Rational operator -(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator -
            b.Numerator * a.Denominator,
            a.Denominator * b.Denominator).Normalize();

    /// <summary>
    /// Multiply the corresponding numerators and denominators and reduce the exact product.
    /// </summary>
    public static Rational operator *(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Numerator,
            a.Denominator * b.Denominator).Normalize();

    /// <summary>
    /// Multiply by the reciprocal and reduce; a zero divisor is rejected by normalization.
    /// </summary>
    public static Rational operator /(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator,
            a.Denominator * b.Numerator).Normalize();

    /// <summary>
    /// Compare exact ratios by cross-products, assuming positive denominators.
    /// </summary>
    public int CompareTo(Rational other) =>
        (Numerator * other.Denominator)
            .CompareTo(other.Numerator * Denominator);
}


/// <summary>
/// Immutable reference floating-point value with a canonical significand, exponent and
/// classification; finite value is significand times 3 to the power exponent minus (P minus
/// 1).
/// </summary>
public sealed class TernaryFloat
{
    public FloatFormat Format { get; }
    public BigInteger Significand { get; }
    public int Exponent { get; }
    public FloatKind Kind { get; }

    /// <summary>
    /// Store an already validated encoding; the public factories enforce canonicality.
    /// </summary>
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

    /// <summary>
    /// Validate the finite exponent and significand bounds, permitting subnormals only at
    /// Emin and requiring zero to use Emin.
    /// </summary>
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

    /// <summary>
    /// Construct positive infinity using the reserved exponent and maximum positive
    /// significand.
    /// </summary>
    public static TernaryFloat PositiveInfinity(
        FloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        format.Validate();

        return new TernaryFloat(
            format, format.H, format.Emax + 1,
            FloatKind.PositiveInfinity);
    }

    /// <summary>
    /// Construct negative infinity using the reserved exponent and maximum negative
    /// significand magnitude.
    /// </summary>
    public static TernaryFloat NegativeInfinity(
        FloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        format.Validate();

        return new TernaryFloat(
            format, -format.H, format.Emax + 1,
            FloatKind.NegativeInfinity);
    }

    /// <summary>
    /// Construct the unique NaN using the reserved exponent and zero significand.
    /// </summary>
    public static TernaryFloat NaN(FloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        format.Validate();

        return new TernaryFloat(
            format, 0, format.Emax + 1,
            FloatKind.NaN);
    }

    /// <summary>
    /// Recover the exact rational represented by a finite encoding using radix-three scaling;
    /// reject nonfinite values.
    /// </summary>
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
