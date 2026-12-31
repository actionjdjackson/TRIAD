using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Two protected F27 words in real, imaginary order. Zero sentinels
/// are storage-only and apply independently to each component.</summary>
public sealed class ProtectedComplexElementCodec : IProtectedElementCodec<TernaryComplexValue>
{
    public const int RangeFormatProtectedTag = 32;
    public const int PrecisionFormatProtectedTag = 33;
    private static readonly ProtectedComplexElementCodec Range =
        new(RangeFormatProtectedTag, ProtectedFloatElementCodec.RangeFormatProtectedTag);
    private static readonly ProtectedComplexElementCodec Precision =
        new(PrecisionFormatProtectedTag, ProtectedFloatElementCodec.PrecisionFormatProtectedTag);

    private readonly ProtectedFloatElementCodec component;

    /// <summary>
    /// Bind the complex array tag to its protected scalar component codec.
    /// </summary>
    private ProtectedComplexElementCodec(int tag, int componentTag)
    {
        ProtectedTag = tag;
        component = ProtectedFloatElementCodec.ForSignedTag(componentTag);
    }

    public int ProtectedTag { get; }
    public int StorageWordCount => 2;
    public TernaryFloatFormat Format => component.Format;
    /// <summary>
    /// Recognize a registered positive complex element tag.
    /// </summary>
    internal static bool IsAbsoluteTag(long tag) =>
        tag is RangeFormatProtectedTag or PrecisionFormatProtectedTag;

    /// <summary>
    /// Resolve the complex codec from a growable or fixed-capacity signed tag.
    /// </summary>
    public static ProtectedComplexElementCodec ForSignedTag(long signedTag)
    {
        if (signedTag == RangeFormatProtectedTag || signedTag == -RangeFormatProtectedTag) return Range;
        if (signedTag == PrecisionFormatProtectedTag || signedTag == -PrecisionFormatProtectedTag) return Precision;
        throw new ArgumentOutOfRangeException(nameof(signedTag), signedTag, "Unsupported protected complex element tag.");
    }

    /// <summary>
    /// Decode the two protected words into a complex value, restoring scalar zero encodings.
    /// </summary>
    public TernaryComplexValue Decode(ReadOnlySpan<TritNumber> elementWords)
    {
        ValidateWidth(elementWords.Length);
        var real = component.Decode(elementWords[..1]);
        var imaginary = component.Decode(elementWords[1..]);
        return new(real, imaginary);
    }

    /// <summary>
    /// Encode both components into a two-word protected array element.
    /// </summary>
    public void Encode(TernaryComplexValue value, Span<TritNumber> elementWords)
    {
        ValidateWidth(elementWords.Length);
        ArgumentNullException.ThrowIfNull(value);
        // Stage both components before changing the caller's destination.
        TritNumber[] staged = new TritNumber[2];
        component.Encode(value.Real, staged.AsSpan(0, 1));
        component.Encode(value.Imaginary, staged.AsSpan(1, 1));
        staged.AsSpan().CopyTo(elementWords);
    }

    /// <summary>
    /// Validate scalar register words and translate both to their protected storage
    /// representation.
    /// </summary>
    internal (TritNumber Real, TritNumber Imaginary) EncodeStorageWordsFromScalars(
        TritNumber real, TritNumber imaginary) =>
        (component.EncodeStorageWordFromScalar(real), component.EncodeStorageWordFromScalar(imaginary));

    /// <summary>
    /// Translate both protected component words to canonical scalar register words.
    /// </summary>
    internal (TritNumber Real, TritNumber Imaginary) DecodeScalarWordsFromStorage(
        TritNumber real, TritNumber imaginary) =>
        (component.DecodeScalarWordFromStorage(real), component.DecodeScalarWordFromStorage(imaginary));

    /// <summary>
    /// Validate one stored component using the corresponding float codec.
    /// </summary>
    internal void ValidateStorageComponent(TritNumber word) => _ = component.Decode([word]);

    /// <summary>
    /// Require the exact paired-word element size.
    /// </summary>
    private void ValidateWidth(int width)
    {
        if (width != StorageWordCount)
            throw new ArgumentException("A protected complex element requires two words.");
    }
}
