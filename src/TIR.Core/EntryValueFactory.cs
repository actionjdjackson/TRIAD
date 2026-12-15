using System.Numerics;
using Triad.Float;

namespace Triad.Tir;

/// <summary>Transport-independent construction of finite float entry values.
/// Input conversion uses a fixed rounding policy and rejects magnitudes outside
/// the finite domain, even when ordinary arithmetic would round to its endpoint.</summary>
public static class EntryValueFactory
{
    public static TirValue FromRational(TirType type, Rational input)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsFloat) throw new ArgumentException("Expected a ternary float type.", nameof(type));
        if (input.Denominator.IsZero) throw new ArgumentException("A finite rational requires a nonzero denominator.", nameof(input));
        var q = input.Normalize();
        var format = type.FloatFormat;
        var largest = TernaryFloat.Finite(format, format.H, format.Emax).ToExactRational();
        var magnitude = new Rational(BigInteger.Abs(q.Numerator), q.Denominator);
        if (magnitude.CompareTo(largest) > 0)
            throw new OverflowException($"Finite input magnitude exceeds {type}.");
        return TirValue.FromFloat(type, FloatRounder.Round(q, format, TieMode.EvenRank));
    }
}
