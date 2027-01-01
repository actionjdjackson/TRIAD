namespace Triad.Text;

/// <summary>Encoding-neutral descriptor and immutable sequence of 27-trit word values.
/// Counts and encoding-specific canonicality are checked by the codec.</summary>
public sealed class PackedTernaryText
{
    private readonly long[] words;
    /// <summary>
    /// Identifier selecting the payload's encoding.
    /// </summary>
    public int EncodingId { get; }
    /// <summary>
    /// Number of decoded Unicode scalars.
    /// </summary>
    public int ScalarCount { get; }
    /// <summary>
    /// Number of occupied code units, excluding unused padding.
    /// </summary>
    public int CodeUnitCount { get; }
    /// <summary>
    /// Read-only view of the owned packed payload words.
    /// </summary>
    public ReadOnlySpan<long> Words => words;
    /// <summary>
    /// Validate basic descriptor bounds and copy the payload into immutable storage; the
    /// codec separately checks counts and sequence canonicality.
    /// </summary>
    /// <param name="encodingId">Identifier selecting the payload encoding.</param>
    /// <param name="scalarCount">Number of Unicode scalars declared by the caller.</param>
    /// <param name="codeUnitCount">Number of occupied code units.</param>
    /// <param name="words">Payload words copied into private storage.</param>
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
