using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>
/// Defines conversion between a typed value and its bounded protected array-element
/// representation.
/// </summary>
/// <typeparam name="T">Typed element value represented by the protected storage codec.</typeparam>
public interface IProtectedElementCodec<T>
{
    /// <summary>
    /// Exact number of 27-trit storage words needed per element.
    /// </summary>
    int StorageWordCount { get; }
    /// <summary>
    /// Decode an element's stored word span into its typed value.
    /// </summary>
    /// <param name="elementWords">Read-only span containing one complete protected element.</param>
    /// <returns>Decoded typed value.</returns>
    T Decode(ReadOnlySpan<TritNumber> elementWords);
    /// <summary>
    /// Encode a typed value into the supplied element word span.
    /// </summary>
    /// <param name="value">Typed element to encode.</param>
    /// <param name="elementWords">Destination span sized for one complete element.</param>
    void Encode(T value, Span<TritNumber> elementWords);
}

/// <summary>
/// Converts between canonical scalar Float27 and protected array storage, reserving the raw
/// zero word for demand-zero elements.
/// </summary>
public sealed class ProtectedFloatElementCodec : IProtectedElementCodec<TernaryFloatValue>
{
    public const int RangeFormatProtectedTag = 30;
    public const int PrecisionFormatProtectedTag = 31;

    private static readonly ProtectedFloatElementCodec Range =
        new(RangeFormatProtectedTag, TernaryVmFloatCodec.RangeFormatId);
    private static readonly ProtectedFloatElementCodec Precision =
        new(PrecisionFormatProtectedTag, TernaryVmFloatCodec.PrecisionFormatId);

    private readonly int formatId;

    /// <summary>
    /// Associate a protected float tag with the corresponding scalar format.
    /// </summary>
    /// <param name="protectedTag">Registered positive protected float tag.</param>
    /// <param name="formatId">Scalar float format identifier used to translate storage words.</param>
    private ProtectedFloatElementCodec(int protectedTag, int formatId)
    {
        ProtectedTag = protectedTag;
        this.formatId = formatId;
    }

    /// <summary>
    /// Positive protected element-type tag for this codec.
    /// </summary>
    public int ProtectedTag { get; }
    /// <summary>
    /// One word of protected payload per scalar float element.
    /// </summary>
    public int StorageWordCount => 1;
    /// <summary>
    /// Precision and exponent format represented by this protected element type.
    /// </summary>
    public TernaryFloatFormat Format => TernaryVmFloatCodec.GetFormat(formatId);

    /// <summary>
    /// Resolve a protected float codec using either sign of the registered element tag.
    /// </summary>
    /// <param name="signedTag">Signed protected tag, including either capacity-policy sign.</param>
    /// <returns>Shared codec for the corresponding supported float format.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Tag is not a registered protected float type.</exception>
    public static ProtectedFloatElementCodec ForSignedTag(long signedTag)
    {
        if (signedTag == RangeFormatProtectedTag || signedTag == -RangeFormatProtectedTag)
            return Range;
        if (signedTag == PrecisionFormatProtectedTag || signedTag == -PrecisionFormatProtectedTag)
            return Precision;
        throw new ArgumentOutOfRangeException(
            nameof(signedTag), signedTag, "Unsupported protected float element tag.");
    }

    /// <summary>
    /// Decode a protected element, translating its raw zero sentinel to canonical Float27
    /// zero.
    /// </summary>
    /// <param name="elementWords">Exactly one non-null protected storage word.</param>
    /// <returns>Decoded typed float; raw zero becomes canonical numeric zero.</returns>
    /// <exception cref="ArgumentException">Span length or word width is invalid.</exception>
    public TernaryFloatValue Decode(ReadOnlySpan<TritNumber> elementWords)
    {
        ValidateElementWidth(elementWords.Length, nameof(elementWords));
        var word = elementWords[0];
        ArgumentNullException.ThrowIfNull(word);
        if (word.Equals(TernaryVmInteger.FromInt64(0)))
            return CanonicalZero();
        return TernaryVmFloatCodec.Decode(word, formatId);
    }

    /// <summary>
    /// Encode the float value as one protected word, using the raw zero sentinel for zero.
    /// </summary>
    /// <param name="value">Typed float with matching precision and exponent width.</param>
    /// <param name="elementWords">Exactly one destination word, replaced only after validation.</param>
    /// <exception cref="ArgumentException">Span size or float format does not match.</exception>
    public void Encode(TernaryFloatValue value, Span<TritNumber> elementWords)
    {
        ValidateElementWidth(elementWords.Length, nameof(elementWords));
        ArgumentNullException.ThrowIfNull(value);
        if (value.Format.Precision != Format.Precision ||
            value.Format.ExponentWidth != Format.ExponentWidth)
            throw new ArgumentException(
                "Float value does not match the protected element tag.", nameof(value));

        var scalarWord = TernaryVmFloatCodec.Encode(value, formatId);
        elementWords[0] = value.IsZero ? TernaryVmInteger.FromInt64(0) : scalarWord;
    }

    // Heap-boundary helpers. The public value/span adapter remains the
    // storage codec; scalar words must never acquire array sentinel semantics.
    /// <summary>
    /// Translate a protected stored float to a canonical register encoding without exposing the
    /// raw-zero storage sentinel.
    /// </summary>
    /// <param name="storageWord">Stored 27-trit protected element word.</param>
    /// <returns>Strict canonical Float27 scalar word.</returns>
    internal TritNumber DecodeScalarWordFromStorage(TritNumber storageWord) =>
        TernaryVmFloatCodec.Encode(Decode([storageWord]), formatId);

    /// <summary>
    /// Validate a scalar Float27 register word and convert it to protected storage encoding.
    /// </summary>
    /// <param name="scalarWord">Canonical Float27 scalar register word in the selected format.</param>
    /// <returns>Protected storage word, with raw integer zero used for numerical zero.</returns>
    internal TritNumber EncodeStorageWordFromScalar(TritNumber scalarWord)
    {
        // Strict scalar decoding rejects raw zero and malformed F27 words.
        var value = TernaryVmFloatCodec.Decode(scalarWord, formatId);
        Span<TritNumber> words = [scalarWord];
        Encode(value, words);
        return words[0];
    }

    /// <summary>
    /// Construct canonical zero for this codec's float format.
    /// </summary>
    /// <returns>Canonical typed zero in this codec's format, with minimum exponent.</returns>
    private TernaryFloatValue CanonicalZero() =>
        TernaryFloatValue.Finite(
            Format,
            TritNumber.Parse(new string('0', Format.Precision)),
            Format.MinimumExponent);

    /// <summary>
    /// Require the exact one-word span for a protected float element.
    /// </summary>
    /// <param name="wordCount">Actual number of supplied words.</param>
    /// <param name="parameterName">Parameter name used in the diagnostic.</param>
    /// <exception cref="ArgumentException">Span is not exactly one word.</exception>
    private void ValidateElementWidth(int wordCount, string parameterName)
    {
        if (wordCount != StorageWordCount)
            throw new ArgumentException(
                $"This protected float format requires {StorageWordCount} storage word.",
                parameterName);
    }
}
