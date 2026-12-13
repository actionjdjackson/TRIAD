using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Three immutable 27-trit words in increasing metadata address order.</summary>
public readonly record struct PackedHeapDescriptor(TritNumber Word0, TritNumber Word1, TritNumber Word2);

/// <summary>Phase 4A.2 descriptor format. Validity does not establish allocation provenance.
/// No guest RAM or allocator state is changed by this codec.</summary>
public static class PackedHeapDescriptorCodec
{
    public const int WordWidth = 27;
    public const int WordsPerDescriptor = 3;
    public const long ReferenceRadix = 59049;
    public const long GenerationRadix = 7625597484987L;
    private static readonly TritNumber Zero = TritNumber.FromLeastSignificantFirst(new sbyte[WordWidth]);

    private static long Radix(int width)
    {
        long result = 1;
        for (int i = 0; i < width; i++) result *= 3;
        return result;
    }

    // Convert each unsigned limb independently. The discarded carry implements
    // centered residue encoding; it must never propagate into the next field.
    private static TritNumber Field(long value, int width, PackedHeapAluCounters? c = null)
    {
        if (value < 0 || value >= Radix(width)) throw new ArgumentOutOfRangeException(nameof(value));
        Span<sbyte> digits = stackalloc sbyte[width];
        for (int i = 0; i < width; i++)
        {
            long remainder = value % 3;
            value /= 3;
            if (remainder == 2) { digits[i] = -1; value++; }
            else digits[i] = (sbyte)remainder;
        }
        var result = TritNumber.FromLeastSignificantFirst(digits);
        if (c is not null) { c.LimbEncodes++; c.EncodedTrits += width; }
        return result;
    }

    private static TritNumber Put(TritNumber word, long value, int start, int width, PackedHeapAluCounters? c = null) =>
        Insert(word, Field(value, width, c), start, width, c);

    private static TritNumber Insert(TritNumber word, TritNumber field, int start, int width, PackedHeapAluCounters? c)
    {
        var result = TritFieldAlu.Insert(word, field, start, width);
        if (c is not null) { c.FieldInsertions++; c.InsertedTrits += width; }
        return result;
    }

    private static long Signed(TritNumber word, int start, int width, PackedHeapAluCounters? c = null)
    {
        var field = TritFieldAlu.Extract(word, start, width);
        if (c is not null) { c.FieldExtractions++; c.ExtractedTrits += width; }
        return TernaryVmInteger.ToInt64(field);
    }

    private static long Read(TritNumber word, int start, int width, PackedHeapAluCounters? c = null)
    {
        long centered = Signed(word, start, width, c);
        if (c is not null) { c.LimbDecodes++; c.DecodedTrits += width; }
        return centered < 0 ? centered + Radix(width) : centered;
    }

    private static bool Valid(HeapBlockSnapshot b, PackedHeapAluCounters? c)
    {
        if (c is not null) c.DescriptorValidations++;
        return
        b.Address >= 0 && b.Address < TernaryVmMachine.RamWordCount &&
        b.Words > 0 && b.Words <= TernaryVmMachine.RamWordCount - b.Address &&
        (b.State switch
        {
            HeapBlockState.Free => b.References == 0 && b.Generation == 0,
            HeapBlockState.Managed => b.References > 0 && b.Generation > 0,
            HeapBlockState.Pinned => b.References == 0 && b.Generation > 0,
            _ => false
        });
    }

    private static void Validate(HeapBlockSnapshot b, PackedHeapAluCounters? c = null)
    {
        if (!Valid(b, c)) throw new ArgumentException("Invalid block descriptor.", nameof(b));
    }

    public static PackedHeapDescriptor Pack(HeapBlockSnapshot block) => Pack(block, null);
    internal static PackedHeapDescriptor Pack(HeapBlockSnapshot block, PackedHeapAluCounters? c)
    {
        if (c is not null) c.DescriptorEncodes++;
        Validate(block, c);
        var w0 = Put(Zero, block.Address, 0, 8, c);
        w0 = Put(w0, block.Words, 8, 8, c);
        w0 = Insert(w0, TritNumber.FromLeastSignificantFirst(new sbyte[] { (sbyte)block.State }), 16, 1, c);
        w0 = Put(w0, block.References % ReferenceRadix, 17, 10, c);
        var w1 = Field(block.Generation % GenerationRadix, 27, c);
        var w2 = Put(Zero, block.Generation / GenerationRadix, 0, 13, c);
        w2 = Put(w2, block.References / ReferenceRadix, 13, 10, c);
        return new(w0, w1, w2);
    }

    private static void ValidateWord(TritNumber word, PackedHeapAluCounters? c)
    {
        if (c is not null) c.WordValidations++;
        if (word is null || word.Width != WordWidth)
            throw new FormatException("Metadata requires exactly three non-null 27-trit words.");
    }

    public static HeapBlockSnapshot Unpack(PackedHeapDescriptor packed) => Unpack(packed, null);
    internal static HeapBlockSnapshot Unpack(PackedHeapDescriptor packed, PackedHeapAluCounters? c)
    {
        if (c is not null) c.DescriptorDecodes++;
        ValidateWord(packed.Word0, c); ValidateWord(packed.Word1, c); ValidateWord(packed.Word2, c);
        if (Signed(packed.Word2, 23, 4, c) != 0) throw new FormatException("Nonzero reserved metadata trits.");
        long refs = Read(packed.Word0, 17, 10, c) + ReferenceRadix * Read(packed.Word2, 13, 10, c);
        // All 40-trit unsigned patterns fit UInt64, but not Int64.
        ulong generation = (ulong)Read(packed.Word1, 0, 27, c) +
            (ulong)GenerationRadix * (ulong)Read(packed.Word2, 0, 13, c);
        if (refs > int.MaxValue || generation > (ulong)long.MaxValue)
            throw new FormatException("Metadata counter exceeds its semantic range.");
        var block = new HeapBlockSnapshot((int)Read(packed.Word0, 0, 8, c),
            (int)Read(packed.Word0, 8, 8, c), (HeapBlockState)Signed(packed.Word0, 16, 1, c),
            (int)refs, (long)generation);
        if (!Valid(block, c)) throw new FormatException("Noncanonical block descriptor.");
        return block;
    }

    // Validate the input as well as the complete candidate. Never repair a
    // malformed descriptor implicitly. Compound state changes use Pack instead.
    public static PackedHeapDescriptor WithAddress(PackedHeapDescriptor packed, int address)
    {
        Validate(Unpack(packed) with { Address = address });
        return packed with { Word0 = Put(packed.Word0, address, 0, 8) };
    }

    public static PackedHeapDescriptor WithLength(PackedHeapDescriptor packed, int words)
    {
        Validate(Unpack(packed) with { Words = words });
        return packed with { Word0 = Put(packed.Word0, words, 8, 8) };
    }

    public static PackedHeapDescriptor WithReferences(PackedHeapDescriptor packed, int references) => WithReferences(packed, references, null);
    internal static PackedHeapDescriptor WithReferences(PackedHeapDescriptor packed, int references, PackedHeapAluCounters? c)
    {
        Validate(Unpack(packed, c) with { References = references }, c);
        return packed with { Word0 = Put(packed.Word0, references % ReferenceRadix, 17, 10, c),
            Word2 = Put(packed.Word2, references / ReferenceRadix, 13, 10, c) };
    }

    public static PackedHeapDescriptor WithGeneration(PackedHeapDescriptor packed, long generation)
    {
        Validate(Unpack(packed) with { Generation = generation });
        return packed with { Word1 = Field(generation % GenerationRadix, 27),
            Word2 = Put(packed.Word2, generation / GenerationRadix, 0, 13) };
    }

    public static PackedHeapDescriptor IncrementReferences(PackedHeapDescriptor packed) => IncrementReferences(packed, null);
    internal static PackedHeapDescriptor IncrementReferences(PackedHeapDescriptor packed, PackedHeapAluCounters? c)
    {
        var block = Unpack(packed, c);
        if (block.State != HeapBlockState.Managed) throw new InvalidOperationException("Managed block required.");
        int references = checked(block.References + 1);
        if (c is not null) c.ReferenceArithmetic++;
        return WithReferences(packed, references, c);
    }

    public static long NextGeneration(long current)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(current);
        return checked(current + 1);
    }
}
