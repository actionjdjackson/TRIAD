namespace Triad.TernaryVm;

/// <summary>Host-side logical extent metadata; does not map pages or own payload RAM.</summary>
public sealed class ExpandedVmLogicalAllocator
{
    private readonly SortedDictionary<int, int> free = new();
    private readonly SortedDictionary<int, int> live = new();
    /// <summary>
    /// Inclusive beginning of the logical arena.
    /// </summary>
    public int Start { get; }
    /// <summary>
    /// Exclusive upper bound of the logical arena.
    /// </summary>
    public int EndExclusive { get; }
    /// <summary>
    /// Total logical word capacity, independent of physical residency.
    /// </summary>
    public int CapacityWords => EndExclusive - Start;
    /// <summary>
    /// Total committed logical words in live extents.
    /// </summary>
    public int LiveWords { get; private set; }
    /// <summary>
    /// Total free logical words, including separate fragments.
    /// </summary>
    public int FreeWords => CapacityWords - LiveWords;
    /// <summary>
    /// Size in words of the largest free interval, or zero if full.
    /// </summary>
    public int LargestFreeExtent => free.Count == 0 ? 0 : free.Values.Max();
    /// <summary>
    /// Number of disjoint coalesced free intervals.
    /// </summary>
    public int FreeExtentCount => free.Count;
    /// <summary>
    /// Number of live allocated intervals.
    /// </summary>
    public int LiveExtentCount => live.Count;

    /// <summary>
    /// Initialize a bounded logical word partition with one free extent and no live
    /// allocations.
    /// </summary>
    /// <param name="start">Inclusive logical word boundary.</param>
    /// <param name="endExclusive">Exclusive logical word boundary; an empty range is permitted.</param>
    /// <exception cref="ArgumentOutOfRangeException">Bounds are outside the logical geometry or reversed.</exception>
    public ExpandedVmLogicalAllocator(int start = 0, int endExclusive = ExpandedVmMemoryProfile.LogicalWords)
    {
        if (start < 0 || start > ExpandedVmMemoryProfile.LogicalWords)
            throw new ArgumentOutOfRangeException(nameof(start));
        if (endExclusive < start || endExclusive > ExpandedVmMemoryProfile.LogicalWords)
            throw new ArgumentOutOfRangeException(nameof(endExclusive));
        Start = start;
        EndExclusive = endExclusive;
        if (CapacityWords != 0) free.Add(start, CapacityWords);
    }

    // Read-only first-fit probe for synchronous allocation preflight.
    // TryAllocate keeps its existing hot path; no reservation is made here.
    /// <summary>
    /// Find the first free interval large enough for a request without reserving it.
    /// </summary>
    /// <param name="words">Positive requested word count.</param>
    /// <param name="address">Receives its logical base or -1.</param>
    /// <returns>True if a fitting extent exists.</returns>
    internal bool TryFindFirstFit(int words, out int address)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        foreach (var extent in free)
        {
            if (extent.Value < words) continue;
            address = extent.Key;
            return true;
        }
        address = -1;
        return false;
    }

    // Simulate the ordered first-fit allocations against a private copy
    // of free extents. No live extent, page mapping or allocator counter
    // is touched. Retain exhausted entries at size zero to preserve order.
    /// <summary>
    /// Simulate ordered first-fit allocation on copied free intervals; no allocator state
    /// changes.
    /// </summary>
    /// <param name="wordCounts">Sequence of positive logical word counts.</param>
    /// <param name="starts">Receives predicted bases on success, empty on rejection.</param>
    /// <returns>True if all requests can fit in order.</returns>
    internal bool TryPlanAllocations(IReadOnlyList<int> wordCounts, out int[] starts)
    {
        starts = System.Array.Empty<int>();
        var shadow = free.Select(e => (Address: e.Key, Words: e.Value)).ToArray();
        var plan = new int[wordCounts.Count];
        for (int i = 0; i < wordCounts.Count; i++)
        {
            int words = wordCounts[i];
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
            int j = 0;
            while (j < shadow.Length && shadow[j].Words < words) j++;
            if (j == shadow.Length) return false;
            var extent = shadow[j];
            plan[i] = extent.Address;
            shadow[j] = (extent.Address + words, extent.Words - words);
        }
        starts = plan;
        return true;
    }

    /// <summary>
    /// Reserve the first fitting logical extent, splitting any unconsumed suffix.
    /// </summary>
    /// <param name="words">Positive requested word count.</param>
    /// <param name="address">Receives the allocated base, or -1 on exhaustion.</param>
    /// <returns>True if committed; false if no free interval is large enough.</returns>
    public bool TryAllocate(int words, out int address)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        address = -1;
        int size = 0;
        foreach (var extent in free)
        {
            if (extent.Value < words) continue;
            address = extent.Key;
            size = extent.Value;
            break;
        }
        if (address == -1) return false;
        free.Remove(address);
        if (size > words) free.Add(address + words, size - words);
        live.Add(address, words);
        LiveWords += words;
        return true;
    }

    /// <summary>
    /// Require an allocation's exact base and return its live word length.
    /// </summary>
    /// <param name="address">Exact logical base of a live allocation.</param>
    /// <returns>Allocation length in logical words.</returns>
    /// <exception cref="InvalidOperationException">Base is not live.</exception>
    public int GetSize(int address) => live.TryGetValue(address, out int words)
        ? words : throw new InvalidOperationException("Unknown allocation base.");

    /// <summary>
    /// Determine whether a word span lies entirely inside one live allocation.
    /// </summary>
    /// <param name="address">Candidate logical start address.</param>
    /// <param name="words">Requested span length in words.</param>
    /// <returns>True only when a positive span is wholly contained in one live allocation.</returns>
    public bool ContainsLiveSpan(int address, int words)
    {
        if (words <= 0 || address < Start || address >= EndExclusive) return false;
        foreach (var extent in live)
        {
            if (extent.Key > address) break;
            if ((long)address + words <= (long)extent.Key + extent.Value) return true;
        }
        return false;
    }

    // Return a live extent's suffix without moving its base or allocating
    // another extent. The retained prefix prevents left-side coalescing.
    /// <summary>
    /// Return a suffix to the free list and merge a free interval immediately to its right;
    /// preserve the retained prefix.
    /// </summary>
    /// <param name="address">Exact live extent base.</param>
    /// <param name="words">Positive new extent size strictly less than its old size.</param>
    /// <exception cref="ArgumentOutOfRangeException">Retained size is invalid.</exception>
    internal void Shrink(int address, int words)
    {
        int old = GetSize(address);
        if (words <= 0 || words >= old) throw new ArgumentOutOfRangeException(nameof(words));
        int end = address + old;
        int released = old - words;
        int freeWords = released;
        if (free.TryGetValue(end, out int right))
        {
            free.Remove(end);
            freeWords += right;
        }
        live[address] = words;
        free.Add(address + words, freeWords);
        LiveWords -= released;
    }

    /// <summary>
    /// Release a live logical extent and merge adjacent free intervals on either side.
    /// </summary>
    /// <param name="address">Exact logical base to release.</param>
    /// <exception cref="InvalidOperationException">No allocation exists at that base.</exception>
    public void Release(int address)
    {
        int words = GetSize(address);
        int baseAddress = address, size = words;
        int left = -1, right = -1;
        foreach (var extent in free)
        {
            if (extent.Key + extent.Value == address) left = extent.Key;
            if (extent.Key == address + words) right = extent.Key;
            if (extent.Key > address + words) break;
        }
        if (left != -1) { baseAddress = left; size += free[left]; free.Remove(left); }
        if (right != -1) { size += free[right]; free.Remove(right); }
        live.Remove(address);
        free.Add(baseAddress, size);
        LiveWords -= words;
    }

    /// <summary>
    /// Check that free and live extents exactly partition the range with no gaps, overlaps or
    /// adjacent free blocks.
    /// </summary>
    public void ValidateInvariants()
    {
        int cursor = Start, used = 0;
        bool previousFree = false;
        foreach (var extent in free.Select(e => (Address: e.Key, Words: e.Value, IsFree: true))
            .Concat(live.Select(e => (Address: e.Key, Words: e.Value, IsFree: false)))
            .OrderBy(e => e.Address))
        {
            if (extent.Address != cursor || extent.Words <= 0 || extent.Words > EndExclusive - cursor ||
                (previousFree && extent.IsFree))
                throw new InvalidOperationException("Invalid logical extent partition.");
            cursor += extent.Words;
            if (!extent.IsFree) used += extent.Words;
            previousFree = extent.IsFree;
        }
        if (cursor != EndExclusive || used != LiveWords)
            throw new InvalidOperationException("Invalid logical extent accounting.");
    }
}
