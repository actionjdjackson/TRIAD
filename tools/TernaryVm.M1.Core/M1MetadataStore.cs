using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Metadata footprint and transfer snapshot, distinguishing reserved space, active words,
/// host block allocation and optional profiling counters.
/// </summary>
internal readonly record struct M1MetadataUsage(long ReservedWords, long ActiveWords, long PeakActiveWords,
    long AllocatedBlockWords, long PeakBlockWords, long? Reads, long? Writes);

// Serialized protected address space. No guest mapping and no payload frame rental.
// Null is a host occupancy marker for accounting. Unwritten words read as zero.
internal sealed class M1MetadataStore
{
    private const int Width = ExpandedMemoryGeometry.PageWords;
    /// <summary>
    /// Sparse 729-word metadata block; nullable cells distinguish unwritten words from
    /// explicitly stored zero.
    /// </summary>
    private sealed class Block
    {
        internal readonly long?[] Words = new long?[Width];
        internal int Active;
    }

    private readonly Dictionary<long,Block> blocks = new();
    private readonly long capacity;
    private readonly bool profile;
    private long active, peakActive, peakBlocks, reads, writes;

    /// <summary>
    /// Initialize a bounded protected word space, with optional read/write accounting and no
    /// initial blocks.
    /// </summary>
    internal M1MetadataStore(long reservedWords, bool profile)
    {
        if (reservedWords is < 1 or > M1LocalHandle.MaximumWord)
            throw new ArgumentOutOfRangeException(nameof(reservedWords));
        capacity = reservedWords;
        this.profile = profile;
    }

    internal M1MetadataUsage Usage => new(capacity,active,peakActive,(long)blocks.Count*Width,
        peakBlocks,profile ? reads : null,profile ? writes : null);

    /// <summary>
    /// Validate a nonempty contiguous word interval against the reserved metadata range.
    /// </summary>
    private bool Fits(long address, int count) =>
        address >= 0 && count > 0 && address <= capacity - count;

    /// <summary>
    /// Read stored words or demand-zero holes, counting every addressed word when profiling
    /// is enabled.
    /// </summary>
    internal bool TryRead(long address, Span<long> destination)
    {
        if (!Fits(address,destination.Length)) return false;
        for (int i=0; i<destination.Length; i++)
        {
            long at = address+i;
            destination[i] = blocks.TryGetValue(at/Width,out var block) ? block.Words[at%Width] ?? 0 : 0;
        }
        if (profile) reads += destination.Length;
        return true;
    }

    /// <summary>
    /// Validate the complete write and stage missing sparse blocks before modifying any
    /// existing cells; update occupancy and transfer counts.
    /// </summary>
    internal bool TryWrite(long address, ReadOnlySpan<long> source)
    {
        if (!Fits(address,source.Length)) return false;
        foreach (long word in source)
            if (word is < -M1LocalHandle.MaximumWord or > M1LocalHandle.MaximumWord) return false;

        // Stage all missing blocks before changing existing words. Host
        // allocation failures propagate separately from modeled range denials.
        long last = (address+source.Length-1)/Width;
        List<(long Id,Block Block)>? missing = null;
        for (long id=address/Width; id<=last; id++)
            if (!blocks.ContainsKey(id)) (missing ??= new()).Add((id,new Block()));
        if (missing is not null)
        {
            blocks.EnsureCapacity(blocks.Count+missing.Count);
            foreach (var pair in missing) blocks.Add(pair.Id,pair.Block);
        }
        for (int i=0; i<source.Length; i++)
        {
            long at = address+i;
            var block = blocks[at/Width];
            ref long? cell = ref block.Words[at%Width];
            if (!cell.HasValue)
            {
                block.Active++;
                active++;
            }
            cell = source[i];
        }
        peakActive = Math.Max(peakActive,active);
        peakBlocks = Math.Max(peakBlocks,(long)blocks.Count*Width);
        if (profile) writes += source.Length;
        return true;
    }

    // Clearing a range models a zero store to every addressed word, including
    // holes. An explicitly written zero remains active until cleared.
    internal bool TryClear(long address, int count)
    {
        if (!Fits(address,count)) return false;
        for (int i=0; i<count; i++)
        {
            long at = address+i;
            if (!blocks.TryGetValue(at/Width,out var block) || !block.Words[at%Width].HasValue) continue;
            block.Words[at%Width] = null;
            active--;
            if (--block.Active == 0) blocks.Remove(at/Width);
        }
        if (profile) writes += count;
        return true;
    }

    /// <summary>
    /// Encode a page entry before storing its two words.
    /// </summary>
    internal bool TryWritePage(long address, M1PageEntry entry)
    {
        Span<long> words = stackalloc long[M1MetadataCodec.PageWords];
        return M1MetadataCodec.TryPackPage(entry,words) && TryWrite(address,words);
    }

    /// <summary>
    /// Read two metadata words and decode a validated page entry.
    /// </summary>
    internal bool TryReadPage(long address, out M1PageEntry entry)
    {
        entry = default;
        Span<long> words = stackalloc long[M1MetadataCodec.PageWords];
        return TryRead(address,words) && M1MetadataCodec.TryUnpackPage(words,out entry);
    }

    /// <summary>
    /// Encode a descriptor before storing its three protected words.
    /// </summary>
    internal bool TryWriteObject(long address, M1ObjectDescriptor descriptor)
    {
        Span<long> words = stackalloc long[M1MetadataCodec.ObjectWords];
        return M1MetadataCodec.TryPackObject(descriptor,words) && TryWrite(address,words);
    }

    /// <summary>
    /// Read three metadata words and validate the object descriptor encoding.
    /// </summary>
    internal bool TryReadObject(long address, out M1ObjectDescriptor descriptor)
    {
        descriptor = default;
        Span<long> words = stackalloc long[M1MetadataCodec.ObjectWords];
        return TryRead(address,words) && M1MetadataCodec.TryUnpackObject(words,out descriptor);
    }
}
