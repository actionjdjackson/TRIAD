using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    internal ExpandedVmAdaptiveMetrics? AdaptiveMetrics { get; set; }
    // Host-only research control; null preserves the production candidate order.
    internal Func<int, IEnumerable<(int Capacity, int Factor)>>? ResearchCandidates { get; set; }

    // Test diagnostic, never on the allocation path.
    internal void ValidateAllocationInvariants()
    {
        handles.ValidateInvariants();
        if (sizes.Count != handles.LiveCount || sizes.Values.Sum() != handles.LiveWords)
            throw new InvalidOperationException("Heap and handle sizes disagree.");
        var expected = new Dictionary<int, int>();
        foreach (var (handle, words) in sizes)
        {
            int start = handles.Resolve(handle, 0, words);
            for (int page = start / Width; page <= (start + words - 1) / Width; page++)
                expected[page] = expected.GetValueOrDefault(page) + 1;
        }
        int resident = 0;
        foreach (var (page, count) in expected)
        {
            var state = memory.Lookup(page * Width).State;
            if (state == ExpandedVmPageState.Unmapped || owners.GetValueOrDefault(page) != count)
                throw new InvalidOperationException("Inconsistent heap page ownership.");
            if (state == ExpandedVmPageState.Resident) resident++;
        }
        if (expected.Count != owners.Count || resident != ResidentPages)
            throw new InvalidOperationException("Inconsistent heap page counts.");
    }

    // Heap-only entry point. No guest dispatch until the experimental ABI is enabled.
    internal TernaryVmTrap? PushAdaptive(ExpandedVmHandle handle, long value, long expectedTag)
    {
        var counters = AdaptiveMetrics;
        if (counters != null) counters.Attempts++;
        var trap = PushAdaptiveCore(handle, value, expectedTag);
        if (counters != null)
        {
            if (trap != null) counters.Failures++;
            else
            {
                counters.AppendStores++;
                counters.ObserveAfterAppend(memory.AllocatedFrames);
            }
        }
        return trap;
    }

    private TernaryVmTrap? PushAdaptiveCore(ExpandedVmHandle handle, long value, long expectedTag)
    {
        if (!sizes.TryGetValue(handle, out int words)) return TernaryVmTrap.MemoryBounds;
        if (words < ArrayHeaderWords) return TernaryVmTrap.InvalidAllocationSize;
        long tag = ToInt64(Read(handle, 2));
        if (expectedTag is < 1 or > WordWidth || (tag != expectedTag && tag != -expectedTag))
            return TernaryVmTrap.BufferTypeMismatch;
        long rawLength = ToInt64(Read(handle, 0));
        int capacity = words - ArrayHeaderWords;
        if (ToInt64(Read(handle, 1)) != capacity || rawLength < 0 || rawLength > capacity)
            return TernaryVmTrap.InvalidAllocationSize;
        long max = MaximumForWidth((int)expectedTag);
        if (value < -max || value > max) return TernaryVmTrap.ArithmeticOverflow;

        int length = (int)rawLength;
        int source = handles.Resolve(handle, 0);
        if (length < capacity)
        {
            // A raw header may straddle pages with an implicit zero length.
            int payload = source + ArrayHeaderWords + length;
            int needed = memory.Lookup(payload).State == ExpandedVmPageState.Resident ? 0 : 1;
            if (source / Width != payload / Width &&
                memory.Lookup(source).State != ExpandedVmPageState.Resident) needed++;
            if (needed > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;
            if (AdaptiveMetrics is { } counters) counters.SpareSuccesses++;
        }
        else
        {
            if (tag < 0) return TernaryVmTrap.IndexOutOfBounds;
            if (!TryGrowForAppend(handle, source, capacity)) return TernaryVmTrap.MemoryLimitExceeded;
        }

        // Both writes have guaranteed backing. Publish the new length last.
        Write(handle, ArrayHeaderWords + length, FromInt64(value));
        Write(handle, 0, FromInt64(length + 1));
        return null;
    }

    internal static IEnumerable<(int Capacity, int Factor)> AdaptiveCandidates(int capacity) =>
        Triad.Architecture.AdaptiveArrayGrowth.Candidates(capacity);

    private bool TryGrowForAppend(ExpandedVmHandle handle, int source, int capacity)
    {
        var counters = AdaptiveMetrics;
        if (counters is { CaptureLayout: true })
        {
            counters.BeforeGrowthLargestFreeExtent = handles.LargestFreeExtent;
            var extents = sizes.Select(e => (Address: handles.Resolve(e.Key, 0), Words: e.Value))
                .OrderBy(e => e.Address);
            counters.BeforeGrowthLayout =
                $"sourceOffset={source - handles.LogicalStart}, liveWords={LiveWords}, " +
                $"freeWords={handles.LogicalFreeWords}, largestFree={handles.LargestFreeExtent}, " +
                $"residentHeapPages={ResidentPages}, freeFrames={FreeFrames}, " +
                "liveExtents=" + string.Join(";", extents.Select(e =>
                    $"{e.Address - handles.LogicalStart}:{e.Words}")) +
                ", heapPages=" + string.Join(";", owners.Keys.OrderBy(p => p).Select(p =>
                    $"{p}:{memory.Lookup(p * Width).State}"));
        }
        foreach (var (next, factor) in (ResearchCandidates?.Invoke(capacity) ?? AdaptiveCandidates(capacity)))
        {
            if (counters != null) counters.Candidates++;
            bool staged = false;
            int words = ArrayHeaderWords + next;
            if (!handles.TryRelocateForGrowth(handle, words, plan =>
            {
                staged = true;
                return PrepareArray(plan, capacity, adaptive: true);
            }))
            {
                if (!staged && counters != null) counters.LogicalRejects++;
                continue;
            }

            sizes[handle] = words;
            DetachRange(source, ArrayHeaderWords + capacity);
            counters?.Selected(factor, capacity);
            return true;
        }
        return false;
    }

    // Staging consumes the last free frame. Ordered writes end before the append
    // slot, so only the last staged page can already cover a cold append page.
    private bool CanAppendAfterDetach(ExpandedVmHandleAllocator.GrowthPlan plan, int length, int lastPage)
    {
        int append = plan.Destination + ArrayHeaderWords + length;
        if (append / Width == lastPage || memory.Lookup(append).State == ExpandedVmPageState.Resident)
            return true;

        int firstDest = plan.Destination / Width;
        int lastDest = (plan.Destination + plan.DestinationWords - 1) / Width;
        int lastSource = (plan.Source + plan.SourceWords - 1) / Width;
        for (int page = plan.Source / Width; page <= lastSource; page++)
        {
            if (page >= firstDest && page <= lastDest) continue;
            if (owners[page] == 1 && memory.Lookup(page * Width).State == ExpandedVmPageState.Resident)
                return true;
        }
        return false;
    }
}
