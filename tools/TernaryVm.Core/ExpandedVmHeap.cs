using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Single-threaded protected heap with demand-zero payload pages.</summary>
public sealed partial class ExpandedVmHeap
{
    private const int Width = ExpandedVmMemoryProfile.PageWords;
    private const int ArrayHeaderWords = ExpandedVmMemoryProfile.ArrayHeaderWords;
    private static readonly TritNumber Zero = TritNumber.Parse(new string('0', 27));
    private readonly ExpandedVmHandleAllocator handles;
    private readonly ExpandedVmMemory memory;
    private readonly Dictionary<ExpandedVmHandle, int> sizes = new();
    // Trusted allocation kind only, never a mirrored ownership count. The
    // modeled count word is authoritative; the raw profile has no kind set.
    private readonly HashSet<ExpandedVmHandle>? managedStrings;
    private readonly bool enableComplexArrayIdentities;
    private readonly Dictionary<int, int> owners = new();
    internal ExpandedVmGrowthMetrics? GrowthMetrics { get; set; }
    public int LiveCount => handles.LiveCount;
    public int LiveWords => handles.LiveWords;
    public int MappedPages => owners.Count;
    public int ResidentPages { get; private set; }
    // Capacity and page-table storage belong to the whole address space.
    public int FreeFrames => memory.FreeFrames;
    public int ReservedTableEntries => memory.ReservedTableEntries;

    public ExpandedVmHeap(int start = 0, int endExclusive = ExpandedVmMemoryProfile.LogicalWords,
        int identifierCount = ExpandedVmHandle.IdentifierCount, int generationLimit = ExpandedVmHandle.MaximumGeneration,
        bool enableStringOwnership = false)
        : this(new ExpandedVmMemory(), start, endExclusive, identifierCount, generationLimit, enableStringOwnership) { }

    internal ExpandedVmHeap(ExpandedVmMemory memory, ExpandedVmLayout layout, bool enableStringOwnership = false,
        bool enableComplexArrayIdentities = false)
        : this(memory, layout.HeapStart, layout.GuardStart,
            ExpandedVmHandle.IdentifierCount, ExpandedVmHandle.MaximumGeneration, enableStringOwnership, enableComplexArrayIdentities) { }

    internal ExpandedVmHeap(ExpandedVmMemory memory, int start, int endExclusive, int identifierCount, int generationLimit,
        bool enableStringOwnership, bool enableComplexArrayIdentities = false)
    {
        if (enableComplexArrayIdentities && !enableStringOwnership)
            throw new ArgumentException("Complex identities require protected ownership.", nameof(enableComplexArrayIdentities));
        this.memory = memory;
        this.enableComplexArrayIdentities = enableComplexArrayIdentities;
        if (enableStringOwnership) managedStrings = new();
        handles = new(start, endExclusive, identifierCount, generationLimit);
    }

    public bool TryAllocate(int words, out ExpandedVmHandle handle)
    {
        if (!handles.TryAllocate(words, out handle)) return false;
        AttachRange(handles.Resolve(handle, 0), words);
        sizes.Add(handle, words);
        SnapshotWork?.Allocate(words);
        GrowthMetrics?.Observe(LiveWords, memory.AllocatedFrames);
        return true;
    }

    private void AttachRange(int start, int words)
    {
        int last = (start + words - 1) / Width;
        for (int page = start / Width; page <= last; page++)
        {
            if (owners.TryGetValue(page, out int count)) owners[page] = count + 1;
            else { memory.Map(page * Width); owners.Add(page, 1); }
        }
    }

    public TritNumber Read(ExpandedVmHandle handle, int offset)
    {
        var value = memory.Read(handles.Resolve(handle, offset));
        SnapshotWork?.Read(offset);
        return value;
    }
    public bool TryWrite(ExpandedVmHandle handle, int offset, TritNumber value)
    {
        int address = handles.Resolve(handle, offset);
        // The machine is single-threaded. Only this write can change residency here.
        int before = memory.ResidentPages;
        if (!memory.TryWrite(address, value)) return false;
        SnapshotWork?.Write(offset);
        ResidentPages += memory.ResidentPages - before;
        GrowthMetrics?.Observe(LiveWords, memory.AllocatedFrames);
        return true;
    }

    public void Write(ExpandedVmHandle handle, int offset, TritNumber value)
    {
        if (!TryWrite(handle, offset, value))
            throw new InvalidOperationException("Physical frame pool exhausted.");
    }

    internal bool TryGetLiveHandle(TritNumber packed, out ExpandedVmHandle handle, out int words)
    {
        handle = default;
        words = 0;
        try { handle = ExpandedVmHandle.Unpack(packed); }
        catch (ArgumentOutOfRangeException) { return false; }

        // Match both identifier and generation before touching any page.
        return sizes.TryGetValue(handle, out words);
    }

    internal bool TryRelease(TritNumber packed)
    {
        if (!TryGetLiveHandle(packed, out var handle, out _) || IsManagedObject(handle)) return false;
        Release(handle);
        return true;
    }

    public void Release(ExpandedVmHandle handle)
    {
        if (IsManagedObject(handle))
            throw new InvalidOperationException("Managed objects require typed ownership release.");
        ReleaseExtent(handle);
    }

    private void ReleaseExtent(ExpandedVmHandle handle)
    {
        DetachRange(handles.Resolve(handle, 0), sizes[handle]);
        handles.Release(handle);
        SnapshotWork?.Release(sizes[handle]);
        sizes.Remove(handle);
        managedStrings?.Remove(handle);
        arrayIdentities?.Remove(handle);
        identityStorage?.Remove(handle);
        if (managedStringArrays?.Remove(handle) == true && GrowthMetrics is { } metrics)
            metrics.ManagedStringArrayParentReleases++;
    }

    internal bool IsManagedString(ExpandedVmHandle handle) => managedStrings?.Contains(handle) == true;
    internal bool IsManagedObject(ExpandedVmHandle handle) => IsManagedString(handle) || IsManagedStringArray(handle) ||
        arrayIdentities?.Contains(handle) == true || identityStorage?.ContainsKey(handle) == true;

    private void DetachRange(int start, int words)
    {
        int end = start + words;
        for (int page = start / Width; page <= (end - 1) / Width; page++)
        {
            int address = page * Width;
            if (owners[page] == 1)
            {
                int before = memory.ResidentPages;
                memory.Unmap(address);
                ResidentPages -= before - memory.ResidentPages;
                owners.Remove(page);
            }
            else
            {
                // Never allocate a frame just to clear an already-zero range.
                if (memory.Lookup(address).State == ExpandedVmPageState.Resident)
                    for (int word = Math.Max(start, address); word < Math.Min(end, address + Width); word++)
                    {
                        memory.Write(word, Zero);
                        if (SnapshotWork is { } work) work.ClearWrites++;
                    }
                owners[page]--;
            }
        }
    }

    // Shrink in place. A page containing any retained prefix still has
    // the same extent owner; clear only its freed suffix. Entire tail
    // pages lose one owner using the established range-release path.
    private void ShrinkIdentityBacking(ExpandedVmHandle handle, int words, int elementWords = 1)
    {
        int old = sizes[handle];
        int start = handles.Resolve(handle, 0);
        int tail = start + words, end = start + old;
        if (tail % Width != 0)
        {
            int next = Math.Min(end, (tail / Width + 1) * Width);
            if (memory.Lookup(tail).State == ExpandedVmPageState.Resident)
                for (int address = tail; address < next; address++)
                {
                    memory.Write(address, Zero);
                    if (SnapshotWork is { } work) work.ClearWrites++;
                }
            tail = next;
        }
        if (tail < end) DetachRange(tail, end - tail);
        handles.Shrink(handle, words);
        sizes[handle] = words;
        Write(handle, 2, TernaryVmInteger.FromInt64((words - (ArrayHeaderWords + 1)) / elementWords));
    }

    // HRESERVE validates the packed handle before entry. Null denotes success.
    internal TernaryVmTrap? ReserveArray(ExpandedVmHandle handle, long minimum, long expectedTag)
    {
        if (!sizes.TryGetValue(handle, out int words)) return TernaryVmTrap.MemoryBounds;
        if (IsManagedObject(handle)) return TernaryVmTrap.BufferTypeMismatch;
        if (words < ArrayHeaderWords) return TernaryVmTrap.InvalidAllocationSize;
        long tag = TernaryVmInteger.ToInt64(Read(handle, 2));
        if (((expectedTag is < 1 or > 31) && expectedTag != ExpandedVmMemoryProfile.CharArrayTag) ||
            (tag != expectedTag && tag != -expectedTag))
            return TernaryVmTrap.BufferTypeMismatch;

        long length = TernaryVmInteger.ToInt64(Read(handle, 0));
        long capacity = TernaryVmInteger.ToInt64(Read(handle, 1));
        if (capacity != words - ArrayHeaderWords || length < 0 || length > capacity || minimum < 0)
            return TernaryVmTrap.InvalidAllocationSize;
        if (minimum <= capacity)
        {
            if (GrowthMetrics is { } metrics) metrics.NoOps++;
            return null;
        }
        if (tag < 0) return TernaryVmTrap.IndexOutOfBounds;
        if (minimum > ExpandedVmMemoryProfile.MaximumSingleWordArrayCapacity)
            return TernaryVmTrap.MemoryLimitExceeded;

        int source = handles.Resolve(handle, 0);
        int newWords = (int)minimum + ArrayHeaderWords;
        if (!handles.TryRelocateForGrowth(handle, newWords, plan => PrepareArray(plan, (int)length)))
            return TernaryVmTrap.MemoryLimitExceeded;

        // Resolve now points to the replacement. Clean up by saved range only.
        sizes[handle] = newWords;
        DetachRange(source, words);
        return null;
    }

    private bool PrepareArray(ExpandedVmHandleAllocator.GrowthPlan plan, int length, bool adaptive = false,
        int headerWords = ArrayHeaderWords, bool appendRequiresFrame = true)
    {
        // Destination addresses increase monotonically, so each page is charged once.
        // Even a zero header store requires a frame. Do not borrow source frames.
        var adaptiveCounters = headerWords == ArrayHeaderWords ? AdaptiveMetrics : ManagedStringArrayAdaptiveMetrics;
        if (adaptive) adaptiveCounters?.ObserveStaging(LiveWords);
        else GrowthMetrics?.Observe(LiveWords, memory.AllocatedFrames);
        int remaining = FreeFrames;
        int lastPage = -1;
        foreach (var (address, _) in ArrayWrites(plan, length, false, adaptive, headerWords))
        {
            int page = address / Width;
            if (page == lastPage) continue;
            lastPage = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident && --remaining < 0)
            {
                if (adaptive && adaptiveCounters is { } rejected) rejected.StagingRejects++;
                return false;
            }
        }

        if (adaptive && appendRequiresFrame && remaining == 0 && !CanAppendAfterDetach(plan, length, lastPage, headerWords))
        {
            if (adaptiveCounters is { } rejected) rejected.AppendRejects++;
            return false;
        }

        // No guest code runs between passes. The disjoint ranges can share pages.
        AttachRange(plan.Destination, plan.DestinationWords);
        int before = memory.ResidentPages;
        foreach (var (address, value) in ArrayWrites(plan, length, true, adaptive, headerWords))
            memory.Write(address, value);
        if (adaptive) adaptiveCounters?.ObserveBeforeDetach(memory.AllocatedFrames);
        else if (GrowthMetrics is { } metrics)
        {
            metrics.Relocations++;
            metrics.LiveElementsRelocated += length;
            metrics.Observe(LiveWords, memory.AllocatedFrames);
        }
        ResidentPages += memory.ResidentPages - before;
        return true;
    }

    private IEnumerable<(int Address, TritNumber Value)> ArrayWrites(
        ExpandedVmHandleAllocator.GrowthPlan plan, int length, bool writing, bool adaptive, int headerWords)
    {
        int prefix = headerWords - ArrayHeaderWords;
        var adaptiveCounters = prefix == 0 ? AdaptiveMetrics : ManagedStringArrayAdaptiveMetrics;
        // Managed arrays move the count word unchanged. They move (rather
        // than copy/retire) each live child obligation with its raw handle.
        if (prefix != 0) yield return (plan.Destination, memory.Read(plan.Source));
        yield return (plan.Destination + prefix, memory.Read(plan.Source + prefix));
        yield return (plan.Destination + prefix + 1, TernaryVmInteger.FromInt64(plan.DestinationWords - headerWords));
        yield return (plan.Destination + prefix + 2, memory.Read(plan.Source + prefix + 2));

        int end = plan.Source + headerWords + length;
        for (int start = plan.Source + headerWords; start < end; )
        {
            int next = Math.Min(end, (start / Width + 1) * Width);
            if (memory.Lookup(start).State == ExpandedVmPageState.Resident)
            {
                for (int word = start; word < next; word++)
                {
                    var value = memory.Read(word);
                    if (adaptive)
                    {
                        if (adaptiveCounters is { } counters)
                        {
                            if (!writing) counters.PreflightReads++;
                            else
                            {
                                counters.CopyReads++;
                                if (!Zero.Equals(value)) counters.NonzeroCopies++;
                            }
                        }
                    }
                    else if (GrowthMetrics is { } metrics)
                    {
                        metrics.PayloadWordsExamined++;
                        if (writing && !Zero.Equals(value)) metrics.NonzeroPayloadWordsWritten++;
                    }
                    if (!Zero.Equals(value))
                        yield return (plan.Destination + (word - plan.Source), value);
                }
            }
            start = next;
        }
    }
}
