using Triad.TernaryAlu;

namespace Triad.TernaryAlu.PackedResearch;

/// <summary>
/// Defines interchangeable host payload encodings for fixed-width balanced trit vectors in
/// the representation experiment.
/// </summary>
public interface IRepresentationCodec
{
    string Name { get; }
    /// <summary>
    /// Return the payload byte count for a supported logical trit width.
    /// </summary>
    int StorageBytes(int width);
    /// <summary>
    /// Encode a fixed-width balanced vector to the chosen representation.
    /// </summary>
    byte[] Encode(TritNumber value);
    /// <summary>
    /// Decode an exact-length payload using its separately supplied logical width.
    /// </summary>
    TritNumber Decode(ReadOnlySpan<byte> storage, int width);
}

/// <summary>
/// Reference host codec using one signed byte per trit, least significant digit first.
/// </summary>
public sealed class UnpackedByteCodec : IRepresentationCodec
{
    public string Name => "unpacked-byte-per-trit";

    /// <summary>
    /// Validate the logical width and return one byte per trit.
    /// </summary>
    public int StorageBytes(int width)
    {
        ValidateWidth(width);
        return width;
    }

    /// <summary>
    /// Store each balanced digit as its signed-byte bit pattern.
    /// </summary>
    public byte[] Encode(TritNumber value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var storage = new byte[value.Width];
        for (int i = 0; i < value.Width; i++)
            storage[i] = unchecked((byte)(sbyte)value.GetDigit(i));
        return storage;
    }

    /// <summary>
    /// Validate length and recover low-first signed digits, rejecting any code other than -1,
    /// 0 and +1.
    /// </summary>
    public TritNumber Decode(ReadOnlySpan<byte> storage, int width)
    {
        ValidateStorage(storage, width, StorageBytes(width));
        var digits = new sbyte[width];
        for (int i = 0; i < width; i++)
        {
            sbyte digit = unchecked((sbyte)storage[i]);
            if (digit is not (-1 or 0 or 1))
                throw new FormatException($"Invalid unpacked trit code 0x{storage[i]:x2} at index {i}.");
            digits[i] = digit;
        }
        return ToTritNumber(digits);
    }

    /// <summary>
    /// Enforce the public TritNumber width limits.
    /// </summary>
    internal static void ValidateWidth(int width)
    {
        if (width is < 1 or > TritNumber.MaximumWidth)
            throw new ArgumentOutOfRangeException(nameof(width), $"Width must be between 1 and {TritNumber.MaximumWidth}.");
    }

    /// <summary>
    /// Check the logical width and require an exact payload byte count.
    /// </summary>
    internal static void ValidateStorage(ReadOnlySpan<byte> storage, int width, int expectedBytes)
    {
        ValidateWidth(width);
        if (storage.Length != expectedBytes)
            throw new ArgumentException($"Expected exactly {expectedBytes} storage bytes for width {width}.", nameof(storage));
    }

    /// <summary>
    /// Validate digit values and reverse their order into the public TritNumber parser's
    /// most-significant-first notation.
    /// </summary>
    internal static TritNumber ToTritNumber(ReadOnlySpan<sbyte> leastSignificantFirst)
    {
        var mostSignificantFirst = new char[leastSignificantFirst.Length];
        for (int i = 0; i < leastSignificantFirst.Length; i++)
        {
            mostSignificantFirst[leastSignificantFirst.Length - i - 1] = leastSignificantFirst[i] switch
            {
                -1 => '-',
                0 => '0',
                1 => '+',
                _ => throw new FormatException($"Invalid trit value {leastSignificantFirst[i]} at index {i}.")
            };
        }
        return TritNumber.Parse(new string(mostSignificantFirst));
    }
}

/// <summary>
/// Experimental binary host packing of four trits per byte, with one reserved two-bit code.
/// This is storage only, not a ternary arithmetic engine.
/// </summary>
public sealed class TwoBitCodec : IRepresentationCodec
{
    public string Name => "two-bit-per-trit";

    /// <summary>
    /// Return the rounded-up byte count for four trits per byte after width validation.
    /// </summary>
    public int StorageBytes(int width)
    {
        UnpackedByteCodec.ValidateWidth(width);
        return checked((width + 3) / 4);
    }

    /// <summary>
    /// Map -1 to 10, zero to 00 and +1 to 01 in low-to-high two-bit lanes, leaving unused
    /// lanes zero.
    /// </summary>
    public byte[] Encode(TritNumber value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var storage = new byte[StorageBytes(value.Width)];
        for (int i = 0; i < value.Width; i++)
        {
            int code = value.GetDigit(i) switch
            {
                -1 => 0b10,
                0 => 0b00,
                1 => 0b01,
                _ => throw new InvalidOperationException("TritNumber contains an invalid digit.")
            };
            storage[i / 4] |= (byte)(code << ((i % 4) * 2));
        }
        return storage;
    }

    /// <summary>
    /// Validate exact payload length, reject the reserved 11 code and nonzero unused high
    /// lanes, then reconstruct the balanced vector.
    /// </summary>
    public TritNumber Decode(ReadOnlySpan<byte> storage, int width)
    {
        UnpackedByteCodec.ValidateStorage(storage, width, StorageBytes(width));
        var digits = new sbyte[width];
        for (int i = 0; i < width; i++)
        {
            int code = (storage[i / 4] >> ((i % 4) * 2)) & 0b11;
            digits[i] = code switch
            {
                0b00 => 0,
                0b01 => 1,
                0b10 => -1,
                _ => throw new FormatException($"Reserved two-bit trit code 11 at index {i}.")
            };
        }

        int usedPairsInLastByte = width % 4;
        if (usedPairsInLastByte != 0)
        {
            int usedBits = usedPairsInLastByte * 2;
            int unusedBitsMask = 0xff & ~((1 << usedBits) - 1);
            if ((storage[^1] & unusedBitsMask) != 0)
                throw new FormatException("Unused high trit pairs in the final byte must be zero.");
        }

        return UnpackedByteCodec.ToTritNumber(digits);
    }
}
