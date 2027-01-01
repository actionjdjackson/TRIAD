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
    /// <summary>
    /// Optional host growth and resource diagnostics; null disables these observations.
    /// </summary>
    internal ExpandedVmGrowthMetrics? GrowthMetrics { get; set; }
    /// <summary>
    /// Number of currently live allocated handles, including internal managed objects.
    /// </summary>
    public int LiveCount => handles.LiveCount;
    /// <summary>
    /// Total logical extent words reserved by live heap allocations.
    /// </summary>
    public int LiveWords => handles.LiveWords;
    /// <summary>
    /// Number of distinct heap pages currently owned by at least one extent.
    /// </summary>
    public int MappedPages => owners.Count;
    /// <summary>
    /// Number of heap-owned pages with allocated resident frames.
    /// </summary>
    public int ResidentPages { get; private set; }
    // Capacity and page-table storage belong to the whole address space.
    /// <summary>
    /// Available physical frames in the entire shared address space.
    /// </summary>
    public int FreeFrames => memory.FreeFrames;
    /// <summary>
    /// Number of reserved page-table entries in shared memory.
    /// </summary>
    public int ReservedTableEntries => memory.ReservedTableEntries;

    /// <summary>
    /// Construct a standalone expanded heap over a fresh paged memory model with configurable
    /// handle limits and managed-object features.
    /// </summary>
    /// <param name="start">Inclusive logical start word address.</param>
    /// <param name="endExclusive">Exclusive logical end word address.</param>
    /// <param name="identifierCount">Number of distinct allocatable handle identifiers.</param>
    /// <param name="generationLimit">Maximum generation before an identifier is retired.</param>
    /// <param name="enableStringOwnership">Whether protected managed-string and related identity services are enabled.</param>
    /// <exception cref="ArgumentOutOfRangeException">Heap range, identifier count or generation limit is invalid.</exception>
    public ExpandedVmHeap(int start = 0, int endExclusive = ExpandedVmMemoryProfile.LogicalWords,
        int identifierCount = ExpandedVmHandle.IdentifierCount, int generationLimit = ExpandedVmHandle.MaximumGeneration,
        bool enableStringOwnership = false)
        : this(new ExpandedVmMemory(), start, endExclusive, identifierCount, generationLimit, enableStringOwnership) { }

    /// <summary>
    /// Construct an expanded heap within the heap and guard boundaries of a machine's shared
    /// memory layout.
    /// </summary>
    /// <param name="memory">Shared page and frame memory model.</param>
    /// <param name="layout">Machine layout defining the inclusive heap start and exclusive guard start.</param>
    /// <param name="enableStringOwnership">Whether managed-object ownership is enabled.</param>
    /// <param name="enableComplexArrayIdentities">Whether complex paired-word identity arrays are enabled.</param>
    internal ExpandedVmHeap(ExpandedVmMemory memory, ExpandedVmLayout layout, bool enableStringOwnership = false,
        bool enableComplexArrayIdentities = false)
        : this(memory, layout.HeapStart, layout.GuardStart,
            ExpandedVmHandle.IdentifierCount, ExpandedVmHandle.MaximumGeneration, enableStringOwnership, enableComplexArrayIdentities) { }

    /// <summary>
    /// Initialize handle allocation, page ownership and optional trusted managed-object kind
    /// tracking.
    /// </summary>
    /// <param name="memory">Shared page and frame memory model.</param>
    /// <param name="start">Inclusive heap start word address.</param>
    /// <param name="endExclusive">Exclusive heap end word address.</param>
    /// <param name="identifierCount">Number of allocatable handle identifiers.</param>
    /// <param name="generationLimit">Maximum generation before retirement.</param>
    /// <param name="enableStringOwnership">Whether to enable managed string ownership tracking.</param>
    /// <param name="enableComplexArrayIdentities">Whether to enable complex identity backing kinds; requires ownership support.</param>
    /// <exception cref="ArgumentException">Complex identities are enabled without protected ownership.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Heap range, identifier count or generation limit is invalid.</exception>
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

    /// <summary>
    /// Reserve a logical extent and attach demand-zero pages without requiring every page to
    /// be resident.
    /// </summary>
    /// <param name="words">Positive requested logical extent size in words.</param>
    /// <param name="handle">Receives a new generation-qualified handle when successful.</param>
    /// <returns>True when logical storage and an identifier are reserved; false on resource exhaustion.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Requested word count is not positive.</exception>
    public bool TryAllocate(int words, out ExpandedVmHandle handle)
    {
        if (!handles.TryAllocate(words, out handle)) return false;
        AttachRange(handles.Resolve(handle, 0), words);
        sizes.Add(handle, words);
        SnapshotWork?.Allocate(words);
        GrowthMetrics?.Observe(LiveWords, memory.AllocatedFrames);
        return true;
    }

    /// <summary>
    /// Attach each covered page and increment its extent ownership count, mapping previously
    /// unused pages.
    /// </summary>
    /// <param name="start">First logical word address of the new extent.</param>
    /// <param name="words">Number of contiguous words in the extent.</param>
    private void AttachRange(int start, int words)
    {
        int last = (start + words - 1) / Width;
        for (int page = start / Width; page <= last; page++)
        {
            if (owners.TryGetValue(page, out int count)) owners[page] = count + 1;
            else { memory.Map(page * Width); owners.Add(page, 1); }
        }
    }

    /// <summary>
    /// Resolve a live handle and bounded word offset and read its payload.
    /// </summary>
    /// <param name="handle">Live generation-qualified extent handle.</param>
    /// <param name="offset">Zero-based offset in words within the extent.</param>
    /// <returns>Stored word, or zero from a mapped nonresident page.</returns>
    /// <exception cref="InvalidOperationException">Handle is invalid or stale, or its page is unmapped.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Offset is outside the extent.</exception>
    public TritNumber Read(ExpandedVmHandle handle, int offset)
    {
        var value = memory.Read(handles.Resolve(handle, offset));
        SnapshotWork?.Read(offset);
        return value;
    }
    /// <summary>
    /// Attempt a bounded protected write and report whether resident storage could be
    /// obtained.
    /// </summary>
    /// <param name="handle">Live generation-qualified extent handle.</param>
    /// <param name="offset">Zero-based word offset within the allocated extent.</param>
    /// <param name="value">Word value to store.</param>
    /// <returns>True after the write; false when no needed frame is available.</returns>
    /// <exception cref="InvalidOperationException">Handle is invalid or stale, or its page is unmapped.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Offset is outside the extent.</exception>
    /// <exception cref="ArgumentException">Value width is not 27 trits.</exception>
    /// <exception cref="ArgumentNullException">Value is null.</exception>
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

    /// <summary>
    /// Write a checked protected word and fail if the underlying memory cannot supply
    /// storage.
    /// </summary>
    /// <param name="handle">Live generation-qualified extent handle.</param>
    /// <param name="offset">Zero-based word offset within the allocated extent.</param>
    /// <param name="value">Word value to store.</param>
    /// <exception cref="InvalidOperationException">The frame pool cannot satisfy the write, the page is unmapped or the handle is invalid or stale.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Offset is outside the extent.</exception>
    /// <exception cref="ArgumentException">Value width is not 27 trits.</exception>
    /// <exception cref="ArgumentNullException">Value is null.</exception>
    public void Write(ExpandedVmHandle handle, int offset, TritNumber value)
    {
        if (!TryWrite(handle, offset, value))
            throw new InvalidOperationException("Physical frame pool exhausted.");
    }

    /// <summary>
    /// Decode a packed reference and look up the matching live generation and extent size.
    /// </summary>
    /// <param name="packed">Packed generation-qualified reference word.</param>
    /// <param name="handle">Receives the decoded handle on lookup; use only on success.</param>
    /// <param name="words">Receives the live extent size in words on success.</param>
    /// <returns>True for a decodable reference with a matching live allocation.</returns>
    internal bool TryGetLiveHandle(TritNumber packed, out ExpandedVmHandle handle, out int words)
    {
        handle = default;
        words = 0;
        try { handle = ExpandedVmHandle.Unpack(packed); }
        catch (ArgumentOutOfRangeException) { return false; }

        // Match both identifier and generation before touching any page.
        return sizes.TryGetValue(handle, out words);
    }

    /// <summary>
    /// Attempt to resolve and release an eligible packed raw heap reference.
    /// </summary>
    /// <param name="packed">Packed raw heap reference.</param>
    /// <returns>True when a live raw extent is released; false for invalid or managed references.</returns>
    internal bool TryRelease(TritNumber packed)
    {
        if (!TryGetLiveHandle(packed, out var handle, out _) || IsManagedObject(handle)) return false;
        Release(handle);
        return true;
    }

    /// <summary>
    /// Release a live raw heap extent, rejecting managed objects that require typed ownership
    /// release.
    /// </summary>
    /// <param name="handle">Live raw extent handle.</param>
    /// <exception cref="InvalidOperationException">The handle identifies a managed object requiring typed ownership release, or is stale.</exception>
    public void Release(ExpandedVmHandle handle)
    {
        if (IsManagedObject(handle))
            throw new InvalidOperationException("Managed objects require typed ownership release.");
        ReleaseExtent(handle);
    }

    /// <summary>
    /// Reclaim an extent and remove its associated handle and kind metadata.
    /// </summary>
    /// <param name="handle">Live handle whose ownership obligations have already been retired.</param>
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

    /// <summary>
    /// Identify trusted managed string extents.
    /// </summary>
    /// <param name="handle">Generation-qualified handle to examine.</param>
    /// <returns>True when registered as a managed string.</returns>
    internal bool IsManagedString(ExpandedVmHandle handle) => managedStrings?.Contains(handle) == true;
    /// <summary>
    /// Identify protected managed objects that cannot be treated as raw heap storage.
    /// </summary>
    /// <param name="handle">Generation-qualified handle to examine.</param>
    /// <returns>True if any protected managed kind registry recognizes it.</returns>
    internal bool IsManagedObject(ExpandedVmHandle handle) => IsManagedString(handle) || IsManagedStringArray(handle) ||
        arrayIdentities?.Contains(handle) == true || identityStorage?.ContainsKey(handle) == true;

    /// <summary>
    /// Drop per-page extent ownership and unmap pages that have no remaining owner.
    /// </summary>
    /// <param name="start">First logical word address of the relinquished range.</param>
    /// <param name="words">Number of contiguous words relinquished.</param>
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
    /// <summary>
    /// Shrink the exclusive backing's logical extent and clear its freed suffix without
    /// materializing zero pages; update capacity after reclaiming tail storage.
    /// </summary>
    /// <param name="handle">Live backing handle being shrunk.</param>
    /// <param name="words">New total extent size in words, including the header.</param>
    /// <param name="elementWords">Words per element used to convert retained payload size into capacity.</param>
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
    /// <summary>
    /// Reserve at least the requested raw single-word array capacity, preserving the handle and
    /// relocating only when needed.
    /// </summary>
    /// <param name="handle">Live raw array handle.</param>
    /// <param name="minimum">Requested minimum capacity in logical elements.</param>
    /// <param name="expectedTag">Expected positive element tag.</param>
    /// <returns>Null on success, otherwise reference, shape, type, capacity or resource trap.</returns>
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

    /// <summary>
    /// Preflight and stage array relocation with sparse payload copying and frame-budget
    /// checks.
    /// </summary>
    /// <param name="plan">Reserved relocation plan with disjoint source and destination ranges.</param>
    /// <param name="length">Number of live single-word elements to preserve.</param>
    /// <param name="adaptive">Whether to charge adaptive counters and check append backing.</param>
    /// <param name="headerWords">Header size in words, including ownership prefix for managed arrays.</param>
    /// <param name="appendRequiresFrame">Whether an adaptive append must be able to materialize its payload page.</param>
    /// <returns>True when destination writes are committed; false before attachment if frame preflight fails.</returns>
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

    /// <summary>
    /// Enumerate the metadata and nonzero payload writes needed to stage an array's
    /// relocation.
    /// </summary>
    /// <param name="plan">Source and destination word ranges from reserved relocation plan.</param>
    /// <param name="length">Number of live single-word elements to scan.</param>
    /// <param name="writing">Whether this enumeration is the commit pass rather than preflight; controls diagnostics.</param>
    /// <param name="adaptive">Whether to use adaptive rather than scalar reserve counters.</param>
    /// <param name="headerWords">Total header words including any ownership prefix.</param>
    /// <returns>Deferred ordered destination address and word pairs for header stores and nonzero resident payload copies.</returns>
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
