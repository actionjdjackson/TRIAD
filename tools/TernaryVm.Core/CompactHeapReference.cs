namespace Triad.TernaryVm;

/// <summary>Experimental one-word representation of a heap handle. Encoding
/// validity is not allocation provenance; validate decoded handles with the heap.</summary>
public static class CompactHeapReference
{
    public const int AddressTrits = 8;
    public const int GenerationTrits = 19;
    public const int WordTrits = AddressTrits + GenerationTrits;
    public const int AddressRadix = 6561;
    public const long GenerationRadix = 1162261467L;
    public const long MaximumGeneration = GenerationRadix - 1;
    public const int AddressCount = TernaryVmMachine.RamWordCount;

    private static long Center(long value, long radix) =>
        value > (radix - 1) / 2 ? value - radix : value;

    private static long Unsigned(long centered, long radix) =>
        centered < 0 ? centered + radix : centered;

    private static void ValidateHandle(HeapHandle handle)
    {
        if (handle == default) return;
        if (handle.Address < 0 || handle.Address >= AddressCount)
            throw new ArgumentOutOfRangeException(nameof(handle), "Address is outside VM RAM.");
        if (handle.Generation <= 0 || handle.Generation > MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(handle), "Generation is outside the compact range.");
    }

    private static void ValidateWord(TritNumber word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Width != WordTrits)
            throw new ArgumentException("Compact references require exactly 27 trits.", nameof(word));
    }

    private static HeapHandle DecodeFields(long address, long generation)
    {
        if (address == 0 && generation == 0) return default;
        if (address < 0 || address >= AddressCount || generation <= 0 || generation > MaximumGeneration)
            throw new FormatException("Reserved or invalid compact reference pattern.");
        return new HeapHandle((int)address, generation);
    }

    /// <summary>Arithmetic reference implementation using centered field residues.</summary>
    public static TritNumber PackArithmetic(HeapHandle handle)
    {
        ValidateHandle(handle);
        long value = Center(handle.Generation, GenerationRadix) * AddressRadix +
            Center(handle.Address, AddressRadix);
        return TernaryVmInteger.FromInt64(value);
    }

    public static HeapHandle UnpackArithmetic(TritNumber word)
    {
        ValidateWord(word);
        long value = TernaryVmInteger.ToInt64(word);
        long address = value % AddressRadix;
        if (address > (AddressRadix - 1) / 2) address -= AddressRadix;
        else if (address < -(AddressRadix - 1) / 2) address += AddressRadix;
        long generation = (value - address) / AddressRadix;
        return DecodeFields(Unsigned(address, AddressRadix), Unsigned(generation, GenerationRadix));
    }

    /// <summary>Encode fields separately, without constructing a whole-word integer.</summary>
    public static TritNumber PackFields(HeapHandle handle)
    {
        ValidateHandle(handle);
        Span<char> digits = stackalloc char[WordTrits];
        WriteField(digits[..GenerationTrits], handle.Generation);
        WriteField(digits[GenerationTrits..], handle.Address);
        return TritNumber.Parse(new string(digits));
    }

    // Unsigned base-three to balanced digits modulo 3^width. Discard the
    // final carry intentionally: it is exactly the centered-residue mapping.
    private static void WriteField(Span<char> digits, long value)
    {
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            long remainder = value % 3;
            value /= 3;
            if (remainder == 2) { digits[i] = '-'; value++; }
            else digits[i] = remainder == 0 ? '0' : '+';
        }
    }

    /// <summary>Decode independent trit fields without converting the full word.</summary>
    public static HeapHandle UnpackFields(TritNumber word)
    {
        ValidateWord(word);
        return DecodeFields(Unsigned(ReadField(word, 0, AddressTrits), AddressRadix),
            Unsigned(ReadField(word, AddressTrits, GenerationTrits), GenerationRadix));
    }

    private static long ReadField(TritNumber word, int start, int width)
    {
        long value = 0;
        for (int i = start + width - 1; i >= start; i--)
            value = value * 3 + word.GetDigit(i);
        return value;
    }

    /// <summary>Advance a compact generation counter without wrapping. Zero
    /// denotes the initial counter, not a live allocation. No allocator mutation.</summary>
    public static long NextGeneration(long current)
    {
        if (current < 0 || current > MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(current));
        if (current == MaximumGeneration)
            throw new InvalidOperationException("Compact reference generation exhausted.");
        return current + 1;
    }
}
