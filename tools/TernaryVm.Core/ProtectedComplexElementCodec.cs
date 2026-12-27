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

    private ProtectedComplexElementCodec(int tag, int componentTag)
    {
        ProtectedTag = tag;
        component = ProtectedFloatElementCodec.ForSignedTag(componentTag);
    }

    public int ProtectedTag { get; }
    public int StorageWordCount => 2;
    public TernaryFloatFormat Format => component.Format;
    internal static bool IsAbsoluteTag(long tag) =>
        tag is RangeFormatProtectedTag or PrecisionFormatProtectedTag;

    public static ProtectedComplexElementCodec ForSignedTag(long signedTag)
    {
        if (signedTag == RangeFormatProtectedTag || signedTag == -RangeFormatProtectedTag) return Range;
        if (signedTag == PrecisionFormatProtectedTag || signedTag == -PrecisionFormatProtectedTag) return Precision;
        throw new ArgumentOutOfRangeException(nameof(signedTag), signedTag, "Unsupported protected complex element tag.");
    }

    public TernaryComplexValue Decode(ReadOnlySpan<TritNumber> elementWords)
    {
        ValidateWidth(elementWords.Length);
        var real = component.Decode(elementWords[..1]);
        var imaginary = component.Decode(elementWords[1..]);
        return new(real, imaginary);
    }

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

    internal (TritNumber Real, TritNumber Imaginary) EncodeStorageWordsFromScalars(
        TritNumber real, TritNumber imaginary) =>
        (component.EncodeStorageWordFromScalar(real), component.EncodeStorageWordFromScalar(imaginary));

    internal (TritNumber Real, TritNumber Imaginary) DecodeScalarWordsFromStorage(
        TritNumber real, TritNumber imaginary) =>
        (component.DecodeScalarWordFromStorage(real), component.DecodeScalarWordFromStorage(imaginary));

    internal void ValidateStorageComponent(TritNumber word) => _ = component.Decode([word]);

    private void ValidateWidth(int width)
    {
        if (width != StorageWordCount)
            throw new ArgumentException("A protected complex element requires two words.");
    }
}
