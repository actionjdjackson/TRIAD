using Triad.Float;

namespace Triad.TernaryVm;

/// <summary>Canonical F27 data words: six exponent trits followed by 21 significand trits.</summary>
public static class TernaryVmFloatCodec
{
    public const int WordWidth = 27;
    public const int Precision = 21;
    public const int ExponentWidth = 6;
    public static TernaryFloatFormat Format { get; } = new(Precision, ExponentWidth);

    /// <summary>Packs an existing exact F27 encoding without rounding or numerical conversion.</summary>
    public static TritNumber Encode(TernaryFloatValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Format.Precision != Precision || value.Format.ExponentWidth != ExponentWidth)
            throw new ArgumentException("The VM float word codec supports only tf<21,6>.", nameof(value));

        return TritNumber.Parse(
            TernaryVmInteger.FromInt64(value.Exponent, ExponentWidth).ToString() +
            value.Significand.ToString());
    }

    /// <summary>Rejects noncanonical words, including raw integer zero, without normalizing them.</summary>
    public static TernaryFloatValue Decode(TritNumber word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Width != WordWidth)
            throw Invalid("An F27 word must contain exactly 27 trits.");

        string digits = word.ToString();
        int exponent = checked((int)TernaryVmInteger.ToInt64(TritNumber.Parse(digits[..ExponentWidth])));
        TritNumber significand = TritNumber.Parse(digits[ExponentWidth..]);
        if (exponent == Format.MaximumExponent + 1)
        {
            long m = TernaryVmInteger.ToInt64(significand);
            long maximum = TernaryVmInteger.ToInt64(Format.MaximumSignificand);
            if (m == maximum) return TernaryFloatValue.PositiveInfinity(Format);
            if (m == -maximum) return TernaryFloatValue.NegativeInfinity(Format);
            if (m == 0) return TernaryFloatValue.NaN(Format);
            throw Invalid("Reserved F27 special-value significand.");
        }

        try
        {
            return TernaryFloatValue.Finite(Format, significand, exponent);
        }
        catch (ArgumentException)
        {
            throw Invalid("Noncanonical F27 finite value: zero/subnormal significands require exponent -364.");
        }
    }

    /// <summary>Presentation only; does not perform VM arithmetic or alter the word.</summary>
    public static string FormatDecimal(TritNumber word) => FormatText(word, false);

    public static string FormatText(TritNumber word, bool exact)
    {
        var value = Decode(word);
        var format = new FloatFormat(Precision, ExponentWidth);
        var displayValue = value.Kind switch
        {
            TernaryFloatAluKind.NaN => TernaryFloat.NaN(format),
            TernaryFloatAluKind.PositiveInfinity => TernaryFloat.PositiveInfinity(format),
            TernaryFloatAluKind.NegativeInfinity => TernaryFloat.NegativeInfinity(format),
            _ => TernaryFloat.Finite(format, TernaryVmInteger.ToInt64(value.Significand), value.Exponent)
        };
        if (!exact || displayValue.Kind != FloatKind.Finite) return FloatDisplay.Decimal(displayValue);
        var q = displayValue.ToExactRational().Normalize();
        return q.Denominator.IsOne ? q.Numerator.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : q.Numerator.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + q.Denominator.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static TernaryVmDecodeException Invalid(string message) =>
        new(TernaryVmTrap.InvalidFloatEncoding, message);
}
