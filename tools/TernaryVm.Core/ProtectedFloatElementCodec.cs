using Triad.TernaryAlu;

namespace Triad.TernaryVm;

public interface IProtectedElementCodec<T>
{
    int StorageWordCount { get; }
    T Decode(ReadOnlySpan<TritNumber> elementWords);
    void Encode(T value, Span<TritNumber> elementWords);
}

public sealed class ProtectedFloatElementCodec : IProtectedElementCodec<TernaryFloatValue>
{
    public const int RangeFormatProtectedTag = 30;
    public const int PrecisionFormatProtectedTag = 31;

    private static readonly ProtectedFloatElementCodec Range =
        new(RangeFormatProtectedTag, TernaryVmFloatCodec.RangeFormatId);
    private static readonly ProtectedFloatElementCodec Precision =
        new(PrecisionFormatProtectedTag, TernaryVmFloatCodec.PrecisionFormatId);

    private readonly int formatId;

    private ProtectedFloatElementCodec(int protectedTag, int formatId)
    {
        ProtectedTag = protectedTag;
        this.formatId = formatId;
    }

    public int ProtectedTag { get; }
    public int StorageWordCount => 1;
    public TernaryFloatFormat Format => TernaryVmFloatCodec.GetFormat(formatId);

    public static ProtectedFloatElementCodec ForSignedTag(long signedTag)
    {
        if (signedTag == RangeFormatProtectedTag || signedTag == -RangeFormatProtectedTag)
            return Range;
        if (signedTag == PrecisionFormatProtectedTag || signedTag == -PrecisionFormatProtectedTag)
            return Precision;
        throw new ArgumentOutOfRangeException(
            nameof(signedTag), signedTag, "Unsupported protected float element tag.");
    }

    public TernaryFloatValue Decode(ReadOnlySpan<TritNumber> elementWords)
    {
        ValidateElementWidth(elementWords.Length, nameof(elementWords));
        var word = elementWords[0];
        ArgumentNullException.ThrowIfNull(word);
        if (word.Equals(TernaryVmInteger.FromInt64(0)))
            return CanonicalZero();
        return TernaryVmFloatCodec.Decode(word, formatId);
    }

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
    internal TritNumber DecodeScalarWordFromStorage(TritNumber storageWord) =>
        TernaryVmFloatCodec.Encode(Decode([storageWord]), formatId);

    internal TritNumber EncodeStorageWordFromScalar(TritNumber scalarWord)
    {
        // Strict scalar decoding rejects raw zero and malformed F27 words.
        var value = TernaryVmFloatCodec.Decode(scalarWord, formatId);
        Span<TritNumber> words = [scalarWord];
        Encode(value, words);
        return words[0];
    }

    private TernaryFloatValue CanonicalZero() =>
        TernaryFloatValue.Finite(
            Format,
            TritNumber.Parse(new string('0', Format.Precision)),
            Format.MinimumExponent);

    private void ValidateElementWidth(int wordCount, string parameterName)
    {
        if (wordCount != StorageWordCount)
            throw new ArgumentException(
                $"This protected float format requires {StorageWordCount} storage word.",
                parameterName);
    }
}
