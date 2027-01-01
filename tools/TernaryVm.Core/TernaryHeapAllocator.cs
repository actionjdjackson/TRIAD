namespace Triad.TernaryVm;

/// <summary>Logical allocation state; values deliberately fit one balanced trit.</summary>
public enum HeapBlockState { Free = -1, Managed = 0, Pinned = 1 }

/// <summary>Allocation identity includes a generation so reused addresses cannot revive stale handles.</summary>
/// <param name="Address">Exact allocation base word address in legacy RAM.</param>
/// <param name="Generation">Positive allocation generation, distinguishing successive uses of the same address; default is used as a null or failed result.</param>
public readonly record struct HeapHandle(int Address, long Generation);
/// <summary>
/// Describes one extent in a detached heap partition, including its state, reference count
/// and generation.
/// </summary>
/// <param name="Address">First word address of the extent.</param>
/// <param name="Words">Positive extent length in words.</param>
/// <param name="State">Free, reference-counted managed or pinned allocation state.</param>
/// <param name="References">Managed owner count; zero for free and pinned extents.</param>
/// <param name="Generation">Live allocation generation, or zero for a free extent.</param>
public readonly record struct HeapBlockSnapshot(int Address, int Words, HeapBlockState State, int References, long Generation);
/// <summary>
/// Summarizes heap capacity, usage, fragmentation, high-water marks and
/// allocation/reclamation counters.
/// </summary>
/// <param name="CapacityWords">Total configured heap interval in words.</param>
/// <param name="LiveWords">Words occupied by live managed and pinned allocations.</param>
/// <param name="PinnedWords">Subset of live words held by pinned allocations.</param>
/// <param name="FreeWords">Unallocated words in the configured interval.</param>
/// <param name="LargestFreeBlock">Length in words of the largest free extent, or zero if none.</param>
/// <param name="LiveBlocks">Number of managed plus pinned extents.</param>
/// <param name="FreeBlocks">Number of free extents after coalescing.</param>
/// <param name="PeakLiveWords">Greatest simultaneous live word count since construction.</param>
/// <param name="Allocations">Cumulative successful allocation count, including pinned allocations.</param>
/// <param name="Reclamations">Cumulative final managed release count.</param>
/// <param name="ReclaimedWords">Cumulative payload words returned by final managed releases.</param>
/// <param name="FailedAllocations">Cumulative valid positive-size requests for which no free extent fitted.</param>
public readonly record struct HeapDiagnostics(int CapacityWords, int LiveWords, int PinnedWords,
    int FreeWords, int LargestFreeBlock, int LiveBlocks, int FreeBlocks, int PeakLiveWords,
    long Allocations, long Reclamations, long ReclaimedWords, long FailedAllocations);

/// <summary>Standalone single-threaded, non-moving first-fit allocator. Does not own payload RAM.</summary>
public sealed class TernaryHeapAllocator : ITernaryHeapAllocator
{
    /// <summary>
    /// Represents one ordered host-backed extent and its lifetime metadata.
    /// </summary>
    /// <param name="Address">First word of this extent.</param>
    /// <param name="Words">Positive length in legacy RAM words.</param>
    /// <param name="State">Ordered partition entry state.</param>
    /// <param name="References">Managed reference count, or zero for free and pinned blocks.</param>
    /// <param name="Generation">Unique live allocation generation, or zero for free space.</param>
    private sealed record Block(int Address, int Words, HeapBlockState State, int References, long Generation);
    private readonly List<Block> blocks = [];
    private readonly int start, end;
    private long generation, allocations, reclamations, reclaimedWords, failedAllocations;
    private int liveWords, peakLiveWords;

    /// <summary>
    /// Initialize a first-fit heap partition spanning the supplied legacy RAM range.
    /// </summary>
    /// <param name="start">Inclusive first heap word address.</param>
    /// <param name="endExclusive">Exclusive upper heap boundary; equality with start permits an empty heap.</param>
    /// <exception cref="ArgumentOutOfRangeException">Range is reversed, negative or extends beyond legacy RAM.</exception>
    public TernaryHeapAllocator(int start, int endExclusive)
    {
        if (start < 0 || endExclusive < start || endExclusive > TernaryVmMachine.RamWordCount)
            throw new ArgumentOutOfRangeException(nameof(endExclusive), "Heap must fit VM RAM.");
        this.start = start; end = endExclusive;
        if (end > start) blocks.Add(new(start, end - start, HeapBlockState.Free, 0, 0));
    }

    /// <summary>
    /// Find a fitting free extent, split it as needed and return a new generation-bearing
    /// handle.
    /// </summary>
    /// <param name="words">Positive number of contiguous words requested.</param>
    /// <param name="handle">Receives the base and new generation on success, or default if no extent fits.</param>
    /// <param name="pinned">True for permanent pinned storage with zero tracked owners; false for one initial managed owner.</param>
    /// <returns>True if a first-fit allocation succeeds; false if no free extent fits, incrementing the failure count.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Requested length is nonpositive.</exception>
    /// <exception cref="OverflowException">An allocation, generation or failure counter cannot be incremented.</exception>
    public bool TryAllocate(int words, out HeapHandle handle, bool pinned = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        handle = default;
        int index = blocks.FindIndex(b => b.State == HeapBlockState.Free && b.Words >= words);
        if (index < 0) { failedAllocations = checked(failedAllocations + 1); return false; }
        var free = blocks[index];
        long next = checked(generation + 1), total = checked(allocations + 1);
        var allocated = new Block(free.Address, words, pinned ? HeapBlockState.Pinned : HeapBlockState.Managed,
            pinned ? 0 : 1, next);
        blocks[index] = allocated;
        if (free.Words > words) blocks.Insert(index + 1, new(free.Address + words, free.Words - words, HeapBlockState.Free, 0, 0));
        generation = next; allocations = total; liveWords += words;
        peakLiveWords = Math.Max(peakLiveWords, liveWords);
        handle = new(free.Address, next);
        return true;
    }

    /// <summary>
    /// Find a live extent matching both the handle's address and generation.
    /// </summary>
    /// <param name="handle">Handle whose exact base and generation must match a nonfree block.</param>
    /// <returns>Zero-based index in the current ordered block list.</returns>
    /// <exception cref="InvalidOperationException">Handle has no exact live match.</exception>
    private int FindLive(HeapHandle handle)
    {
        int index = blocks.FindIndex(b => b.Address == handle.Address && b.State != HeapBlockState.Free && b.Generation == handle.Generation);
        if (index < 0) throw new InvalidOperationException("Unknown or stale allocation handle.");
        return index;
    }

    /// <summary>
    /// Implement the interface's live single-word address query.
    /// </summary>
    /// <param name="address">Candidate numeric RAM word address.</param>
    /// <returns>True if the address lies inside any managed or pinned extent, including interior addresses.</returns>
    bool ITernaryHeapAllocator.ContainsLiveWord(long address) => ContainsLiveWord(address);
    /// <summary>
    /// Implement the interface's live contiguous-span query.
    /// </summary>
    /// <param name="address">Exact candidate base address.</param>
    /// <param name="words">Requested nonnegative length in words, including zero.</param>
    /// <returns>True if a live extent begins at the address and is at least this long.</returns>
    bool ITernaryHeapAllocator.ContainsLiveSpan(long address, long words) => ContainsLiveSpan(address, words);

    /// <summary>
    /// Check whether the numeric address lies within a managed or pinned extent.
    /// </summary>
    /// <param name="address">Candidate RAM word address, not necessarily an allocation base.</param>
    /// <returns>True for a word inside a managed or pinned extent; otherwise false.</returns>
    internal bool ContainsLiveWord(long address) => blocks.Any(b =>
        b.State != HeapBlockState.Free && address >= b.Address && address < b.Address + b.Words);

    /// <summary>
    /// Check whether a complete span belongs to one live extent.
    /// </summary>
    /// <param name="address">Candidate exact allocation base, not an interior pointer.</param>
    /// <param name="words">Requested word count, including zero.</param>
    /// <returns>True if one live extent starts at the address and can contain the count; otherwise false.</returns>
    internal bool ContainsLiveSpan(long address, long words) => blocks.Any(b =>
        b.State != HeapBlockState.Free && b.Address == address && words >= 0 && words <= b.Words);

    /// <summary>
    /// Return the size of a validated live extent.
    /// </summary>
    /// <param name="handle">Live base and generation pair.</param>
    /// <returns>Length of the matching extent in words.</returns>
    /// <exception cref="InvalidOperationException">Unknown or stale handle.</exception>
    public int GetSize(HeapHandle handle) => blocks[FindLive(handle)].Words;

    /// <summary>
    /// Retain a managed reference under the allocator's ownership rules.
    /// </summary>
    /// <param name="handle">Live allocation identity; pinned allocations are validated but their count remains zero.</param>
    /// <exception cref="InvalidOperationException">Unknown or stale handle.</exception>
    /// <exception cref="OverflowException">Managed owner count would exceed Int32.MaxValue.</exception>
    public void Retain(HeapHandle handle)
    {
        int index = FindLive(handle); var block = blocks[index];
        if (block.State == HeapBlockState.Managed)
            blocks[index] = block with { References = checked(block.References + 1) };
    }

    /// <returns>True only when this call reclaims the allocation.</returns>
    /// <summary>
    /// Drop one managed owner and coalesce free space on the final release. Pinned extents are
    /// not reclaimed, and payload clearing is the caller's responsibility.
    /// </summary>
    /// <param name="handle">Exact live allocation identity.</param>
    /// <exception cref="InvalidOperationException">Unknown or stale handle.</exception>
    /// <exception cref="OverflowException">A cumulative reclamation counter cannot be increased.</exception>
    public bool Release(HeapHandle handle)
    {
        int index = FindLive(handle); var block = blocks[index];
        if (block.State == HeapBlockState.Pinned) return false;
        if (block.References > 1)
        {
            blocks[index] = block with { References = block.References - 1 };
            return false;
        }
        long nextReclamations = checked(reclamations + 1);
        long nextReclaimedWords = checked(reclaimedWords + block.Words);
        blocks[index] = new(block.Address, block.Words, HeapBlockState.Free, 0, 0);
        liveWords -= block.Words; reclamations = nextReclamations; reclaimedWords = nextReclaimedWords;
        if (index > 0 && blocks[index - 1].State == HeapBlockState.Free)
        {
            var left = blocks[index - 1];
            blocks[index - 1] = left with { Words = left.Words + blocks[index].Words };
            blocks.RemoveAt(index--);
        }
        if (index + 1 < blocks.Count && blocks[index + 1].State == HeapBlockState.Free)
        {
            blocks[index] = blocks[index] with { Words = blocks[index].Words + blocks[index + 1].Words };
            blocks.RemoveAt(index + 1);
        }
        return true;
    }

    /// <summary>
    /// Return a detached snapshot of the ordered heap metadata.
    /// </summary>
    /// <returns>Read-only detached records of every current free or live extent in ascending address order.</returns>
    public IReadOnlyList<HeapBlockSnapshot> Snapshot() => Array.AsReadOnly(blocks.Select(b =>
        new HeapBlockSnapshot(b.Address, b.Words, b.State, b.References, b.Generation)).ToArray());

    /// <summary>
    /// Calculate free and live space, largest free block and lifetime statistics.
    /// </summary>
    /// <returns>Current logical capacity, occupancy, fragmentation and cumulative lifetime statistics.</returns>
    public HeapDiagnostics Diagnostics()
    {
        int freeBlocks = 0, largest = 0, pinnedWords = 0;
        foreach (var b in blocks)
        {
            if (b.State == HeapBlockState.Free) { freeBlocks++; largest = Math.Max(largest, b.Words); }
            else if (b.State == HeapBlockState.Pinned) pinnedWords += b.Words;
        }
        return new(end - start, liveWords, pinnedWords, end - start - liveWords, largest,
            blocks.Count - freeBlocks, freeBlocks, peakLiveWords, allocations, reclamations, reclaimedWords, failedAllocations);
    }

    /// <summary>Check partition, ownership and accounting invariants. Intended for diagnostics/tests.</summary>
    /// <exception cref="InvalidOperationException">Partition, ownership or accounting invariants fail.</exception>
    public void ValidateInvariants()
    {
        int cursor = start, live = 0, count = 0;
        bool previousFree = false;
        var identities = new HashSet<long>();
        foreach (var b in blocks)
        {
            if (b.Address != cursor || b.Words <= 0 || b.Words > end - cursor)
                throw new InvalidOperationException("Heap partition invariant violated.");
            bool free = b.State == HeapBlockState.Free;
            if (free)
            {
                if (previousFree || b.References != 0 || b.Generation != 0)
                    throw new InvalidOperationException("Free block invariant violated.");
            }
            else
            {
                if (b.Generation <= 0 || b.Generation > generation || !identities.Add(b.Generation) ||
                    (b.State == HeapBlockState.Managed ? b.References <= 0 : b.State != HeapBlockState.Pinned || b.References != 0))
                    throw new InvalidOperationException("Ownership invariant violated.");
                live += b.Words; count++;
            }
            cursor += b.Words; previousFree = free;
        }
        if (cursor != end || live != liveWords || peakLiveWords < live || peakLiveWords > end - start ||
            allocations - reclamations != count || generation != allocations)
            throw new InvalidOperationException("Heap accounting invariant violated.");
    }
}
