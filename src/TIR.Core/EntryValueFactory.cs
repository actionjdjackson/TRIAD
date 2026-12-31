using Triad.Float;

namespace Triad.Tir;

/// <summary>Transport-independent construction of finite float entry values.
/// Input conversion uses a fixed rounding policy and rejects magnitudes outside
/// the finite domain, even when ordinary arithmetic would round to its endpoint.</summary>
public static class EntryValueFactory
{
    /// <summary>
    /// Convert an exact rational input into a finite value of the declared ternary float
    /// format using the shared entry rounding and range policy.
    /// </summary>
    public static TirValue FromRational(TirType type, Rational input)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsFloat) throw new ArgumentException("Expected a ternary float type.", nameof(type));
        return TirValue.FromFloat(type, FloatEntryConversion.FromRational(type.FloatFormat, input));
    }
}
