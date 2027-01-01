using Triad.Float;

namespace Triad.TernaryVm;

/// <summary>Canonical 27-trit float words, selected by an explicit format ID.</summary>
public static class TernaryVmFloatCodec
{
    public const int WordWidth = 27;
    public const int Precision = 21;
    public const int ExponentWidth = 6;
    /// <summary>
    /// Precision-oriented F27 format with 21 significand trits and six exponent trits.
    /// </summary>
    public static TernaryFloatFormat Format { get; } = new(Precision, ExponentWidth);

    public const int RangeFormatId = 1;
    public const int PrecisionFormatId = 0;
    public const int PrecisionTag = 10000 + 256 * 21 + 6;
    public const int RangeTag = 10000 + 256 * 18 + 9;
    /// <summary>
    /// Range-oriented F27 format with 18 significand trits and nine exponent trits.
    /// </summary>
    public static TernaryFloatFormat RangeFormat { get; } = new(18, 9);
    /// <summary>
    /// Resolve the ALU float format associated with a registered VM format identifier.
    /// </summary>
    /// <param name="id">VM format ID: zero precision-oriented, one range-oriented.</param>
    /// <returns>Shared ALU format for the selected ID.</returns>
    /// <exception cref="ArgumentOutOfRangeException">ID is not registered.</exception>
    public static TernaryFloatFormat GetFormat(int id) => id switch
    {
        PrecisionFormatId => Format, RangeFormatId => RangeFormat,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };
    /// <summary>
    /// Recognize a VM float array element tag.
    /// </summary>
    /// <param name="tag">Candidate legacy VM float buffer type tag.</param>
    /// <returns>True only for the two registered scalar float tags.</returns>
    public static bool IsFloatTag(long tag) => tag is PrecisionTag or RangeTag;
    /// <summary>
    /// Map a registered array element tag to its scalar float format identifier.
    /// </summary>
    /// <param name="tag">Registered legacy array element tag.</param>
    /// <returns>Corresponding scalar format ID.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Tag is not registered.</exception>
    public static int IdForTag(long tag) => tag switch
    {
        PrecisionTag => PrecisionFormatId, RangeTag => RangeFormatId,
        _ => throw new ArgumentOutOfRangeException(nameof(tag))
    };
    /// <summary>
    /// Resolve the reference arithmetic format corresponding to a VM format identifier.
    /// </summary>
    /// <param name="id">Registered VM format ID.</param>
    /// <returns>Matching reference arithmetic format with the same precision and exponent width.</returns>
    public static FloatFormat ReferenceFormat(int id)
    {
        var format = GetFormat(id);
        return new(format.Precision, format.ExponentWidth);
    }
    /// <summary>
    /// Convert a reference ternary float value to its encoded VM word.
    /// </summary>
    /// <param name="value">Exact reference float in either registered 27-trit format.</param>
    /// <returns>Packed scalar word formed from the signed exponent and significand fields.</returns>
    /// <exception cref="ArgumentException">Reference format is unsupported.</exception>
    public static TritNumber EncodeReference(TernaryFloat value)
    {
        if (value.Format != ReferenceFormat(0) && value.Format != ReferenceFormat(1))
            throw new ArgumentException("Unsupported VM float format.", nameof(value));
        return TernaryVmInteger.FromInt64(checked((long)(value.Exponent *
            System.Numerics.BigInteger.Pow(3, value.Format.P) + value.Significand)));
    }
    /// <summary>
    /// Return the canonical encoded scalar zero for a registered float array tag.
    /// </summary>
    /// <param name="tag">Registered legacy float buffer tag.</param>
    /// <returns>Canonical scalar encoding of numeric zero in that format, not protected raw-zero storage.</returns>
    public static TritNumber ZeroForTag(long tag)
    {
        var f = GetFormat(IdForTag(tag));
        return Encode(TernaryFloatValue.Finite(f, TritNumber.Parse(new string('0', f.Precision)), f.MinimumExponent), IdForTag(tag));
    }

    /// <summary>Packs an existing exact F27 encoding without rounding or numerical conversion.</summary>
    /// <param name="value">Canonical typed precision-oriented float.</param>
    /// <returns>Exact packed 27-trit scalar encoding.</returns>
    public static TritNumber Encode(TernaryFloatValue value) => Encode(value, 0);

    /// <summary>
    /// Encode a ternary floating-point value into its registered VM word format.
    /// </summary>
    /// <param name="value">Canonical typed float in the selected precision and exponent format.</param>
    /// <param name="formatId">Registered VM format ID.</param>
    /// <returns>Exact scalar word with exponent followed by significand.</returns>
    /// <exception cref="ArgumentException">Value format differs from requested format.</exception>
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
    /// <param name="word">27-trit precision-format scalar word.</param>
    /// <returns>Decoded canonical typed value.</returns>
    /// <exception cref="TernaryVmDecodeException">Float encoding is invalid.</exception>
    public static TernaryFloatValue Decode(TritNumber word) => Decode(word, 0);

    /// <summary>
    /// Decode a scalar Float27 word, rejecting noncanonical representations or invalid format
    /// fields.
    /// </summary>
    /// <param name="word">27-trit scalar register word.</param>
    /// <param name="formatId">Registered VM format ID defining exponent and significand widths.</param>
    /// <returns>Canonical finite value, infinity or NaN without normalization.</returns>
    /// <exception cref="TernaryVmDecodeException">Word width or canonical encoding is invalid.</exception>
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
    /// <param name="word">Canonical precision-format scalar word.</param>
    /// <returns>Decimal presentation string from the reference display helper.</returns>
    public static string FormatDecimal(TritNumber word) => FormatText(word, false);

    /// <summary>
    /// Format a scalar float word using the default codec and requested exactness.
    /// </summary>
    /// <param name="word">Canonical precision-format scalar word.</param>
    /// <param name="exact">True for exact rational finite display; false for normal decimal display.</param>
    /// <returns>Rendered finite or special value as text.</returns>
    public static string FormatText(TritNumber word, bool exact) => FormatText(word, exact, 0);

    /// <summary>
    /// Decode and render the specified scalar float format as text.
    /// </summary>
    /// <param name="word">Canonical scalar word in the specified format.</param>
    /// <param name="exact">True to display finite values as exact integer or reduced rational; false for decimal display.</param>
    /// <param name="formatId">Registered VM format ID.</param>
    /// <returns>Display text, leaving the encoded value unchanged.</returns>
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

    /// <summary>
    /// Construct a VM decode exception identifying an invalid float encoding.
    /// </summary>
    /// <param name="message">Diagnostic detail for the malformed word.</param>
    /// <returns>Decode exception carrying InvalidFloatEncoding.</returns>
    private static TernaryVmDecodeException Invalid(string message) =>
        new(TernaryVmTrap.InvalidFloatEncoding, message);
}
