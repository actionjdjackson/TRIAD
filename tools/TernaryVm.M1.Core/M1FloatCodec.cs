using System.Diagnostics.CodeAnalysis;
using Triad.Float;

namespace Triad.TernaryVm.M1;

// Canonical existing F27 word layout, without a dependency on either VM
// executor or the digit ALU assembly. No implicit normalization of raw words.
/// <summary>
/// Independently encodes and decodes the canonical single-word float layouts used by M1.
/// </summary>
internal static class M1FloatCodec
{
    private static readonly FloatFormat Precision = new(21, 6);
    private static readonly FloatFormat Range = new(18, 9);

    /// <summary>
    /// Select the approved 21/6 precision or 18/9 range F27 format by instruction format ID.
    /// </summary>
    /// <param name="id">Instruction format ID, zero for 21/6 and one for 18/9.</param>
    /// <returns>Matching ternary float format.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The format ID is unsupported.</exception>
    internal static FloatFormat Format(int id) => id switch
    {
        0 => Precision,
        1 => Range,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    /// <summary>
    /// Split a signed word into centered significand and exponent; reject malformed finite
    /// encodings and unrecognized special-value patterns.
    /// </summary>
    /// <param name="word">Signed 27-trit raw float word.</param>
    /// <param name="id">Instruction format ID, zero or one.</param>
    /// <param name="value">Decoded typed float on success; null on a rejected encoding.</param>
    /// <returns>True for a canonical finite or supported special representation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The selected format ID is invalid when decoding an in-range word.</exception>
    internal static bool TryDecode(long word, int id, [NotNullWhen(true)] out TernaryFloat? value)
    {
        value = null;
        if (word is < -M1LocalHandle.MaximumWord or > M1LocalHandle.MaximumWord) return false;
        var format = Format(id);
        long max = M1Instruction.Maximum(format.P);
        long radix = 2 * max + 1;
        long m = word % radix;
        if (m > max) m -= radix;
        if (m < -max) m += radix;
        int e = (int)((word - m) / radix);
        if (e == format.Emax + 1)
        {
            value = m == 0 ? TernaryFloat.NaN(format) :
                m == max ? TernaryFloat.PositiveInfinity(format) :
                m == -max ? TernaryFloat.NegativeInfinity(format) : null;
            return value is not null;
        }
        if (e < format.Emin || e > format.Emax ||
            (e != format.Emin && Math.Abs(m) < format.L)) return false;
        value = TernaryFloat.Finite(format, m, e);
        return true;
    }

    /// <summary>
    /// Pack a supported float's exponent and significand into a single signed 27-trit word.
    /// </summary>
    /// <param name="value">Typed canonical float in one of the two supported formats.</param>
    /// <returns>Signed 27-trit word combining exponent and significand.</returns>
    /// <exception cref="ArgumentException">The float format is unsupported.</exception>
    internal static long Encode(TernaryFloat value)
    {
        if (value.Format != Precision && value.Format != Range)
            throw new ArgumentException("Unsupported M1 float format.", nameof(value));
        long radix = 2 * M1Instruction.Maximum(value.Format.P) + 1;
        return value.Exponent * radix + (long)value.Significand;
    }
}
