using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements shallow copies and concatenation of managed string arrays while preserving
/// child ownership.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // Separate from the final-release scratch high water. Diagnostic only:
    // one entry per distinct copied nonzero child, not bytes/model words.
    internal int ManagedStringArrayCopyScratchPeakEntries { get; private set; }

    // Absolute addresses are private to the synchronous copy transaction.
    // A zero-length range may start one-past its parent extent.
    private readonly record struct StringArrayCopySpan(int Start, int Length);

    /// <summary>
    /// Represent a checked range of string slots for a projected copy.
    /// </summary>
    private StringArrayCopySpan CopySpan(StringArrayDescriptor array, int start, int length) =>
        new(handles.Resolve(array.Handle, 0) + ManagedStringArrayHeaderWords + start, length);

    // Explicit copy preserves both capacity and signed policy, not parent
    // count. The destination acquires its own count-one identity.
    internal TernaryVmTrap? CopyManagedStringArray(TritNumber reference, out TritNumber result)
    {
        result = Zero;
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        var copyFault = CopyStringArraySpans(CopySpan(array, 0, array.Length), default,
            array.Capacity, array.FixedCapacity, out result);
        if (copyFault is null && SnapshotWork is { } work) work.EagerCopies++;
        return copyFault;
    }

    // Start/count match mem.slice and HSTRSLICE. Source start/end syntax
    // will be converted by the compiler. Even an empty slice is an object.
    internal TernaryVmTrap? SliceManagedStringArray(TritNumber reference, long start, long count, out TritNumber result)
    {
        result = Zero;
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        if (start < 0 || count < 0 || start > array.Length || count > array.Length - start)
            return TernaryVmTrap.IndexOutOfBounds;
        return CopyStringArraySpans(CopySpan(array, (int)start, (int)count), default,
            (int)count, false, out result);
    }

    /// <summary>
    /// Construct a new managed array containing the left and right string sequences in order.
    /// </summary>
    internal TernaryVmTrap? ConcatManagedStringArrays(TritNumber left, TritNumber right, out TritNumber result)
    {
        result = Zero;
        if (DescribeManagedStringArray(left, out var a) is { } leftFault) return leftFault;
        if (DescribeManagedStringArray(right, out var b) is { } rightFault) return rightFault;
        long length = (long)a.Length + b.Length;
        if (length > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;
        return CopyStringArraySpans(CopySpan(a, 0, a.Length), CopySpan(b, 0, b.Length),
            (int)length, false, out result);
    }

    /// <summary>
    /// Enumerate only nonzero child references in a copy span at their destination-relative
    /// offsets.
    /// </summary>
    private IEnumerable<(int Index, TritNumber Value)> NonzeroCopySpan(StringArrayCopySpan span, int resultOffset)
    {
        int end = span.Start + span.Length;
        for (int address = span.Start; address < end; )
        {
            int next = Math.Min(end, (address / Width + 1) * Width);
            if (memory.Lookup(address).State == ExpandedVmPageState.Resident)
                for (int word = address; word < next; word++)
                {
                    var value = memory.Read(word);
                    if (SnapshotWork is { } work) work.CopyScanReads++;
                    if (!Zero.Equals(value))
                        yield return (resultOffset + word - span.Start, value);
                }
            address = next;
        }
    }

    // Destination indices are strictly increasing, even if the source
    // spans alias or are in reverse physical address order.
    private IEnumerable<(int Index, TritNumber Value)> NonzeroCopySlots(
        StringArrayCopySpan first, StringArrayCopySpan second)
    {
        foreach (var slot in NonzeroCopySpan(first, 0)) yield return slot;
        foreach (var slot in NonzeroCopySpan(second, first.Length)) yield return slot;
    }

    /// <summary>
    /// Preflight storage and child-retain multiplicities, then construct an independent array
    /// from two spans.
    /// </summary>
    private TernaryVmTrap? CopyStringArraySpans(StringArrayCopySpan first, StringArrayCopySpan second,
        int capacity, bool fixedCapacity, out TritNumber result)
    {
        result = Zero;
        int length = first.Length + second.Length;

        // Pass 1: validate descriptors and aggregate all prospective new
        // edges. The table cannot exceed the distinct live managed strings
        // (or installed nonzero source words). Do not reserve by capacity.
        // It contains multiplicities only, never authoritative counts.
        var multiplicities = new Dictionary<ExpandedVmHandle, int>();
        foreach (var (_, value) in NonzeroCopySlots(first, second))
        {
            if (DescribeString(value, out var child) is { } fault) return fault;
            multiplicities[child.Handle] = checked(multiplicities.GetValueOrDefault(child.Handle) + 1);
            ManagedStringArrayCopyScratchPeakEntries = Math.Max(ManagedStringArrayCopyScratchPeakEntries,
                multiplicities.Count);
        }
        foreach (var (child, count) in multiplicities)
            if (ToInt64(Read(child, 0)) > ExpandedVmOwnershipWord.MaximumCount - count)
                return TernaryVmTrap.ArithmeticOverflow;

        // Pass 2: read-only first-fit probe and exact destination residency
        // check. No source is freed by copying, so its frames cannot fund
        // this transaction. Initial zero words need no physical backing.
        int words = ManagedStringArrayHeaderWords + capacity;
        if (!handles.TryPeekAllocation(words, out int start))
            return ArrayPressure("copySpan", words);
        int frames = 0, lastPage = -1;
        // Account for a page touched by the projected array initialization.
        void CountPage(int offset)
        {
            int address = start + offset;
            int page = address / Width;
            if (page == lastPage) return;
            lastPage = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident) frames++;
        }
        for (int offset = 0; offset < ManagedStringArrayHeaderWords; offset++)
        {
            if ((offset == 1 && length == 0) || (offset == 2 && capacity == 0)) continue;
            CountPage(offset);
            if (frames > FreeFrames && GrowthMetrics is null) return TernaryVmTrap.MemoryLimitExceeded;
        }
        foreach (var (index, _) in NonzeroCopySlots(first, second))
        {
            CountPage(ManagedStringArrayHeaderWords + index);
            if (frames > FreeFrames && GrowthMetrics is null) return TernaryVmTrap.MemoryLimitExceeded;
        }
        // Profiling continues the read-only scan to obtain exact cold-page demand.
        if (frames > FreeFrames) return ArrayPressure("copySpan", words, frames);

        // All modeled failure points have been checked; committing cannot
        // require another frame for any positive child count. No source
        // mutation (apart from the retained count words) or guest code
        // intervenes. Even shared source/destination pages keep disjoint
        // allocation extents. Never issue a handle on a rejected preflight.
        var target = AllocatePreflightedStringArray(start, length, capacity, fixedCapacity);
        foreach (var (child, count) in multiplicities)
        {
            var outcome = BalancedTernaryAlu.Run(AluOperation.Add, Read(child, 0), FromInt64(count));
            if (outcome is not IntegerOutcome integer || !ExpandedVmOwnershipWord.IsLiveCount(integer.Value))
                throw new InvalidOperationException("Preflighted child retain failed.");
            Write(child, 0, integer.Value);
        }
        // Pass 3: copy only nonzero live handles. Initial spare slots or
        // empty source words remain zero; never read unused source cells.
        foreach (var (index, value) in NonzeroCopySlots(first, second))
        {
            Write(target, ManagedStringArrayHeaderWords + index, value);
            if (SnapshotWork is { } work) work.ConstructedSlots++;
        }
        (managedStringArrays ??= new()).Add(target);
        result = target.Pack();
        return null;
    }
}
