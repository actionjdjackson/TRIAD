using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Metadata footprint and transfer snapshot, distinguishing reserved space, active words,
/// host block allocation and optional profiling counters.
/// </summary>
/// <param name="ReservedWords">Maximum reserved logical metadata word count.</param>
/// <param name="ActiveWords">Currently explicitly stored words, including explicit zero cells.</param>
/// <param name="PeakActiveWords">High-water count of active words.</param>
/// <param name="AllocatedBlockWords">Current capacity of allocated sparse blocks in words.</param>
/// <param name="PeakBlockWords">Peak capacity of allocated sparse blocks in words.</param>
/// <param name="Reads">Count of addressed read words, or null if profiling is disabled.</param>
/// <param name="Writes">Count of addressed written or cleared words, or null if profiling is disabled.</param>
internal readonly record struct M1MetadataUsage(long ReservedWords, long ActiveWords, long PeakActiveWords,
    long AllocatedBlockWords, long PeakBlockWords, long? Reads, long? Writes);

// Serialized protected address space. No guest mapping and no payload frame rental.
// Null is a host occupancy marker for accounting. Unwritten words read as zero.
/// <summary>
/// Sparse host representation of authoritative protected M1 metadata words, distinct from guest
/// payload memory.
/// </summary>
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
    /// <param name="reservedWords">Positive maximum logical metadata capacity in words.</param>
    /// <param name="profile">Whether to count addressed word reads and writes.</param>
    /// <exception cref="ArgumentOutOfRangeException">The requested logical metadata capacity is outside its valid range.</exception>
    internal M1MetadataStore(long reservedWords, bool profile)
    {
        if (reservedWords is < 1 or > M1LocalHandle.MaximumWord)
            throw new ArgumentOutOfRangeException(nameof(reservedWords));
        capacity = reservedWords;
        this.profile = profile;
    }

    /// <summary>
    /// Current metadata footprint and transfer counters, with null transfer counts if profiling
    /// is disabled.
    /// </summary>
    internal M1MetadataUsage Usage => new(capacity,active,peakActive,(long)blocks.Count*Width,
        peakBlocks,profile ? reads : null,profile ? writes : null);

    /// <summary>
    /// Validate a nonempty contiguous word interval against the reserved metadata range.
    /// </summary>
    /// <param name="address">Starting logical metadata word address.</param>
    /// <param name="count">Requested word count.</param>
    /// <returns>True only for an entirely in-bounds nonempty interval.</returns>
    private bool Fits(long address, int count) =>
        address >= 0 && count > 0 && address <= capacity - count;

    /// <summary>
    /// Read stored words or demand-zero holes, counting every addressed word when profiling
    /// is enabled.
    /// </summary>
    /// <param name="address">Starting logical metadata word address.</param>
    /// <param name="destination">Output span setting the read length; unchanged on range rejection.</param>
    /// <returns>True when the complete nonempty range was read, false for an out-of-bounds or empty span.</returns>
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
    /// <param name="address">Starting logical metadata word address.</param>
    /// <param name="source">Nonempty sequence of signed 27-trit words to store.</param>
    /// <returns>True when the complete interval was written; false on invalid range or word values, without modifying stored cells.</returns>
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
    /// <summary>
    /// Remove explicit occupancy from a bounded range, reclaiming blocks that become empty and
    /// counting addressed clears when profiling.
    /// </summary>
    /// <param name="address">Starting logical metadata word address.</param>
    /// <param name="count">Positive number of metadata words to clear.</param>
    /// <returns>True when the range was valid and cleared; false without mutation otherwise.</returns>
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
    /// <param name="address">Starting logical address of the two-word record.</param>
    /// <param name="entry">Logical page entry to encode and store.</param>
    /// <returns>True when both encoding and storage succeed.</returns>
    internal bool TryWritePage(long address, M1PageEntry entry)
    {
        Span<long> words = stackalloc long[M1MetadataCodec.PageWords];
        return M1MetadataCodec.TryPackPage(entry,words) && TryWrite(address,words);
    }

    /// <summary>
    /// Read two metadata words and decode a validated page entry.
    /// </summary>
    /// <param name="address">Starting logical address of the two-word record.</param>
    /// <param name="entry">Validated page entry on success; default otherwise.</param>
    /// <returns>True when the full read and decoding succeed.</returns>
    internal bool TryReadPage(long address, out M1PageEntry entry)
    {
        entry = default;
        Span<long> words = stackalloc long[M1MetadataCodec.PageWords];
        return TryRead(address,words) && M1MetadataCodec.TryUnpackPage(words,out entry);
    }

    /// <summary>
    /// Encode a descriptor before storing its three protected words.
    /// </summary>
    /// <param name="address">Starting logical address of the three-word record.</param>
    /// <param name="descriptor">Logical object descriptor to encode and store.</param>
    /// <returns>True when both encoding and storage succeed.</returns>
    internal bool TryWriteObject(long address, M1ObjectDescriptor descriptor)
    {
        Span<long> words = stackalloc long[M1MetadataCodec.ObjectWords];
        return M1MetadataCodec.TryPackObject(descriptor,words) && TryWrite(address,words);
    }

    /// <summary>
    /// Read three metadata words and validate the object descriptor encoding.
    /// </summary>
    /// <param name="address">Starting logical address of the three-word record.</param>
    /// <param name="descriptor">Validated object descriptor on success; default otherwise.</param>
    /// <returns>True when the full read and decoding succeed.</returns>
    internal bool TryReadObject(long address, out M1ObjectDescriptor descriptor)
    {
        descriptor = default;
        Span<long> words = stackalloc long[M1MetadataCodec.ObjectWords];
        return TryRead(address,words) && M1MetadataCodec.TryUnpackObject(words,out descriptor);
    }
}
