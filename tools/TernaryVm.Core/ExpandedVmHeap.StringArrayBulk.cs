using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements bulk string-array operations and their child-reference ownership transactions.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // Temporary multiplicity-table diagnostic, independent of the scalar
    // growth and copy/release schemas. Never authoritative heap state.
    internal int ManagedStringArrayBulkScratchPeakEntries { get; private set; }

    // H1 host experiment only. The harness owns a fresh, single-site image.
    // No guest instruction or ordinary machine enables the experiment.
    internal sealed class FirstGrowthTrial(int batch, int target)
    {
        internal int Batch { get; } = batch;
        internal int Target { get; } = target;
        internal bool Attempted { get; set; }
        internal bool Accepted { get; set; }
        internal string? Rejection { get; set; }
    }

    internal FirstGrowthTrial? ResearchFirstGrowth { get; set; }

    // The caller has checked the required length against the managed limit.
    internal static IEnumerable<int> ManagedStringArrayBulkCandidates(int capacity, int required, long policy)
    {
        if (required <= capacity || required > MaximumManagedStringArrayCapacity ||
            policy is < -1 or > 3 || policy == 0) yield break;
        int previous = -1;
        foreach (int factor in policy == -1 ? new[] { 3, 2, 1 } : new[] { (int)policy })
        {
            long geometric = factor == 1 ? (3L * capacity + 1) / 2 : (long)factor * capacity;
            int candidate = (int)Math.Min(MaximumManagedStringArrayCapacity, Math.Max(required, geometric));
            if (candidate == previous) continue;
            previous = candidate;
            yield return candidate;
        }
    }

    // Validate every transferred or borrowed nonzero incoming slot and
    // aggregate duplicates by full generation-tagged child identity.
    private TernaryVmTrap? PlanBulkEdges(StringArrayCopySpan span, bool retain,
        out Dictionary<ExpandedVmHandle, int> multiplicities)
    {
        multiplicities = new();
        foreach (var (_, value) in NonzeroCopySpan(span, 0))
        {
            if (DescribeString(value, out var child) is { } bad) return bad;
            multiplicities[child.Handle] = checked(multiplicities.GetValueOrDefault(child.Handle) + 1);
            ManagedStringArrayBulkScratchPeakEntries = Math.Max(
                ManagedStringArrayBulkScratchPeakEntries, multiplicities.Count);
        }
        foreach (var (child, count) in multiplicities)
        {
            long current = ToInt64(Read(child, 0));
            if (current < count) return TernaryVmTrap.InvalidEncoding;
            if (retain && current > ExpandedVmOwnershipWord.MaximumCount - count)
                return TernaryVmTrap.ArithmeticOverflow;
        }
        return null;
    }

    /// <summary>
    /// Apply preflighted retain counts for each distinct child, including repeated
    /// references.
    /// </summary>
    private void RetainBulkEdges(Dictionary<ExpandedVmHandle, int> multiplicities)
    {
        foreach (var (child, count) in multiplicities)
        {
            var outcome = BalancedTernaryAlu.Run(AluOperation.Add, Read(child, 0), FromInt64(count));
            if (outcome is not IntegerOutcome integer || !ExpandedVmOwnershipWord.IsLiveCount(integer.Value))
                throw new InvalidOperationException("Preflighted bulk retain failed.");
            Write(child, 0, integer.Value);
        }
    }

    // The caller enumerates increasing destination addresses. Page residency
    // is inspected, not changed. 'last' carries the final staged page into
    // the append pass so a shared cold page is never charged twice.
    private int CountBulkColdPages(int start, StringArrayCopySpan span, ref int last)
    {
        int cold = 0;
        foreach (var (index, _) in NonzeroCopySpan(span, 0))
        {
            int address = start + index, page = address / Width;
            if (page == last) continue;
            last = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident) cold++;
        }
        return cold;
    }

    /// <summary>
    /// Prepare a string-array relocation and report cold-page requirements, reclaimed frames
    /// and failure phase.
    /// </summary>
    private bool PrepareBulkGrowth(ExpandedVmHandleAllocator.GrowthPlan plan,
        StringArrayDescriptor destination, StringArrayCopySpan incoming,
        out int cold, out int reclaimed, out string framePhase)
    {
        cold = reclaimed = 0;
        framePhase = "staging";
        // Stage header and original prefix while the old parent still exists.
        // As with scalar growth, no staging page can borrow a source frame.
        int last = -1, staging = 0;
        for (int offset = 0; offset < ManagedStringArrayHeaderWords; offset++)
        {
            int address = plan.Destination + offset, page = address / Width;
            if (page == last) continue;
            last = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident) staging++;
        }
        var prefix = new StringArrayCopySpan(plan.Source + ManagedStringArrayHeaderWords, destination.Length);
        staging += CountBulkColdPages(plan.Destination + ManagedStringArrayHeaderWords, prefix, ref last);
        cold = staging;
        if (staging > FreeFrames) return false;

        // Append can occur after detachment. The full new extent becomes an
        // owner before detach, so pages overlapping it cannot fund append.
        int append = CountBulkColdPages(plan.Destination + ManagedStringArrayHeaderWords + destination.Length,
            incoming, ref last);
        int available = FreeFrames - staging;
        if (append > available)
        {
            int firstDest = plan.Destination / Width;
            int lastDest = (plan.Destination + plan.DestinationWords - 1) / Width;
            int lastSource = (plan.Source + plan.SourceWords - 1) / Width;
            for (int page = plan.Source / Width; page <= lastSource && available < append; page++)
                if ((page < firstDest || page > lastDest) && owners[page] == 1 &&
                    memory.Lookup(page * Width).State == ExpandedVmPageState.Resident)
                    available++;
            if (append > available)
            {
                framePhase = "append";
                cold = staging + append;
                reclaimed = available - (FreeFrames - staging);
                return false;
            }
        }

        // Commit prefix relocation. Do not retain any old destination edge.
        AttachRange(plan.Destination, plan.DestinationWords);
        int before = memory.ResidentPages;
        for (int offset = 0; offset < ManagedStringArrayHeaderWords; offset++)
            memory.Write(plan.Destination + offset, offset == 2
                ? FromInt64(plan.DestinationWords - ManagedStringArrayHeaderWords)
                : memory.Read(plan.Source + offset));
        foreach (var (index, value) in NonzeroCopySpan(prefix, 0))
            memory.Write(plan.Destination + ManagedStringArrayHeaderWords + index, value);
        ResidentPages += memory.ResidentPages - before;
        GrowthMetrics?.Observe(LiveWords, memory.AllocatedFrames);
        return true;
    }

    // Heap-only entry. Borrow both parents. A successful mutation changes
    // the destination's length once, with the incoming length captured before
    // growth; source/destination equality needs no separate snapshot object.
    internal TernaryVmTrap? PushManyManagedStrings(TritNumber reference, TritNumber source, long policy)
    {
        if (policy is < -1 or > 3) return TernaryVmTrap.InvalidSystemCall;
        if (DescribeManagedStringArray(reference, out var destination) is { } fault) return fault;
        if (DescribeManagedStringArray(source, out var incoming) is { } bad) return bad;
        return PushManyManagedStrings(destination, incoming, policy);
    }

    /// <summary>
    /// Validate and append all incoming string slots, retaining child edges before publishing
    /// the expanded length.
    /// </summary>
    private TernaryVmTrap? PushManyManagedStrings(StringArrayDescriptor destination,
        StringArrayDescriptor incoming, long policy)
    {
        if (incoming.Length == 0)
        {
            if (GrowthMetrics is { } emptyMetrics) emptyMetrics.ManagedStringArrayBulkPushSuccesses++;
            return null;
        }
        long required = (long)destination.Length + incoming.Length;
        if (required > destination.Capacity && (destination.FixedCapacity || policy == 0))
            return TernaryVmTrap.IndexOutOfBounds;
        if (required > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;

        // The old inactive slots that will be overwritten must be zero.
        int oldSpare = Math.Min(incoming.Length, destination.Capacity - destination.Length);
        if (NonzeroCopySpan(CopySpan(destination, destination.Length, oldSpare), 0).Any())
            return TernaryVmTrap.InvalidEncoding;

        var span = CopySpan(incoming, 0, incoming.Length);
        if (PlanBulkEdges(span, true, out var multiplicities) is { } invalid) return invalid;

        if (required <= destination.Capacity)
        {
            int lengthAddress = handles.Resolve(destination.Handle, 1);
            int last = lengthAddress / Width;
            int frames = memory.Lookup(lengthAddress).State == ExpandedVmPageState.Resident ? 0 : 1;
            frames += CountBulkColdPages(handles.Resolve(destination.Handle,
                ManagedStringArrayHeaderWords + destination.Length), span, ref last);
            if (frames > FreeFrames) return ArrayPressure("inPlace", 0, frames);
        }
        else
        {
            int oldStart = handles.Resolve(destination.Handle, 0);
            bool moved = false, earlierRejected = false;
            int lastWords = 0, cold = 0, reclaimed = 0;
            string phase = "relocate", framePhase = "staging";
            var candidates = ManagedStringArrayBulkCandidates(destination.Capacity, (int)required, policy);
            var trial = ResearchFirstGrowth;
            bool exact = trial is { Attempted: false } && policy == -1 &&
                destination.Capacity == 0 && incoming.Length == trial.Batch &&
                trial.Target > required && trial.Target <= MaximumManagedStringArrayCapacity;
            if (exact)
            {
                // Zero capacity makes the ordinary list a singleton (required).
                // On rejection its original first-fit attempt still runs.
                trial!.Attempted = true;
                candidates = candidates.Prepend(trial!.Target);
            }
            foreach (int capacity in candidates)
            {
                var growthMetrics = GrowthMetrics;
                if (growthMetrics is not null) growthMetrics.ManagedStringArrayBulkCandidateAttempts++;
                int words = ManagedStringArrayHeaderWords + capacity;
                bool enteredPrepare = false;
                if (!handles.TryRelocateForGrowth(destination.Handle, words, plan =>
                {
                    enteredPrepare = true;
                    return PrepareBulkGrowth(plan, destination, span, out cold, out reclaimed, out framePhase);
                }))
                {
                    if (growthMetrics is not null)
                    {
                        if (enteredPrepare) growthMetrics.ManagedStringArrayBulkPhysicalRejects++;
                        else growthMetrics.ManagedStringArrayBulkLogicalRejects++;
                    }
                    if (exact && capacity == trial!.Target)
                        trial!.Rejection = enteredPrepare ? framePhase : "extent";
                    lastWords = words;
                    phase = enteredPrepare ? framePhase : "relocate";
                    earlierRejected = true;
                    continue;
                }
                if (exact && capacity == trial!.Target) trial!.Accepted = true;
                sizes[destination.Handle] = words;
                DetachRange(oldStart, ManagedStringArrayHeaderWords + destination.Capacity);
                if (growthMetrics is not null)
                {
                    growthMetrics.ManagedStringArrayBulkRelocations++;
                    growthMetrics.ManagedStringArrayBulkReplacementWords += words;
                    if (earlierRejected) growthMetrics.ManagedStringArrayBulkFallbackRelocations++;
                }
                moved = true;
                break;
            }
            if (!moved) return phase == "relocate"
                ? ArrayPressure(phase, lastWords)
                : ArrayPressure(phase, lastWords, cold, reclaimed);
            // If self-appending, the original prefix now resides at the
            // replacement address. Its length is still the captured length.
            if (incoming.Handle == destination.Handle) span = CopySpan(incoming, 0, incoming.Length);
        }

        // All ownership and physical writes have been preflighted.
        // No new child count can need a frame: all counts were positive.
        RetainBulkEdges(multiplicities);
        foreach (var (index, value) in NonzeroCopySpan(span, 0))
            Write(destination.Handle, ManagedStringArrayHeaderWords + destination.Length + index, value);
        Write(destination.Handle, 1, FromInt64(required));
        if (GrowthMetrics is { } pushMetrics) pushMetrics.ManagedStringArrayBulkPushSuccesses++;
        return null;
    }

    // Transfer suffix obligations into a fresh parent. No retain/release
    // arithmetic, even at maximum child count. The source capacity and
    // signed tag are unchanged. Count zero still allocates a distinct parent.
    internal TernaryVmTrap? PopManyManagedStrings(TritNumber reference, long count, out TritNumber result)
    {
        result = Zero;
        if (DescribeManagedStringArray(reference, out var source) is { } fault) return fault;
        if (count < 0 || count > source.Length) return TernaryVmTrap.IndexOutOfBounds;
        int length = (int)count, remaining = source.Length - length;
        var suffix = CopySpan(source, remaining, length);
        if (PlanBulkEdges(suffix, false, out _) is { } bad) return bad;

        if (!handles.TryPeekAllocation(ManagedStringArrayHeaderWords + length, out int start))
            return ArrayPressure("pop", ManagedStringArrayHeaderWords + length);
        int frames = 0, last = -1;
        for (int offset = 0; offset < ManagedStringArrayHeaderWords; offset++)
        {
            if (length == 0 && offset is 1 or 2) continue;
            int address = start + offset, page = address / Width;
            if (page == last) continue;
            last = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident) frames++;
        }
        frames += CountBulkColdPages(start + ManagedStringArrayHeaderWords, suffix, ref last);
        if (frames > FreeFrames) return ArrayPressure("pop", ManagedStringArrayHeaderWords + length, frames);

        var target = AllocatePreflightedStringArray(start, length, length, false);
        foreach (var (index, value) in NonzeroCopySpan(suffix, 0))
        {
            Write(target, ManagedStringArrayHeaderWords + index, value);
            // A nonzero source slot is already resident. Clear it without
            // releasing its child; the new slot has inherited the obligation.
            Write(source.Handle, ManagedStringArrayHeaderWords + remaining + index, Zero);
        }
        if (length != 0) Write(source.Handle, 1, FromInt64(remaining));
        (managedStringArrays ??= new()).Add(target);
        result = target.Pack();
        if (GrowthMetrics is { } popMetrics) popMetrics.ManagedStringArrayBulkPopSuccesses++;
        return null;
    }
}
