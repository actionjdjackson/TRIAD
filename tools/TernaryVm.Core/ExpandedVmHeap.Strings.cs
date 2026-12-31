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

    private int StringPrefixWords => managedStrings is null ? 0 : 1;
    private int StringPhysicalHeader => StringHeader + StringPrefixWords;
    /// <summary>
    /// Describes a resolved string's scalar count, code-unit count, packed payload size and
    /// header geometry.
    /// </summary>
    private readonly record struct StringDescriptor(ExpandedVmHandle Handle, int Scalars, int Units, int Words, int HeaderWords);

    // The validated source descriptor is immutable; the modeled payload is the
    // authoritative heap copy. Zero represents the unique empty string.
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
    private TernaryVmTrap? ScanString(StringDescriptor descriptor, long desired, out int scalar) =>
        ScanString(descriptor.Scalars, descriptor.Units, descriptor.Words,
            w => ToInt64(Read(descriptor.Handle, descriptor.HeaderWords + w)), desired, out scalar);

    /// <summary>
    /// Validate packed UTF-9T structure and counts while optionally locating a requested
    /// Unicode scalar.
    /// </summary>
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
    internal TernaryVmTrap? ValidateStringReference(TritNumber reference)
    {
        if (DescribeString(reference, out var descriptor) is { } error) return error;
        return ScanString(descriptor, -1, out _);
    }

    /// <summary>
    /// Return the number of Unicode scalars in a validated string.
    /// </summary>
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
