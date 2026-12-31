namespace Triad.Float;

/// <summary>Immutable CX2 reference value. Numeric equality is NaN-aware.</summary>
public sealed class TernaryComplex
{
    public TernaryFloat Real { get; }
    public TernaryFloat Imaginary { get; }
    public FloatFormat Format => Real.Format;

    /// <summary>
    /// Create an immutable Cartesian pair with matching components in either approved 27-trit
    /// format.
    /// </summary>
    public TernaryComplex(TernaryFloat real, TernaryFloat imaginary)
    {
        ArgumentNullException.ThrowIfNull(real);
        ArgumentNullException.ThrowIfNull(imaginary);
        if (real.Format != imaginary.Format)
            throw new ArgumentException("Complex components must have the same format.", nameof(imaginary));
        if (real.Format is not ({ P: 18, E: 9 } or { P: 21, E: 6 }))
            throw new NotSupportedException("CX2 requires tf<18,9> or tf<21,6> components.");
        Real = real;
        Imaginary = imaginary;
    }

    /// <summary>
    /// Check operand presence, shared component format and tie mode before arithmetic or
    /// equality.
    /// </summary>
    private static void Validate(TernaryComplex x, TernaryComplex y, TieMode mode)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        if (x.Format != y.Format)
            throw new ArgumentException("Complex formats must match.", nameof(y));
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
    }

    /// <summary>
    /// Compare canonical component values numerically; either NaN component makes equality
    /// false.
    /// </summary>
    public static bool NumericEquals(TernaryComplex x, TernaryComplex y)
    {
        Validate(x, y, TieMode.EvenRank);
        // Compare canonical scalar encodings, excluding NaN even when its encoding is
        // identical.
        static bool Same(TernaryFloat a, TernaryFloat b) =>
            a.Kind != FloatKind.NaN && a.Kind == b.Kind &&
            a.Significand == b.Significand && a.Exponent == b.Exponent;
        return Same(x.Real, y.Real) && Same(x.Imaginary, y.Imaginary);
    }

    /// <summary>
    /// Negate only the imaginary component, including signed infinities, and preserve NaN and
    /// canonical zero.
    /// </summary>
    public TernaryComplex Conjugate() => new(Real, Imaginary.Kind switch
    {
        FloatKind.PositiveInfinity => TernaryFloat.NegativeInfinity(Format),
        FloatKind.NegativeInfinity => TernaryFloat.PositiveInfinity(Format),
        FloatKind.NaN => Imaginary,
        _ => TernaryFloat.Finite(Format, -Imaginary.Significand, Imaginary.Exponent)
    });

    /// <summary>
    /// Round each component's sum independently through the reference scalar arithmetic.
    /// </summary>
    public static TernaryComplex Add(TernaryComplex x, TernaryComplex y, TieMode mode)
    {
        Validate(x, y, mode);
        return new(FloatArithmetic.Add(x.Real, y.Real, mode),
                   FloatArithmetic.Add(x.Imaginary, y.Imaginary, mode));
    }

    /// <summary>
    /// Round each component's difference independently through the reference scalar
    /// arithmetic.
    /// </summary>
    public static TernaryComplex Subtract(TernaryComplex x, TernaryComplex y, TieMode mode)
    {
        Validate(x, y, mode);
        return new(FloatArithmetic.Subtract(x.Real, y.Real, mode),
                   FloatArithmetic.Subtract(x.Imaginary, y.Imaginary, mode));
    }

    /// <summary>
    /// Identify a component for which exact rational arithmetic is defined.
    /// </summary>
    private static bool Finite(TernaryFloat a) => a.Kind == FloatKind.Finite;
    private bool IsFinite => Finite(Real) && Finite(Imaginary);

    // Compute (ab +/- cd) / denominator. A supplied denominator is exact,
    // finite and positive. Never round a finite intermediate product.
    private static TernaryFloat Combine(TernaryFloat a, TernaryFloat b,
        TernaryFloat c, TernaryFloat d, bool subtract, TieMode mode, Rational? denominator = null)
    {
        if (Finite(a) && Finite(b) && Finite(c) && Finite(d))
        {
            var left = a.ToExactRational() * b.ToExactRational();
            var right = c.ToExactRational() * d.ToExactRational();
            var sum = subtract ? left - right : left + right;
            return FloatRounder.Round(denominator is Rational scale ? sum / scale : sum,
                a.Format, mode);
        }

        // At least one term is NaN or infinite. A mathematically finite
        // companion cannot change it, even if rounding that term would overflow.
        TernaryFloat SpecialTerm(TernaryFloat u, TernaryFloat v) =>
            Finite(u) && Finite(v) ? TernaryFloat.Finite(u.Format, 0, u.Format.Emin)
                : FloatArithmetic.Multiply(u, v, mode);
        var first = SpecialTerm(a, b);
        var second = SpecialTerm(c, d);
        return subtract ? FloatArithmetic.Subtract(first, second, mode)
                        : FloatArithmetic.Add(first, second, mode);
    }

    /// <summary>
    /// Compute real ac-bd and imaginary ad+bc, combining unrounded finite products before one
    /// rounding per component.
    /// </summary>
    public static TernaryComplex Multiply(TernaryComplex x, TernaryComplex y, TieMode mode)
    {
        Validate(x, y, mode);
        return new(Combine(x.Real, y.Real, x.Imaginary, y.Imaginary, true, mode),
                   Combine(x.Real, y.Imaginary, x.Imaginary, y.Real, false, mode));
    }

    /// <summary>
    /// Compute real squared plus imaginary squared with exact finite intermediates and the
    /// specified per-term exceptional rules.
    /// </summary>
    public TernaryFloat AbsSquared(TieMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        return Combine(Real, Real, Imaginary, Imaginary, false, mode);
    }

    /// <summary>
    /// Divide using the exact positive squared norm of a finite nonzero divisor; classify
    /// zero, NaN and infinite divisors first to avoid premature rounding and overflow.
    /// </summary>
    public static TernaryComplex Divide(TernaryComplex x, TernaryComplex y, TieMode mode)
    {
        Validate(x, y, mode);
        if (!y.IsFinite || (y.Real.IsZero && y.Imaginary.IsZero))
        {
            bool infiniteDivisor = !y.IsFinite && y.Real.Kind != FloatKind.NaN &&
                y.Imaginary.Kind != FloatKind.NaN;
            var result = infiniteDivisor && x.IsFinite
                ? TernaryFloat.Finite(x.Format, 0, x.Format.Emin)
                : TernaryFloat.NaN(x.Format);
            return new(result, result);
        }

        var c = y.Real.ToExactRational();
        var d = y.Imaginary.ToExactRational();
        var scale = c * c + d * d;
        return new(Combine(x.Real, y.Real, x.Imaginary, y.Imaginary, false, mode, scale),
                   Combine(x.Imaginary, y.Real, x.Real, y.Imaginary, true, mode, scale));
    }
}
