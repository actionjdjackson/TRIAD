using Triad.Float;

namespace Triad.TernaryVm;

/// <summary>Canonical 27-trit float words, selected by an explicit format ID.</summary>
public static class TernaryVmFloatCodec
{
    public const int WordWidth = 27;
    public const int Precision = 21;
    public const int ExponentWidth = 6;
    public static TernaryFloatFormat Format { get; } = new(Precision, ExponentWidth);

    public const int RangeFormatId = 1;
    public const int PrecisionFormatId = 0;
    public const int PrecisionTag = 10000 + 256 * 21 + 6;
    public const int RangeTag = 10000 + 256 * 18 + 9;
    public static TernaryFloatFormat RangeFormat { get; } = new(18, 9);
    public static TernaryFloatFormat GetFormat(int id) => id switch
    {
        PrecisionFormatId => Format, RangeFormatId => RangeFormat,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
    public static bool IsFloatTag(long tag) => tag is PrecisionTag or RangeTag;
    public static int IdForTag(long tag) => tag switch
    {
        PrecisionTag => PrecisionFormatId, RangeTag => RangeFormatId,
        _ => throw new ArgumentOutOfRangeException(nameof(tag))
    };
    public static FloatFormat ReferenceFormat(int id)
    {
        var format = GetFormat(id);
        return new(format.Precision, format.ExponentWidth);
    }
    public static TritNumber EncodeReference(TernaryFloat value)
    {
        if (value.Format != ReferenceFormat(0) && value.Format != ReferenceFormat(1))
            throw new ArgumentException("Unsupported VM float format.", nameof(value));
        return TernaryVmInteger.FromInt64(checked((long)(value.Exponent *
            System.Numerics.BigInteger.Pow(3, value.Format.P) + value.Significand)));
    }
    public static TritNumber ZeroForTag(long tag)
    {
        var f = GetFormat(IdForTag(tag));
        return Encode(TernaryFloatValue.Finite(f, TritNumber.Parse(new string('0', f.Precision)), f.MinimumExponent), IdForTag(tag));
    }

    /// <summary>Packs an existing exact F27 encoding without rounding or numerical conversion.</summary>
    public static TritNumber Encode(TernaryFloatValue value) => Encode(value, 0);

    public static TritNumber Encode(TernaryFloatValue value, int formatId)
    {
        var format = GetFormat(formatId);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Format.Precision != format.Precision || value.Format.ExponentWidth != format.ExponentWidth)
            throw new ArgumentException("Float value does not match the selected VM format.", nameof(value));

        return TritNumber.Parse(
            TernaryVmInteger.FromInt64(value.Exponent, format.ExponentWidth).ToString() +
            value.Significand.ToString());
    }

    /// <summary>Rejects noncanonical words, including raw integer zero, without normalizing them.</summary>
    public static TernaryFloatValue Decode(TritNumber word) => Decode(word, 0);

    public static TernaryFloatValue Decode(TritNumber word, int formatId)
    {
        var format = GetFormat(formatId);
        ArgumentNullException.ThrowIfNull(word);
        if (word.Width != WordWidth)
            throw Invalid("An F27 word must contain exactly 27 trits.");

        string digits = word.ToString();
        int exponent = checked((int)TernaryVmInteger.ToInt64(TritNumber.Parse(digits[..format.ExponentWidth])));
        TritNumber significand = TritNumber.Parse(digits[format.ExponentWidth..]);
        if (exponent == format.MaximumExponent + 1)
        {
            long m = TernaryVmInteger.ToInt64(significand);
            long maximum = TernaryVmInteger.ToInt64(format.MaximumSignificand);
            if (m == maximum) return TernaryFloatValue.PositiveInfinity(format);
            if (m == -maximum) return TernaryFloatValue.NegativeInfinity(format);
            if (m == 0) return TernaryFloatValue.NaN(format);
            throw Invalid("Reserved F27 special-value significand.");
        }

        try
        {
            return TernaryFloatValue.Finite(format, significand, exponent);
        }
        catch (ArgumentException)
        {
            throw Invalid($"Noncanonical F27 finite value: zero/subnormal significands require exponent {format.MinimumExponent}.");
        }
    }

    /// <summary>Presentation only; does not perform VM arithmetic or alter the word.</summary>
    public static string FormatDecimal(TritNumber word) => FormatText(word, false);

    public static string FormatText(TritNumber word, bool exact) => FormatText(word, exact, 0);

    public static string FormatText(TritNumber word, bool exact, int formatId)
    {
        var value = Decode(word, formatId);
        var format = ReferenceFormat(formatId);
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
