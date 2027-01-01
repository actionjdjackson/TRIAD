namespace Triad.Text;

/// <summary>
/// Separates immutable packed-text storage from encoding-specific Unicode scalar conversion,
/// validation and indexing.
/// </summary>
public interface ITernaryTextEncoding
{
    /// <summary>
    /// Stable encoding identifier stored in text descriptors.
    /// </summary>
    int EncodingId { get; }
    /// <summary>
    /// Human-readable name of the encoding.
    /// </summary>
    string Name { get; }
    /// <summary>
    /// Encode strict host text into the implementation's packed descriptor.
    /// </summary>
    /// <param name="text">Host Unicode text to encode.</param>
    /// <returns>Packed ternary text descriptor and payload.</returns>
    PackedTernaryText Encode(string text);
    /// <summary>
    /// Validate and decode the descriptor to host Unicode text without normalization.
    /// </summary>
    /// <param name="text">Packed text in this encoding.</param>
    /// <returns>Decoded host Unicode text.</returns>
    string Decode(PackedTernaryText text);
    /// <summary>
    /// Verify the descriptor and canonical sequence under this encoding.
    /// </summary>
    /// <param name="text">Packed text descriptor and payload to validate.</param>
    void Validate(PackedTernaryText text);
    /// <summary>
    /// Return the scalar at a zero-based scalar index rather than a code-unit or grapheme
    /// offset.
    /// </summary>
    /// <param name="text">Packed text in this encoding.</param>
    /// <param name="scalarIndex">Zero-based Unicode scalar index, not a code-unit or word index.</param>
    /// <returns>Unicode scalar value at that position.</returns>
    int GetScalar(PackedTernaryText text, int scalarIndex);
}
