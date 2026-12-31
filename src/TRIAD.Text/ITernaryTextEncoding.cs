namespace Triad.Text;

/// <summary>
/// Separates immutable packed-text storage from encoding-specific Unicode scalar conversion,
/// validation and indexing.
/// </summary>
public interface ITernaryTextEncoding
{
    int EncodingId { get; }
    string Name { get; }
    /// <summary>
    /// Encode strict host text into the implementation's packed descriptor.
    /// </summary>
    PackedTernaryText Encode(string text);
    /// <summary>
    /// Validate and decode the descriptor to host Unicode text without normalization.
    /// </summary>
    string Decode(PackedTernaryText text);
    /// <summary>
    /// Verify the descriptor and canonical sequence under this encoding.
    /// </summary>
    void Validate(PackedTernaryText text);
    /// <summary>
    /// Return the scalar at a zero-based scalar index rather than a code-unit or grapheme
    /// offset.
    /// </summary>
    int GetScalar(PackedTernaryText text, int scalarIndex);
}
