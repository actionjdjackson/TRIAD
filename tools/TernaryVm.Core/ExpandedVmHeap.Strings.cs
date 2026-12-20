using Triad.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    private const int StringHeader = ExpandedVmMemoryProfile.StringHeaderWords;
    private const int StringObjectTag = ExpandedVmMemoryProfile.StringObjectTag;

    private readonly record struct StringDescriptor(ExpandedVmHandle Handle, int Scalars, int Units, int Words);

    // Host-side primitive only in C4J-A. No guest syscall or compiler lowering yet.
    // The validated source descriptor is immutable; the modeled payload is the
    // authoritative heap copy. Zero represents the unique empty string.
    internal TernaryVmTrap? CreateString(PackedTernaryText text, out TritNumber reference)
    {
        reference = Zero;
        try { Utf9TEncoding.Instance.Validate(text); }
        catch (FormatException) { return TernaryVmTrap.InvalidEncoding; }
        if (text.ScalarCount == 0) return null;
        if (text.Words.Length > ExpandedVmMemoryProfile.LogicalWords - StringHeader)
            return TernaryVmTrap.MemoryLimitExceeded;
        int words = StringHeader + text.Words.Length;
        if (!handles.TryPeekAllocation(words, out int start))
            return TernaryVmTrap.MemoryLimitExceeded;

        // All header words are nonzero. Payloads already contain demand-zero
        // words so only nonzero writes need backing. Addresses are increasing;
        // count each distinct nonresident destination page exactly once.
        int remaining = FreeFrames, lastPage = -1;
        for (int offset = 0; offset < words; offset++)
        {
            if (offset >= StringHeader && text.Words[offset - StringHeader] == 0) continue;
            int address = start + offset;
            int page = address / Width;
            if (page == lastPage) continue;
            lastPage = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident && --remaining < 0)
                return TernaryVmTrap.MemoryLimitExceeded;
        }

        // No guest code or allocator mutation intervenes after the probe.
        // Resource failure above has not consumed an extent, frame or generation.
        if (!TryAllocate(words, out var handle) || handles.Resolve(handle, 0) != start)
            throw new InvalidOperationException("String allocation diverged from first-fit preflight.");
        Write(handle, 0, FromInt64(text.ScalarCount));
        Write(handle, 1, FromInt64(text.CodeUnitCount));
        // Publish the marker last; compiler-managed strings are not raw-mutated.
        for (int i = 0; i < text.Words.Length; i++)
            if (text.Words[i] != 0) Write(handle, StringHeader + i, FromInt64(text.Words[i]));
        Write(handle, 2, FromInt64(StringObjectTag));
        reference = handle.Pack();
        return null;
    }

    private TernaryVmTrap? DescribeString(TritNumber reference, out StringDescriptor descriptor)
    {
        descriptor = default;
        if (Zero.Equals(reference)) return null;
        if (!TryGetLiveHandle(reference, out var handle, out int words))
            return TernaryVmTrap.MemoryBounds;
        if (words < StringHeader) return TernaryVmTrap.InvalidEncoding;
        if (ToInt64(Read(handle, 2)) != StringObjectTag)
            return TernaryVmTrap.BufferTypeMismatch;
        long scalars = ToInt64(Read(handle, 0)), units = ToInt64(Read(handle, 1));
        // Check full word values and actual extent before narrowing. A nonzero
        // handle cannot denote the empty string. A forged large extent never
        // results in a host-side array sized from the guest descriptor.
        if (scalars <= 0 || units < scalars || units > int.MaxValue ||
            units > 2L * scalars || (units + 2) / 3 != words - StringHeader)
            return TernaryVmTrap.InvalidEncoding;
        descriptor = new(handle, (int)scalars, (int)units, words - StringHeader);
        return null;
    }

    // Stream across the modeled heap with at most two UTF-9T units of decoding
    // state. The existing reference codec defines validity, including canonical
    // padding and supplementary scalars split between two consecutive words.
    // Validate the complete object even when the requested index was earlier.
    private TernaryVmTrap? ScanString(StringDescriptor descriptor, long desired, out int scalar)
    {
        scalar = 0;
        if (descriptor.Words == 0) return null;
        int count = 0, pending = 0;
        int selected = 0;
        Span<Utf9TCodeUnit> pair = stackalloc Utf9TCodeUnit[2];
        try
        {
            for (int w = 0; w < descriptor.Words; w++)
            {
                var word = new Utf9TWord(ToInt64(Read(descriptor.Handle, StringHeader + w)));
                int occupied = Math.Min(3, descriptor.Units - 3 * w);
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
        if (pending != 0 || count != descriptor.Scalars) return TernaryVmTrap.InvalidEncoding;
        scalar = selected;
        return null;
    }

    internal TernaryVmTrap? ValidateStringReference(TritNumber reference)
    {
        if (DescribeString(reference, out var descriptor) is { } error) return error;
        return ScanString(descriptor, -1, out _);
    }

    internal TernaryVmTrap? StringCount(TritNumber reference, out int count)
    {
        count = 0;
        if (DescribeString(reference, out var descriptor) is { } error) return error;
        if (ScanString(descriptor, -1, out _) is { } invalid) return invalid;
        count = descriptor.Scalars;
        return null;
    }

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
