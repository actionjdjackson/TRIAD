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

    /// <summary>
    /// Convert an unsigned field to a centered residue within its balanced radix.
    /// </summary>
    /// <param name="value">Unsigned field value.</param>
    /// <param name="radix">Odd field radix.</param>
    /// <returns>Centered signed residue.</returns>
    private static long Center(long value, long radix) =>
        value > (radix - 1) / 2 ? value - radix : value;

    /// <summary>
    /// Restore an unsigned field from its centered representation.
    /// </summary>
    /// <param name="centered">Centered signed residue.</param>
    /// <param name="radix">Field radix.</param>
    /// <returns>Corresponding unsigned value.</returns>
    private static long Unsigned(long centered, long radix) =>
        centered < 0 ? centered + radix : centered;

    /// <summary>
    /// Validate the compact address and generation ranges, allowing the canonical null
    /// handle.
    /// </summary>
    /// <param name="handle">Candidate legacy compact reference, including null.</param>
    /// <exception cref="ArgumentOutOfRangeException">Non-null address or generation lies outside its permitted range.</exception>
    private static void ValidateHandle(HeapHandle handle)
    {
        if (handle == default) return;
        if (handle.Address < 0 || handle.Address >= AddressCount)
            throw new ArgumentOutOfRangeException(nameof(handle), "Address is outside VM RAM.");
        if (handle.Generation <= 0 || handle.Generation > MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(handle), "Generation is outside the compact range.");
    }

    /// <summary>
    /// Require an actual 27-trit word before decoding a compact reference.
    /// </summary>
    /// <param name="word">Candidate encoded reference word.</param>
    /// <exception cref="ArgumentNullException">Word is null.</exception>
    /// <exception cref="ArgumentException">Word is not 27 trits.</exception>
    private static void ValidateWord(TritNumber word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Width != WordTrits)
            throw new ArgumentException("Compact references require exactly 27 trits.", nameof(word));
    }

    /// <summary>
    /// Construct a handle from decoded unsigned fields, rejecting reserved non-null
    /// generation-zero patterns.
    /// </summary>
    /// <param name="address">Decoded unsigned address field.</param>
    /// <param name="generation">Decoded unsigned generation field.</param>
    /// <returns>Canonical null or range-checked legacy heap handle.</returns>
    /// <exception cref="FormatException">Decoded pattern is reserved or out of range.</exception>
    private static HeapHandle DecodeFields(long address, long generation)
    {
        if (address == 0 && generation == 0) return default;
        if (address < 0 || address >= AddressCount || generation <= 0 || generation > MaximumGeneration)
            throw new FormatException("Reserved or invalid compact reference pattern.");
        return new HeapHandle((int)address, generation);
    }

    /// <summary>Arithmetic reference implementation using centered field residues.</summary>
    /// <param name="handle">Legacy heap handle with valid compact fields or canonical null.</param>
    /// <returns>Single 27-trit packed reference word.</returns>
    public static TritNumber PackArithmetic(HeapHandle handle)
    {
        ValidateHandle(handle);
        long value = Center(handle.Generation, GenerationRadix) * AddressRadix +
            Center(handle.Address, AddressRadix);
        return TernaryVmInteger.FromInt64(value);
    }

    /// <summary>
    /// Split the packed word into centered address and generation residues, restore their
    /// unsigned values and validate the encoding.
    /// </summary>
    /// <param name="word">Non-null 27-trit packed reference word.</param>
    /// <returns>Decoded reference fields, not proof of a live allocation.</returns>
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

    /// <summary>Construct exact-width centered fields and route them through
    /// the shared ALU. No whole-word arithmetic or string conversion.</summary>
    /// <param name="handle">Legacy heap handle with valid compact fields or canonical null.</param>
    /// <returns>27-trit word containing independently packed centered fields.</returns>
    public static TritNumber PackFields(HeapHandle handle)
    {
        ValidateHandle(handle);
        var address = WriteField(handle.Address, AddressTrits);
        var generation = WriteField(handle.Generation, GenerationTrits);
        return TritFieldAlu.Pack(address, generation);
    }

    // Unsigned host scalar to balanced digits modulo 3^width. Discard the
    // final carry intentionally: it is exactly the centered-residue mapping.
    // This conversion is separate from the digit-routing ALU operation.
    /// <summary>
    /// Convert an unsigned scalar to exact-width balanced digits modulo the field radix; final
    /// carry is discarded intentionally.
    /// </summary>
    /// <param name="value">Unsigned field value.</param>
    /// <param name="width">Target field width in trits.</param>
    /// <returns>Centered residue as a digit word.</returns>
    private static TritNumber WriteField(long value, int width)
    {
        Span<sbyte> digits = stackalloc sbyte[width];
        for (int i = 0; i < width; i++)
        {
            long remainder = value % 3;
            value /= 3;
            if (remainder == 2) { digits[i] = -1; value++; }
            else digits[i] = (sbyte)remainder;
        }
        return TritNumber.FromLeastSignificantFirst(digits);
    }

    /// <summary>Route independent trit fields through the shared ALU, then
    /// interpret their centered values as unsigned host scalars.</summary>
    /// <param name="word">27-trit compact reference word.</param>
    /// <returns>Range-checked decoded handle, with liveness still to be checked by the heap.</returns>
    public static HeapHandle UnpackFields(TritNumber word)
    {
        ValidateWord(word);
        var (address, generation) = TritFieldAlu.Unpack(word, AddressTrits);
        return DecodeFields(Unsigned(TernaryVmInteger.ToInt64(address), AddressRadix),
            Unsigned(TernaryVmInteger.ToInt64(generation), GenerationRadix));
    }

    /// <summary>Advance a compact generation counter without wrapping. Zero
    /// denotes the initial counter, not a live allocation. No allocator mutation.</summary>
    /// <param name="current">Current unsigned generation counter, including initial zero.</param>
    /// <returns>Next positive generation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Current counter is outside its range.</exception>
    /// <exception cref="InvalidOperationException">Generation is exhausted.</exception>
    public static long NextGeneration(long current)
    {
        if (current < 0 || current > MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(current));
        if (current == MaximumGeneration)
            throw new InvalidOperationException("Compact reference generation exhausted.");
        return current + 1;
    }
}
