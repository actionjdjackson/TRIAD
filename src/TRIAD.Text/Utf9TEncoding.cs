using System.Buffers;
using System.Text;

namespace Triad.Text;

public sealed class Utf9TEncoding : ITernaryTextEncoding
{
    public const int Id = 1; // library-local experimental ID, not a VM tag
    public int EncodingId => Id;
    public string Name => "UTF-9T v0.1";
    public static Utf9TEncoding Instance { get; } = new();

    public static int EncodeScalar(int scalar, Span<Utf9TCodeUnit> destination)
    {
        UnicodeScalar.RequireValid(scalar);
        int radix = Utf9TCodeUnit.PayloadRadix;
        int count = scalar < radix ? 1 : 2;
        if (destination.Length < count) throw new ArgumentException("Destination too short.", nameof(destination));
        if (count == 1) destination[0] = Utf9TCodeUnit.Create(Utf9TControl.Single, scalar);
        else
        {
            destination[0] = Utf9TCodeUnit.Create(Utf9TControl.Start, scalar / radix);
            destination[1] = Utf9TCodeUnit.Create(Utf9TControl.Continuation, scalar % radix);
        }
        return count;
    }

    public static int DecodeScalar(ReadOnlySpan<Utf9TCodeUnit> units, out int consumed)
    {
        consumed = 0;
        if (units.IsEmpty) throw new FormatException("Missing code unit.");
        var first = units[0];
        int scalar, count;
        switch (first.Control)
        {
            case Utf9TControl.Single: scalar = first.Payload; count = 1; break;
            case Utf9TControl.Start:
                if (units.Length < 2 || units[1].Control != Utf9TControl.Continuation)
                    throw new FormatException("Expected continuation unit.");
                scalar = first.Payload * Utf9TCodeUnit.PayloadRadix + units[1].Payload;
                if (scalar < Utf9TCodeUnit.PayloadRadix) throw new FormatException("Overlong encoding.");
                count = 2; break;
            default: throw new FormatException("Unexpected continuation unit.");
        }
        if (!UnicodeScalar.IsValid(scalar)) throw new FormatException("Invalid Unicode scalar.");
        consumed = count;
        return scalar;
    }

    public PackedTernaryText Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = new List<long>();
        Span<Utf9TCodeUnit> scalarUnits = stackalloc Utf9TCodeUnit[2];
        Span<Utf9TCodeUnit> word = stackalloc Utf9TCodeUnit[3];
        int scalars = 0, units = 0, occupied = 0;
        ReadOnlySpan<char> remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out Rune rune, out int consumed) != OperationStatus.Done)
                throw new FormatException("Input contains an unpaired UTF-16 surrogate.");
            int count = EncodeScalar(rune.Value, scalarUnits);
            scalars = checked(scalars + 1);
            units = checked(units + count);
            for (int i = 0; i < count; i++)
            {
                word[occupied++] = scalarUnits[i];
                if (occupied == 3) { words.Add(Utf9TWord.Pack(word).Value); occupied = 0; }
            }
            remaining = remaining[consumed..];
        }
        if (occupied != 0) words.Add(Utf9TWord.Pack(word[..occupied]).Value);
        return new(Id, scalars, units, words.ToArray());
    }

    public string Decode(PackedTernaryText text)
    {
        var builder = new StringBuilder();
        Scan(text, scalar => builder.Append(char.ConvertFromUtf32(scalar)));
        return builder.ToString();
    }
    public void Validate(PackedTernaryText text) => Scan(text, null);

    // Strict public entry point: validates the entire descriptor before indexing.
    // A future immutable validated view can skip repeated validation.
    public int GetScalar(PackedTernaryText text, int scalarIndex)
    {
        Validate(text);
        if ((uint)scalarIndex >= (uint)text.ScalarCount) throw new ArgumentOutOfRangeException(nameof(scalarIndex));
        int remaining = scalarIndex;
        for (int w = 0; w < text.Words.Length; w++)
        {
            var word = new Utf9TWord(text.Words[w]);
            int occupied = Math.Min(3, text.CodeUnitCount - 3 * w);
            int starts = word.CountScalarStarts(occupied);
            if (remaining >= starts) { remaining -= starts; continue; }
            for (int lane = 0; lane < occupied; lane++)
                if (word.GetUnit(lane).Control != Utf9TControl.Continuation && remaining-- == 0)
                    return ReadScalar(text, 3 * w + lane, out _);
        }
        throw new InvalidOperationException("Validated scalar index not found.");
    }

    private static Utf9TCodeUnit UnitAt(PackedTernaryText text, int index) => new Utf9TWord(text.Words[index / 3]).GetUnit(index % 3);
    private static int ReadScalar(PackedTernaryText text, int index, out int consumed)
    {
        Span<Utf9TCodeUnit> units = stackalloc Utf9TCodeUnit[2];
        units[0] = UnitAt(text, index);
        int count = 1;
        if (units[0].Control == Utf9TControl.Start && index + 1 < text.CodeUnitCount)
        { units[1] = UnitAt(text, index + 1); count = 2; }
        return DecodeScalar(units[..count], out consumed);
    }
    private static void Scan(PackedTernaryText text, Action<int>? emit)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.EncodingId != Id) throw new FormatException("Wrong encoding ID.");
        int units = text.CodeUnitCount;
        if (text.Words.Length != units / 3 + (units % 3 == 0 ? 0 : 1)) throw new FormatException("Wrong payload word count.");
        if (text.ScalarCount > units || (long)text.ScalarCount * 2 < units) throw new FormatException("Inconsistent scalar count.");
        if (units % 3 != 0)
        {
            var last = new Utf9TWord(text.Words[^1]);
            for (int lane = units % 3; lane < 3; lane++)
                if (last.GetUnit(lane).Value != 0) throw new FormatException("Nonzero padding.");
        }
        int count = 0;
        for (int i = 0; i < units;)
        {
            int scalar = ReadScalar(text, i, out int consumed);
            i += consumed; count++;
            emit?.Invoke(scalar);
        }
        if (count != text.ScalarCount) throw new FormatException("Wrong scalar count.");
    }
}
