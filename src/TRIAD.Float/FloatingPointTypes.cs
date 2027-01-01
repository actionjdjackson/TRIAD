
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
/// <param name="P">Number of balanced significand trits.</param>
/// <param name="E">Number of exponent trits, with the highest encoding reserved for specials.</param>
public sealed record FloatFormat(int P, int E)
{
    // H is the greatest magnitude of a P-trit significand; L is the
    // least normal magnitude at exponents above Emin.
    /// <summary>
    /// Maximum representable positive significand magnitude.
    /// </summary>
    public BigInteger H => (BigInteger.Pow(3, P) - 1) / 2;

    /// <summary>
    /// Minimum normal significand magnitude.
    /// </summary>
    public BigInteger L =>
        (BigInteger.Pow(3, P - 1) + 1) / 2;

    /// <summary>
    /// Minimum finite exponent, also used for canonical zero and subnormals.
    /// </summary>
    public int Emin =>
        -checked((int)((BigInteger.Pow(3, E) - 1) / 2));

    // Highest exponent reserved for special values.
    /// <summary>
    /// Maximum finite exponent, one below the reserved special exponent.
    /// </summary>
    public int Emax => -Emin - 1;

    // Number of positive normal significands at each exponent above Emin;
    // Emin also admits smaller nonzero magnitudes (subnormals).
    /// <summary>
    /// Number of positive normal significands at each exponent.
    /// </summary>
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
    /// <param name="e">Canonical finite exponent.</param>
    /// <param name="m">Canonical nonnegative significand magnitude.</param>
    /// <returns>Ordinal in the nonnegative representable sequence starting at zero.</returns>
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
/// <param name="Numerator">Signed numerator of the exact ratio.</param>
/// <param name="Denominator">Nonzero denominator; normalize to make it positive.</param>
public readonly record struct Rational(
    BigInteger Numerator,
    BigInteger Denominator)
{
    /// <summary>
    /// Reject a zero denominator, move its sign to the numerator and reduce by the greatest
    /// common divisor.
    /// </summary>
    /// <returns>Reduced rational with positive denominator.</returns>
    /// <exception cref="DivideByZeroException">The denominator is zero.</exception>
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
    /// <param name="n">Exact integer numerator.</param>
    /// <returns>Ratio with denominator one.</returns>
    public static Rational FromInteger(BigInteger n) =>
        new(n, BigInteger.One);

    /// <summary>
    /// Add by cross-multiplying numerators over a common denominator and reduce the result.
    /// </summary>
    /// <param name="a">Left addend.</param>
    /// <param name="b">Right addend.</param>
    /// <returns>Reduced exact sum.</returns>
    public static Rational operator +(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator +
            b.Numerator * a.Denominator,
            a.Denominator * b.Denominator).Normalize();

    /// <summary>
    /// Subtract by cross-multiplying numerators over a common denominator and reduce the
    /// result.
    /// </summary>
    /// <param name="a">Minuend.</param>
    /// <param name="b">Subtrahend.</param>
    /// <returns>Reduced exact difference.</returns>
    public static Rational operator -(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator -
            b.Numerator * a.Denominator,
            a.Denominator * b.Denominator).Normalize();

    /// <summary>
    /// Multiply the corresponding numerators and denominators and reduce the exact product.
    /// </summary>
    /// <param name="a">First factor.</param>
    /// <param name="b">Second factor.</param>
    /// <returns>Reduced exact product.</returns>
    public static Rational operator *(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Numerator,
            a.Denominator * b.Denominator).Normalize();

    /// <summary>
    /// Multiply by the reciprocal and reduce; a zero divisor is rejected by normalization.
    /// </summary>
    /// <param name="a">Dividend.</param>
    /// <param name="b">Nonzero divisor.</param>
    /// <returns>Reduced exact quotient.</returns>
    /// <exception cref="DivideByZeroException">The resulting denominator is zero.</exception>
    public static Rational operator /(Rational a, Rational b) =>
        new Rational(a.Numerator * b.Denominator,
            a.Denominator * b.Numerator).Normalize();

    /// <summary>
    /// Compare exact ratios by cross-products, assuming positive denominators.
    /// </summary>
    /// <param name="other">Other rational, with positive denominator like this instance.</param>
    /// <returns>Negative, zero or positive according to the exact numeric ordering.</returns>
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
    /// <summary>
    /// Format controlling the value's significand and exponent widths.
    /// </summary>
    public FloatFormat Format { get; }
    /// <summary>
    /// Signed encoded significand.
    /// </summary>
    public BigInteger Significand { get; }
    /// <summary>
    /// Encoded exponent, including the reserved exponent for special values.
    /// </summary>
    public int Exponent { get; }
    /// <summary>
    /// Finite or nonfinite classification of this value.
    /// </summary>
    public FloatKind Kind { get; }

    /// <summary>
    /// Store an already validated encoding; the public factories enforce canonicality.
    /// </summary>
    /// <param name="format">Validated format.</param>
    /// <param name="significand">Canonical signed significand.</param>
    /// <param name="exponent">Canonical exponent.</param>
    /// <param name="kind">Value classification.</param>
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

    /// <summary>
    /// Whether this is the canonical finite zero.
    /// </summary>
    public bool IsZero =>
        Kind == FloatKind.Finite && Significand.IsZero;

    /// <summary>
    /// Whether this is a nonzero finite value below the normal significand threshold at Emin.
    /// </summary>
    public bool IsSubnormal =>
        Kind == FloatKind.Finite &&
        !Significand.IsZero &&
        Exponent == Format.Emin &&
        BigInteger.Abs(Significand) < Format.L;

    /// <summary>
    /// Whether this is finite and the significand magnitude meets the normal threshold.
    /// </summary>
    public bool IsNormal =>
        Kind == FloatKind.Finite &&
        BigInteger.Abs(Significand) >= Format.L;

    /// <summary>
    /// Validate the finite exponent and significand bounds, permitting subnormals only at
    /// Emin and requiring zero to use Emin.
    /// </summary>
    /// <param name="format">Destination format.</param>
    /// <param name="significand">Signed significand within the format's bounds.</param>
    /// <param name="exponent">Finite exponent, canonical for the supplied significand.</param>
    /// <returns>Validated canonical finite floating-point value.</returns>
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
    /// <param name="format">Destination format.</param>
    /// <returns>Canonical positive infinity encoding.</returns>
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
    /// <param name="format">Destination format.</param>
    /// <returns>Canonical negative infinity encoding.</returns>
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
    /// <param name="format">Destination format.</param>
    /// <returns>Canonical NaN encoding.</returns>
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
    /// <returns>Exact rational represented by this finite value.</returns>
    /// <exception cref="InvalidOperationException">The value is nonfinite.</exception>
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
