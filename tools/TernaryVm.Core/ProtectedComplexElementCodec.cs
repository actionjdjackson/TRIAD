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
    /// <param name="tag">Positive protected complex element tag.</param>
    /// <param name="componentTag">Positive protected scalar float tag for both components.</param>
    private ProtectedComplexElementCodec(int tag, int componentTag)
    {
        ProtectedTag = tag;
        component = ProtectedFloatElementCodec.ForSignedTag(componentTag);
    }

    /// <summary>
    /// Positive registered complex element-type tag.
    /// </summary>
    public int ProtectedTag { get; }
    /// <summary>
    /// Two storage words per complex element, real then imaginary.
    /// </summary>
    public int StorageWordCount => 2;
    /// <summary>
    /// Shared scalar format of both real and imaginary components.
    /// </summary>
    public TernaryFloatFormat Format => component.Format;
    /// <summary>
    /// Recognize a registered positive complex element tag.
    /// </summary>
    /// <param name="tag">Candidate positive element tag.</param>
    /// <returns>True only for one of the two registered complex tags.</returns>
    internal static bool IsAbsoluteTag(long tag) =>
        tag is RangeFormatProtectedTag or PrecisionFormatProtectedTag;

    /// <summary>
    /// Resolve the complex codec from a growable or fixed-capacity signed tag.
    /// </summary>
    /// <param name="signedTag">Signed complex element tag, either growable or bounded.</param>
    /// <returns>Matching shared complex element codec.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Tag is not supported.</exception>
    public static ProtectedComplexElementCodec ForSignedTag(long signedTag)
    {
        if (signedTag == RangeFormatProtectedTag || signedTag == -RangeFormatProtectedTag) return Range;
        if (signedTag == PrecisionFormatProtectedTag || signedTag == -PrecisionFormatProtectedTag) return Precision;
        throw new ArgumentOutOfRangeException(nameof(signedTag), signedTag, "Unsupported protected complex element tag.");
    }

    /// <summary>
    /// Decode the two protected words into a complex value, restoring scalar zero encodings.
    /// </summary>
    /// <param name="elementWords">Exactly two protected words in real then imaginary order.</param>
    /// <returns>Typed complex value with zero sentinels restored to canonical zeros.</returns>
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
    /// <param name="value">Complex value whose components match this codec's format.</param>
    /// <param name="elementWords">Exactly two destination words; both are staged before either is written.</param>
    /// <exception cref="ArgumentException">Span width or component format is invalid.</exception>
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
    /// <param name="real">Canonical real scalar register word.</param>
    /// <param name="imaginary">Canonical imaginary scalar register word.</param>
    /// <returns>Both validated protected storage words in real, imaginary order.</returns>
    internal (TritNumber Real, TritNumber Imaginary) EncodeStorageWordsFromScalars(
        TritNumber real, TritNumber imaginary) =>
        (component.EncodeStorageWordFromScalar(real), component.EncodeStorageWordFromScalar(imaginary));

    /// <summary>
    /// Translate both protected component words to canonical scalar register words.
    /// </summary>
    /// <param name="real">Protected real storage word.</param>
    /// <param name="imaginary">Protected imaginary storage word.</param>
    /// <returns>Pair of canonical Float27 scalar register words.</returns>
    internal (TritNumber Real, TritNumber Imaginary) DecodeScalarWordsFromStorage(
        TritNumber real, TritNumber imaginary) =>
        (component.DecodeScalarWordFromStorage(real), component.DecodeScalarWordFromStorage(imaginary));

    /// <summary>
    /// Validate one stored component using the corresponding float codec.
    /// </summary>
    /// <param name="word">One protected component storage word, including the allowed zero sentinel.</param>
    internal void ValidateStorageComponent(TritNumber word) => _ = component.Decode([word]);

    /// <summary>
    /// Require the exact paired-word element size.
    /// </summary>
    /// <param name="width">Supplied element word count.</param>
    /// <exception cref="ArgumentException">Count does not equal two.</exception>
    private void ValidateWidth(int width)
    {
        if (width != StorageWordCount)
            throw new ArgumentException("A protected complex element requires two words.");
    }
}
