namespace Triad.Text;

public interface ITernaryTextEncoding
{
    int EncodingId { get; }
    string Name { get; }
    PackedTernaryText Encode(string text);
    string Decode(PackedTernaryText text);
    void Validate(PackedTernaryText text);
    int GetScalar(PackedTernaryText text, int scalarIndex);
}
