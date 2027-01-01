using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Three immutable 27-trit words in increasing metadata address order.</summary>
/// <param name="Word0">Address, length, signed state and low reference limb.</param>
/// <param name="Word1">Low generation limb, occupying the full word.</param>
/// <param name="Word2">High generation and reference limbs followed by four reserved zero trits.</param>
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

    /// <summary>
    /// Compute the radix of an unsigned field of the supplied trit width.
    /// </summary>
    /// <param name="width">Unsigned field width in trits; internal callers use widths whose radix fits Int64.</param>
    /// <returns>Three raised to the requested width.</returns>
    private static long Radix(int width)
    {
        long result = 1;
        for (int i = 0; i < width; i++) result *= 3;
        return result;
    }

    // Convert each unsigned limb independently. The discarded carry implements
    // centered residue encoding; it must never propagate into the next field.
    /// <summary>
    /// Encode an unsigned limb as an exact-width balanced-ternary centered residue, discarding
    /// the final carry.
    /// </summary>
    /// <param name="value">Unsigned value in the range zero through three to the width minus one.</param>
    /// <param name="width">Number of trits in the field.</param>
    /// <param name="c">Optional logical limb encoding counters.</param>
    /// <returns>Exact-width digit field representing the centered residue.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Value is negative or does not fit the requested unsigned radix.</exception>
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

    /// <summary>
    /// Encode an unsigned limb and insert it into the designated field of a descriptor word.
    /// </summary>
    /// <param name="word">Original descriptor word whose unrelated trits are preserved.</param>
    /// <param name="value">Unsigned limb value fitting the specified radix.</param>
    /// <param name="start">Zero-based least-significant-first field offset.</param>
    /// <param name="width">Field width in trits.</param>
    /// <param name="c">Optional logical encoding and insertion counters.</param>
    /// <returns>New word with only the designated field replaced.</returns>
    private static TritNumber Put(TritNumber word, long value, int start, int width, PackedHeapAluCounters? c = null) =>
        Insert(word, Field(value, width, c), start, width, c);

    /// <summary>
    /// Insert an encoded field through the field ALU, accounting for trits and operations
    /// when profiling.
    /// </summary>
    /// <param name="word">Original word to receive the field.</param>
    /// <param name="field">Already encoded field that fits the requested width.</param>
    /// <param name="start">Zero-based trit offset from the least significant end.</param>
    /// <param name="width">Number of trits to replace.</param>
    /// <param name="c">Optional insertion work counters.</param>
    /// <returns>New word preserving all trits outside the field.</returns>
    private static TritNumber Insert(TritNumber word, TritNumber field, int start, int width, PackedHeapAluCounters? c)
    {
        var result = TritFieldAlu.Insert(word, field, start, width);
        if (c is not null) { c.FieldInsertions++; c.InsertedTrits += width; }
        return result;
    }

    /// <summary>
    /// Extract a field and interpret it as a signed balanced-ternary value.
    /// </summary>
    /// <param name="word">Word from which to extract the field.</param>
    /// <param name="start">Zero-based least-significant-first trit offset.</param>
    /// <param name="width">Number of trits to read.</param>
    /// <param name="c">Optional extraction work counters.</param>
    /// <returns>Signed balanced-ternary field value as Int64.</returns>
    private static long Signed(TritNumber word, int start, int width, PackedHeapAluCounters? c = null)
    {
        var field = TritFieldAlu.Extract(word, start, width);
        if (c is not null) { c.FieldExtractions++; c.ExtractedTrits += width; }
        return TernaryVmInteger.ToInt64(field);
    }

    /// <summary>
    /// Decode a centered field to its unsigned residue, charging optional modeled ALU work.
    /// </summary>
    /// <param name="word">Word containing the centered field.</param>
    /// <param name="start">Zero-based trit offset from the least significant end.</param>
    /// <param name="width">Number of trits in the limb.</param>
    /// <param name="c">Optional field extraction and unsigned limb decode counters.</param>
    /// <returns>Unsigned residue in the corresponding radix.</returns>
    private static long Read(TritNumber word, int start, int width, PackedHeapAluCounters? c = null)
    {
        long centered = Signed(word, start, width, c);
        if (c is not null) { c.LimbDecodes++; c.DecodedTrits += width; }
        return centered < 0 ? centered + Radix(width) : centered;
    }

    /// <summary>
    /// Test whether the block's address, length, state, ownership count and generation form a
    /// valid descriptor.
    /// </summary>
    /// <param name="b">Candidate logical block, not necessarily from a live allocator.</param>
    /// <param name="c">Optional descriptor validation counter.</param>
    /// <returns>True if the extent fits legacy RAM and the state, references and generation are canonical; not a provenance check.</returns>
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

    /// <summary>
    /// Reject a descriptor whose semantic fields violate the format invariants.
    /// </summary>
    /// <param name="b">Candidate logical block to validate.</param>
    /// <param name="c">Optional descriptor validation counter.</param>
    /// <exception cref="ArgumentException">Extent or state-dependent ownership fields are invalid.</exception>
    private static void Validate(HeapBlockSnapshot b, PackedHeapAluCounters? c = null)
    {
        if (!Valid(b, c)) throw new ArgumentException("Invalid block descriptor.", nameof(b));
    }

    /// <summary>
    /// Encode a validated block into three metadata words without profiling.
    /// </summary>
    /// <param name="block">Logical extent with canonical state, references and generation.</param>
    /// <returns>Three immutable encoded metadata words; reserved trits are zero.</returns>
    /// <exception cref="ArgumentException">Block geometry or ownership fields violate the descriptor format.</exception>
    public static PackedHeapDescriptor Pack(HeapBlockSnapshot block) => Pack(block, null);
    /// <summary>
    /// Encode address, length, state and split reference/generation limbs while counting
    /// optional field work.
    /// </summary>
    /// <param name="block">Logical extent, including identity and ownership fields.</param>
    /// <param name="c">Optional per-operation logical ALU counters.</param>
    /// <returns>Canonical descriptor with independently centered unsigned limbs.</returns>
    /// <exception cref="ArgumentException">Block geometry or ownership fields violate the descriptor format.</exception>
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

    /// <summary>
    /// Require a non-null metadata word of exactly 27 trits.
    /// </summary>
    /// <param name="word">Candidate metadata word.</param>
    /// <param name="c">Optional word shape validation counter.</param>
    /// <exception cref="FormatException">Word is null or does not have 27 trits.</exception>
    private static void ValidateWord(TritNumber word, PackedHeapAluCounters? c)
    {
        if (c is not null) c.WordValidations++;
        if (word is null || word.Width != WordWidth)
            throw new FormatException("Metadata requires exactly three non-null 27-trit words.");
    }

    /// <summary>
    /// Decode and validate a three-word descriptor without profiling.
    /// </summary>
    /// <param name="packed">Three candidate metadata words.</param>
    /// <returns>Validated logical block snapshot without proof of allocator membership.</returns>
    /// <exception cref="FormatException">Word shape, reserved trits, semantic counter range or block state is invalid.</exception>
    public static HeapBlockSnapshot Unpack(PackedHeapDescriptor packed) => Unpack(packed, null);
    /// <summary>
    /// Decode unsigned limbs and state, rejecting overflow, reserved trits and invalid block
    /// combinations.
    /// </summary>
    /// <param name="packed">Candidate descriptor in address order.</param>
    /// <param name="c">Optional logical decode, routing and validation counters.</param>
    /// <returns>Decoded block with unsigned limbs recombined and checked against their semantic ranges.</returns>
    /// <exception cref="FormatException">Invalid shape, reserved bits, counter range or canonical fields.</exception>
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
    /// <summary>
    /// Replace only the address field after checking both the original and candidate
    /// descriptor; no memory relocation is performed.
    /// </summary>
    /// <param name="packed">Original canonical descriptor.</param>
    /// <param name="address">New legacy RAM word address.</param>
    /// <returns>New descriptor with all unrelated trits preserved.</returns>
    /// <exception cref="FormatException">Original descriptor is malformed.</exception>
    /// <exception cref="ArgumentException">New address and retained length do not form a valid extent.</exception>
    public static PackedHeapDescriptor WithAddress(PackedHeapDescriptor packed, int address)
    {
        Validate(Unpack(packed) with { Address = address });
        return packed with { Word0 = Put(packed.Word0, address, 0, 8) };
    }

    /// <summary>
    /// Change the packed length only if the original and resulting descriptors are valid.
    /// </summary>
    /// <param name="packed">Original canonical descriptor.</param>
    /// <param name="words">New positive extent length in words.</param>
    /// <returns>New descriptor with only its length field updated.</returns>
    /// <exception cref="FormatException">Original descriptor is malformed.</exception>
    /// <exception cref="ArgumentException">New length violates the extent bounds.</exception>
    public static PackedHeapDescriptor WithLength(PackedHeapDescriptor packed, int words)
    {
        Validate(Unpack(packed) with { Words = words });
        return packed with { Word0 = Put(packed.Word0, words, 8, 8) };
    }

    /// <summary>
    /// Update the packed reference count without collecting ALU counters.
    /// </summary>
    /// <param name="packed">Original canonical descriptor.</param>
    /// <param name="references">New count satisfying the current block state's ownership rule.</param>
    /// <returns>New descriptor with both reference limbs updated.</returns>
    /// <exception cref="FormatException">Original descriptor is malformed.</exception>
    /// <exception cref="ArgumentException">New reference count is not canonical for the state.</exception>
    public static PackedHeapDescriptor WithReferences(PackedHeapDescriptor packed, int references) => WithReferences(packed, references, null);
    /// <summary>
    /// Update both reference-count limbs after validating the entire resulting descriptor.
    /// </summary>
    /// <param name="packed">Original canonical descriptor.</param>
    /// <param name="references">New semantic reference count.</param>
    /// <param name="c">Optional validation, conversion and routing counters.</param>
    /// <returns>New descriptor preserving all non-reference fields.</returns>
    /// <exception cref="FormatException">Original descriptor is malformed.</exception>
    /// <exception cref="ArgumentException">New reference count is invalid for the state.</exception>
    internal static PackedHeapDescriptor WithReferences(PackedHeapDescriptor packed, int references, PackedHeapAluCounters? c)
    {
        Validate(Unpack(packed, c) with { References = references }, c);
        return packed with { Word0 = Put(packed.Word0, references % ReferenceRadix, 17, 10, c),
            Word2 = Put(packed.Word2, references / ReferenceRadix, 13, 10, c) };
    }

    /// <summary>
    /// Update the generation limbs without disturbing unrelated fields, rejecting invalid
    /// descriptors.
    /// </summary>
    /// <param name="packed">Original canonical descriptor.</param>
    /// <param name="generation">New generation, zero only for free blocks.</param>
    /// <returns>New descriptor preserving all non-generation fields.</returns>
    /// <exception cref="FormatException">Original descriptor is malformed.</exception>
    /// <exception cref="ArgumentException">New generation violates the state-dependent identity rule.</exception>
    public static PackedHeapDescriptor WithGeneration(PackedHeapDescriptor packed, long generation)
    {
        Validate(Unpack(packed) with { Generation = generation });
        return packed with { Word1 = Field(generation % GenerationRadix, 27),
            Word2 = Put(packed.Word2, generation / GenerationRadix, 0, 13) };
    }

    /// <summary>
    /// Increment the reference count of a managed descriptor with checked arithmetic.
    /// </summary>
    /// <param name="packed">Original canonical managed block descriptor.</param>
    /// <returns>New descriptor with references incremented by one.</returns>
    /// <exception cref="FormatException">Original descriptor is malformed.</exception>
    /// <exception cref="InvalidOperationException">Block is not managed.</exception>
    /// <exception cref="OverflowException">Reference count cannot be incremented within Int32.</exception>
    public static PackedHeapDescriptor IncrementReferences(PackedHeapDescriptor packed) => IncrementReferences(packed, null);
    /// <summary>
    /// Increment the validated managed count and charge the modeled arithmetic and field
    /// work.
    /// </summary>
    /// <param name="packed">Original canonical managed descriptor.</param>
    /// <param name="c">Optional logical arithmetic and codec counters.</param>
    /// <returns>New count-incremented descriptor; does not modify allocator state.</returns>
    /// <exception cref="FormatException">Original descriptor is malformed.</exception>
    /// <exception cref="InvalidOperationException">Block is not managed.</exception>
    /// <exception cref="OverflowException">Reference count cannot be incremented within Int32.</exception>
    internal static PackedHeapDescriptor IncrementReferences(PackedHeapDescriptor packed, PackedHeapAluCounters? c)
    {
        var block = Unpack(packed, c);
        if (block.State != HeapBlockState.Managed) throw new InvalidOperationException("Managed block required.");
        int references = checked(block.References + 1);
        if (c is not null) c.ReferenceArithmetic++;
        return WithReferences(packed, references, c);
    }

    /// <summary>
    /// Compute the next nonnegative generation, rejecting host integer overflow.
    /// </summary>
    /// <param name="current">Current standalone generation, including the initial zero.</param>
    /// <returns>Next positive generation without wrapping or applying guest-specific caps.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Current generation is negative.</exception>
    /// <exception cref="OverflowException">Current generation is Int64.MaxValue.</exception>
    public static long NextGeneration(long current)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(current);
        return checked(current + 1);
    }
}
