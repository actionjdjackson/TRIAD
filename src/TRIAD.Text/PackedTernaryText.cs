namespace Triad.Text;

/// <summary>Encoding-neutral descriptor and immutable sequence of 27-trit word values.
/// Counts and encoding-specific canonicality are checked by the codec.</summary>
public sealed class PackedTernaryText
{
    private readonly long[] words;
    public int EncodingId { get; }
    public int ScalarCount { get; }
    public int CodeUnitCount { get; }
    public ReadOnlySpan<long> Words => words;
    /// <summary>
    /// Validate basic descriptor bounds and copy the payload into immutable storage; the
    /// codec separately checks counts and sequence canonicality.
    /// </summary>
    public PackedTernaryText(int encodingId, int scalarCount, int codeUnitCount, ReadOnlySpan<long> words)
    {
        if (encodingId <= 0) throw new ArgumentOutOfRangeException(nameof(encodingId));
        ArgumentOutOfRangeException.ThrowIfNegative(scalarCount);
        ArgumentOutOfRangeException.ThrowIfNegative(codeUnitCount);
        foreach (long word in words)
            if (word is < -Utf9TWord.Maximum or > Utf9TWord.Maximum) throw new ArgumentOutOfRangeException(nameof(words));
        EncodingId = encodingId; ScalarCount = scalarCount; CodeUnitCount = codeUnitCount;
        this.words = words.ToArray();
    }
}
