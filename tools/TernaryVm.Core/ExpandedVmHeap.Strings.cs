using Triad.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements protected UTF-9T string creation, validation and scalar-indexed access.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    private const int StringHeader = ExpandedVmMemoryProfile.StringHeaderWords;
    private const int StringObjectTag = ExpandedVmMemoryProfile.StringObjectTag;

    /// <summary>
    /// Number of leading ownership words, one with managed strings enabled and zero otherwise.
    /// </summary>
    private int StringPrefixWords => managedStrings is null ? 0 : 1;
    /// <summary>
    /// Total string header size in words, including the optional ownership prefix.
    /// </summary>
    private int StringPhysicalHeader => StringHeader + StringPrefixWords;
    /// <summary>
    /// Describes a resolved string's scalar count, code-unit count, packed payload size and
    /// header geometry.
    /// </summary>
    /// <param name="Handle">Live string handle, default for the empty string.</param>
    /// <param name="Scalars">Unicode scalar count.</param>
    /// <param name="Units">UTF-9T code-unit count.</param>
    /// <param name="Words">Packed payload word count.</param>
    /// <param name="HeaderWords">Physical header length in words.</param>
    private readonly record struct StringDescriptor(ExpandedVmHandle Handle, int Scalars, int Units, int Words, int HeaderWords);

    // The validated source descriptor is immutable; the modeled payload is the
    // authoritative heap copy. Zero represents the unique empty string.
    /// <summary>
    /// Validate host-packed UTF-9T contents and construct the corresponding immutable protected
    /// string.
    /// </summary>
    /// <param name="text">Packed text descriptor and payload supplied by the host.</param>
    /// <param name="reference">Receives new packed string reference, zero for empty or failure.</param>
    /// <returns>Null on success or encoding/resource trap.</returns>
    internal TernaryVmTrap? CreateString(PackedTernaryText text, out TritNumber reference)
    {
        reference = Zero;
        try { Utf9TEncoding.Instance.Validate(text); }
        catch (FormatException) { return TernaryVmTrap.InvalidEncoding; }
        return CreateValidatedString(text.ScalarCount, text.CodeUnitCount, text.Words.Length,
            i => text.Words[i], out reference);
    }

    // Read a stable packed source without allocating a host array sized by the
    // guest. The caller must validate the entire source span before providing
    // the reader and keep it stable during this synchronous operation. The
    // later guest entry point will provide a read-only active stack span.
    /// <summary>
    /// Validate a stable staged word stream and allocate a string without materializing a
    /// guest-sized host array.
    /// </summary>
    /// <param name="scalars">Declared Unicode scalar count.</param>
    /// <param name="units">Declared UTF-9T code-unit count.</param>
    /// <param name="payloadWords">Number of packed source words.</param>
    /// <param name="readWord">Stable zero-based source word reader, bounded by the caller.</param>
    /// <param name="reference">Receives packed result, zero for empty or failure.</param>
    /// <returns>Null on success or an encoding/resource trap.</returns>
    /// <exception cref="ArgumentNullException">The source reader is null.</exception>
    internal TernaryVmTrap? CreateStringFromStagedWords(int scalars, int units, int payloadWords,
        Func<int, long> readWord, out TritNumber reference)
    {
        reference = Zero;
        ArgumentNullException.ThrowIfNull(readWord);
        if (ScanString(scalars, units, payloadWords, readWord, -1, out _) is { } invalid)
            return invalid;
        return CreateValidatedString(scalars, units, payloadWords, readWord, out reference);
    }

    /// <summary>
    /// Allocate and initialize a string from a validated packed-word reader after checking
    /// the required storage.
    /// </summary>
    /// <param name="scalars">Validated scalar count.</param>
    /// <param name="units">Validated code-unit count.</param>
    /// <param name="payloadWords">Validated packed payload word count.</param>
    /// <param name="readWord">Stable zero-based reader of packed words; traversed during preflight and commitment.</param>
    /// <param name="reference">Receives packed immutable string reference, zero for empty or failure.</param>
    /// <returns>Null on success or insufficient logical/physical resource trap before allocation.</returns>
    private TernaryVmTrap? CreateValidatedString(int scalars, int units, int payloadWords,
        Func<int, long> readWord, out TritNumber reference)
    {
        reference = Zero;
        if (scalars == 0) return null;
        int header = StringPhysicalHeader;
        if (payloadWords > ExpandedVmMemoryProfile.LogicalWords - header)
            return TernaryVmTrap.MemoryLimitExceeded;
        int words = header + payloadWords;
        if (!handles.TryPeekAllocation(words, out int start))
            return TernaryVmTrap.MemoryLimitExceeded;

        // All header words are nonzero. Payloads already contain demand-zero
        // words so only nonzero writes need backing. Addresses are increasing;
        // count each distinct nonresident destination page exactly once.
        int remaining = FreeFrames, lastPage = -1;
        for (int offset = 0; offset < words; offset++)
        {
            if (offset >= header && readWord(offset - header) == 0) continue;
            int address = start + offset;
            int page = address / Width;
            if (page == lastPage) continue;
            lastPage = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident && --remaining < 0)
                return TernaryVmTrap.MemoryLimitExceeded;
        }

        // No guest code or allocator mutation intervenes after the probe.
        // Resource failure above has not consumed an extent, frame or generation.
        reference = AllocatePreflightedString(start, scalars, units, payloadWords, readWord, 1).Pack();
        return null;
    }

    // Shared commit path for a fully validated immutable packed source.
    // The caller has preflighted every nonzero destination word, extent,
    // and identifier. Deep copy supplies the aggregate new edge count.
    /// <summary>
    /// Commit an already validated and preflighted nonempty string, certifying its kind only
    /// after writing the descriptor and payload.
    /// </summary>
    /// <param name="start">Preflighted logical word address.</param>
    /// <param name="scalars">Unicode scalar count.</param>
    /// <param name="units">UTF-9T code-unit count.</param>
    /// <param name="payloadWords">Packed payload word count.</param>
    /// <param name="readWord">Stable reader of payload words in zero-based order.</param>
    /// <param name="initialCount">Initial protected owner count, including aggregated child edges in a deep copy.</param>
    /// <returns>Live allocated string handle.</returns>
    /// <exception cref="InvalidOperationException">Actual allocation differs from first-fit preflight.</exception>
    private ExpandedVmHandle AllocatePreflightedString(int start, int scalars, int units,
        int payloadWords, Func<int, long> readWord, long initialCount)
    {
        int prefix = StringPrefixWords, header = StringPhysicalHeader;
        if (!TryAllocate(header + payloadWords, out var handle) || handles.Resolve(handle, 0) != start)
            throw new InvalidOperationException("String allocation diverged from first-fit preflight.");
        if (prefix != 0) Write(handle, 0, initialCount == 1 ? ExpandedVmOwnershipWord.Initial : FromInt64(initialCount));
        Write(handle, prefix, FromInt64(scalars));
        Write(handle, prefix + 1, FromInt64(units));
        // Publish the marker last; compiler-managed strings are not raw-mutated.
        for (int i = 0; i < payloadWords; i++)
        {
            long value = readWord(i);
            if (value != 0) Write(handle, header + i, FromInt64(value));
        }
        Write(handle, prefix + 2, FromInt64(StringObjectTag));
        // Kind becomes authoritative only after the complete typed object
        // and positive initial count have been written.
        managedStrings?.Add(handle);
        return handle;
    }

    /// <summary>
    /// Resolve and validate a string reference and its descriptor against the protected
    /// extent.
    /// </summary>
    /// <param name="reference">Packed string reference, with zero representing empty.</param>
    /// <param name="descriptor">Receives extent geometry on success or default for empty.</param>
    /// <returns>Null on success or reference, kind or descriptor trap; does not scan the payload.</returns>
    private TernaryVmTrap? DescribeString(TritNumber reference, out StringDescriptor descriptor)
    {
        descriptor = default;
        if (Zero.Equals(reference)) return null;
        if (!TryGetLiveHandle(reference, out var handle, out int words))
            return TernaryVmTrap.MemoryBounds;
        int prefix = StringPrefixWords, header = StringPhysicalHeader;
        if (prefix != 0 && !IsManagedString(handle)) return TernaryVmTrap.BufferTypeMismatch;
        if (words < header) return TernaryVmTrap.InvalidEncoding;
        if (prefix != 0 && !ExpandedVmOwnershipWord.IsLiveCount(Read(handle, 0)))
            return TernaryVmTrap.InvalidEncoding;
        if (ToInt64(Read(handle, prefix + 2)) != StringObjectTag)
            return prefix != 0 ? TernaryVmTrap.InvalidEncoding : TernaryVmTrap.BufferTypeMismatch;
        long scalars = ToInt64(Read(handle, prefix)), units = ToInt64(Read(handle, prefix + 1));
        // Check full word values and actual extent before narrowing. A nonzero
        // handle cannot denote the empty string. A forged large extent never
        // results in a host-side array sized from the guest descriptor.
        if (scalars <= 0 || units < scalars || units > int.MaxValue ||
            units > 2L * scalars || (units + 2) / 3 != words - header)
            return TernaryVmTrap.InvalidEncoding;
        descriptor = new(handle, (int)scalars, (int)units, words - header, header);
        return null;
    }

    // Stream across the modeled heap with at most two UTF-9T units of decoding
    // state. The existing reference codec defines validity, including canonical
    // padding and supplementary scalars split between two consecutive words.
    // Validate the complete object even when the requested index was earlier.
    /// <summary>
    /// Stream and validate the entire string payload, optionally selecting one Unicode scalar
    /// index.
    /// </summary>
    /// <param name="descriptor">Validated descriptor including the zero/default empty representation.</param>
    /// <param name="desired">Requested zero-based scalar index or -1 for validation only.</param>
    /// <param name="scalar">Receives the selected scalar if present and valid, otherwise zero.</param>
    /// <returns>Null for valid encoding or an encoding trap; bounds checking belongs to the caller.</returns>
    private TernaryVmTrap? ScanString(StringDescriptor descriptor, long desired, out int scalar) =>
        ScanString(descriptor.Scalars, descriptor.Units, descriptor.Words,
            w => ToInt64(Read(descriptor.Handle, descriptor.HeaderWords + w)), desired, out scalar);

    /// <summary>
    /// Validate packed UTF-9T structure and counts while optionally locating a requested
    /// Unicode scalar.
    /// </summary>
    /// <param name="scalars">Declared Unicode scalar count.</param>
    /// <param name="units">Declared UTF-9T code-unit count.</param>
    /// <param name="words">Declared packed payload word count.</param>
    /// <param name="readWord">Stable zero-based packed word reader.</param>
    /// <param name="desired">Requested zero-based scalar index; -1 selects none.</param>
    /// <param name="scalar">Receives selected scalar after full validation, or zero if absent or invalid.</param>
    /// <returns>Null for canonical counts, encoding and padding; otherwise InvalidEncoding.</returns>
    private static TernaryVmTrap? ScanString(int scalars, int units, int words,
        Func<int, long> readWord, long desired, out int scalar)
    {
        scalar = 0;
        // Validate all counts before reading a source word. Widen before
        // multiplying/adding even for malformed host-provided descriptors.
        if (scalars < 0 || units < scalars || units > 2L * scalars ||
            ((long)units + 2) / 3 != words)
            return TernaryVmTrap.InvalidEncoding;
        if (words == 0) return null;
        int count = 0, pending = 0;
        int selected = 0;
        Span<Utf9TCodeUnit> pair = stackalloc Utf9TCodeUnit[2];
        try
        {
            for (int w = 0; w < words; w++)
            {
                long valueWord = readWord(w);
                if (valueWord is < -Utf9TWord.Maximum or > Utf9TWord.Maximum)
                    return TernaryVmTrap.InvalidEncoding;
                var word = new Utf9TWord(valueWord);
                int occupied = Math.Min(3, units - 3 * w);
                for (int lane = 0; lane < occupied; lane++)
                {
                    var unit = word.GetUnit(lane);
                    if (pending == 0)
                    {
                        pair[0] = unit;
                        if (unit.Control == Utf9TControl.Start) { pending = 1; continue; }
                    }
                    else pair[1] = unit;
                    int value = Utf9TEncoding.DecodeScalar(pair[..(pending + 1)], out _);
                    if (count == desired) selected = value;
                    count++;
                    pending = 0;
                }
                for (int lane = occupied; lane < 3; lane++)
                    if (word.GetUnit(lane).Value != 0) return TernaryVmTrap.InvalidEncoding;
            }
        }
        catch (FormatException) { return TernaryVmTrap.InvalidEncoding; }
        if (pending != 0 || count != scalars) return TernaryVmTrap.InvalidEncoding;
        scalar = selected;
        return null;
    }

    /// <summary>
    /// Check that a reference identifies a valid protected string object.
    /// </summary>
    /// <param name="reference">Packed string reference, or zero for empty.</param>
    /// <returns>Null if both descriptor and complete encoding validate, otherwise the validation trap.</returns>
    internal TernaryVmTrap? ValidateStringReference(TritNumber reference)
    {
        if (DescribeString(reference, out var descriptor) is { } error) return error;
        return ScanString(descriptor, -1, out _);
    }

    /// <summary>
    /// Return the number of Unicode scalars in a validated string.
    /// </summary>
    /// <param name="reference">Packed string reference.</param>
    /// <param name="count">Receives validated Unicode scalar count, initially zero.</param>
    /// <returns>Null on success or descriptor/payload validation trap.</returns>
    internal TernaryVmTrap? StringCount(TritNumber reference, out int count)
    {
        count = 0;
        if (DescribeString(reference, out var descriptor) is { } error) return error;
        if (ScanString(descriptor, -1, out _) is { } invalid) return invalid;
        count = descriptor.Scalars;
        return null;
    }

    /// <summary>
    /// Read the Unicode scalar at a checked logical character index.
    /// </summary>
    /// <param name="reference">Packed string reference.</param>
    /// <param name="index">Zero-based Unicode scalar index, not code-unit offset.</param>
    /// <param name="scalar">Receives Unicode scalar value, initially zero.</param>
    /// <returns>Null on success or descriptor, payload or index bounds trap.</returns>
    internal TernaryVmTrap? StringAt(TritNumber reference, long index, out int scalar)
    {
        scalar = 0;
        if (DescribeString(reference, out var descriptor) is { } error) return error;
        if (ScanString(descriptor, index, out int selected) is { } invalid) return invalid;
        if (index < 0 || index >= descriptor.Scalars) return TernaryVmTrap.IndexOutOfBounds;
        scalar = selected;
        return null;
    }
}
