namespace Triad.TernaryVm;

/// <summary>Logical allocation state; values deliberately fit one balanced trit.</summary>
public enum HeapBlockState { Free = -1, Managed = 0, Pinned = 1 }

/// <summary>Allocation identity includes a generation so reused addresses cannot revive stale handles.</summary>
public readonly record struct HeapHandle(int Address, long Generation);
/// <summary>
/// Describes one extent in a detached heap partition, including its state, reference count
/// and generation.
/// </summary>
public readonly record struct HeapBlockSnapshot(int Address, int Words, HeapBlockState State, int References, long Generation);
/// <summary>
/// Summarizes heap capacity, usage, fragmentation, high-water marks and
/// allocation/reclamation counters.
/// </summary>
public readonly record struct HeapDiagnostics(int CapacityWords, int LiveWords, int PinnedWords,
    int FreeWords, int LargestFreeBlock, int LiveBlocks, int FreeBlocks, int PeakLiveWords,
    long Allocations, long Reclamations, long ReclaimedWords, long FailedAllocations);

/// <summary>Standalone single-threaded, non-moving first-fit allocator. Does not own payload RAM.</summary>
public sealed class TernaryHeapAllocator : ITernaryHeapAllocator
{
    /// <summary>
    /// Represents one ordered host-backed extent and its lifetime metadata.
    /// </summary>
    private sealed record Block(int Address, int Words, HeapBlockState State, int References, long Generation);
    private readonly List<Block> blocks = [];
    private readonly int start, end;
    private long generation, allocations, reclamations, reclaimedWords, failedAllocations;
    private int liveWords, peakLiveWords;

    /// <summary>
    /// Initialize a first-fit heap partition spanning the supplied legacy RAM range.
    /// </summary>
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
    private int FindLive(HeapHandle handle)
    {
        int index = blocks.FindIndex(b => b.Address == handle.Address && b.State != HeapBlockState.Free && b.Generation == handle.Generation);
        if (index < 0) throw new InvalidOperationException("Unknown or stale allocation handle.");
        return index;
    }

    /// <summary>
    /// Implement the interface's live single-word address query.
    /// </summary>
    bool ITernaryHeapAllocator.ContainsLiveWord(long address) => ContainsLiveWord(address);
    /// <summary>
    /// Implement the interface's live contiguous-span query.
    /// </summary>
    bool ITernaryHeapAllocator.ContainsLiveSpan(long address, long words) => ContainsLiveSpan(address, words);

    /// <summary>
    /// Check whether the numeric address lies within a managed or pinned extent.
    /// </summary>
    internal bool ContainsLiveWord(long address) => blocks.Any(b =>
        b.State != HeapBlockState.Free && address >= b.Address && address < b.Address + b.Words);

    /// <summary>
    /// Check whether a complete span belongs to one live extent.
    /// </summary>
    internal bool ContainsLiveSpan(long address, long words) => blocks.Any(b =>
        b.State != HeapBlockState.Free && b.Address == address && words >= 0 && words <= b.Words);

    /// <summary>
    /// Return the size of a validated live extent.
    /// </summary>
    public int GetSize(HeapHandle handle) => blocks[FindLive(handle)].Words;

    /// <summary>
    /// Retain a managed reference under the allocator's ownership rules.
    /// </summary>
    public void Retain(HeapHandle handle)
    {
        int index = FindLive(handle); var block = blocks[index];
        if (block.State == HeapBlockState.Managed)
            blocks[index] = block with { References = checked(block.References + 1) };
    }

    /// <returns>True only when this call reclaims the allocation.</returns>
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
    public IReadOnlyList<HeapBlockSnapshot> Snapshot() => Array.AsReadOnly(blocks.Select(b =>
        new HeapBlockSnapshot(b.Address, b.Words, b.State, b.References, b.Generation)).ToArray());

    /// <summary>
    /// Calculate free and live space, largest free block and lifetime statistics.
    /// </summary>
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
