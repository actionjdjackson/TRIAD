using System.Numerics;

namespace Triad.Float;

/// <summary>Shared finite runtime-input conversion, independent of transport and target.</summary>
public static class FloatEntryConversion
{
    /// <summary>
    /// Normalize a finite input and reject magnitudes above maximum finite before
    /// nearest-even-rank rounding. Runtime input admission is stricter than arithmetic
    /// overflow rounding.
    /// </summary>
    /// <param name="format">Destination floating-point format.</param>
    /// <param name="input">Exact rational input.</param>
    /// <returns>Finite value rounded with even-rank ties, including rounding to zero for sufficiently small inputs.</returns>
    /// <exception cref="ArgumentException">Input has a zero denominator.</exception>
    /// <exception cref="OverflowException">Exact magnitude exceeds maximum finite.</exception>
    public static TernaryFloat FromRational(FloatFormat format, Rational input)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (input.Denominator.IsZero) throw new ArgumentException("A finite rational requires a nonzero denominator.", nameof(input));
        var q = input.Normalize();
        var largest = TernaryFloat.Finite(format, format.H, format.Emax).ToExactRational();
        var magnitude = new Rational(BigInteger.Abs(q.Numerator), q.Denominator);
        if (magnitude.CompareTo(largest) > 0)
            throw new OverflowException($"Finite input magnitude exceeds tf<{format.P},{format.E}>.");
        return FloatRounder.Round(q, format, TieMode.EvenRank);
    }
}
