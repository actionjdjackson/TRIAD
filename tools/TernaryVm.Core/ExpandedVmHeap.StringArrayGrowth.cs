using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements managed string-array reserve and adaptive append operations.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    private const int MaximumManagedStringArrayCapacity =
        ExpandedVmMemoryProfile.LogicalWords - ManagedStringArrayHeaderWords;

    // Keep the original adaptive scalar-array research trace/schema separate.
    /// <summary>
    /// Optional host instrumentation for managed string-array adaptive pushes, separate from
    /// the raw array counters.
    /// </summary>
    internal ExpandedVmAdaptiveMetrics? ManagedStringArrayAdaptiveMetrics { get; set; }

    /// <summary>
    /// Enumerate supported capacity and factor candidates within the managed string-array
    /// representation.
    /// </summary>
    /// <param name="capacity">Current capacity in child slots.</param>
    /// <returns>Ordered capacity and factor pairs clamped to the smaller managed-array limit, with duplicate capacities removed.</returns>
    internal static IEnumerable<(int Capacity, int Factor)> ManagedStringArrayAdaptiveCandidates(int capacity)
    {
        // Same established order (3x, 2x, ceil(1.5x)), but the extra
        // ownership word reduces the logical cap by one. Deduplicate after
        // applying the stricter managed limit, not just the raw cap.
        int previous = -1;
        foreach (var (raw, factor) in AdaptiveCandidates(capacity))
        {
            int next = Math.Min(raw, MaximumManagedStringArrayCapacity);
            if (next <= capacity || next == previous) continue;
            previous = next;
            yield return (next, factor);
        }
    }

    // HSARESERVE implementation. Relocation has no effect on parent or child counts:
    // the replacement is the same object, not a second owner.
    /// <summary>
    /// Resolve the managed parent and reserve capacity by relocating the same object, without
    /// changing ownership counts.
    /// </summary>
    /// <param name="reference">Packed managed parent reference.</param>
    /// <param name="minimum">Minimum required capacity in child slots.</param>
    /// <returns>Null on success or validation, size, fixed-capacity or resource trap.</returns>
    internal TernaryVmTrap? ReserveManagedStringArray(TritNumber reference, long minimum)
    {
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return ReserveManagedStringArray(array, minimum);
    }

    /// <summary>
    /// Grow a validated string array to the requested minimum without adding elements or
    /// changing child ownership.
    /// </summary>
    /// <param name="array">Validated string-array descriptor.</param>
    /// <param name="minimum">Requested minimum capacity in child slots.</param>
    /// <returns>Null when sufficient or relocation commits, otherwise size, fixed-capacity or resource trap.</returns>
    private TernaryVmTrap? ReserveManagedStringArray(StringArrayDescriptor array, long minimum)
    {
        if (minimum < 0) return TernaryVmTrap.InvalidAllocationSize;
        if (minimum <= array.Capacity)
        {
            if (GrowthMetrics is { } metrics) metrics.NoOps++;
            return null;
        }
        if (array.FixedCapacity) return TernaryVmTrap.IndexOutOfBounds;
        if (minimum > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;

        int source = handles.Resolve(array.Handle, 0);
        int words = ManagedStringArrayHeaderWords + (int)minimum;
        if (!handles.TryRelocateForGrowth(array.Handle, words,
            plan => PrepareArray(plan, array.Length, headerWords: ManagedStringArrayHeaderWords)))
            return TernaryVmTrap.MemoryLimitExceeded;

        sizes[array.Handle] = words;
        DetachRange(source, ManagedStringArrayHeaderWords + array.Capacity);
        return null;
    }

    // HSAPUSHADAPT implementation. HSAAPPEND remains the separate
    // spare-capacity-only primitive.
    /// <summary>
    /// Attempt a managed string adaptive append and record the optional separate growth
    /// diagnostics.
    /// </summary>
    /// <param name="reference">Packed managed string-array parent reference.</param>
    /// <param name="value">Packed child reference to retain, or zero for empty.</param>
    /// <returns>Null on success or the append validation/capacity/count/resource trap.</returns>
    internal TernaryVmTrap? PushManagedStringAdaptive(TritNumber reference, TritNumber value)
    {
        var metrics = ManagedStringArrayAdaptiveMetrics;
        if (metrics is not null) metrics.Attempts++;
        var trap = PushManagedStringAdaptiveCore(reference, value);
        if (metrics is not null)
        {
            if (trap is not null) metrics.Failures++;
            else
            {
                metrics.AppendStores++;
                metrics.ObserveAfterAppend(memory.AllocatedFrames);
            }
        }
        return trap;
    }

    /// <summary>
    /// Resolve and validate a managed string array before entering adaptive append.
    /// </summary>
    /// <param name="reference">Packed managed parent reference.</param>
    /// <param name="value">Incoming packed child reference, or zero.</param>
    /// <returns>Null on success or the validation/append trap.</returns>
    private TernaryVmTrap? PushManagedStringAdaptiveCore(TritNumber reference, TritNumber value)
    {
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return PushManagedStringAdaptiveCore(array, value);
    }

    /// <summary>
    /// Validate the child reference, prepare any necessary relocation and append with
    /// ownership accounting.
    /// </summary>
    /// <param name="array">Validated parent descriptor.</param>
    /// <param name="value">Incoming child reference, or zero for empty.</param>
    /// <returns>Null on success or the capacity, ownership or resource trap; only the incoming edge adds to child ownership on growth.</returns>
    private TernaryVmTrap? PushManagedStringAdaptiveCore(StringArrayDescriptor array, TritNumber value)
    {
        if (array.Length < array.Capacity)
        {
            var result = AppendManagedStringWithinCapacity(array, value);
            if (result is null && ManagedStringArrayAdaptiveMetrics is { } metrics)
                metrics.SpareSuccesses++;
            return result;
        }
        if (array.FixedCapacity) return TernaryVmTrap.IndexOutOfBounds;

        // Plan the incoming child retain once, BEFORE reserving or moving.
        // Do not change a count if every growth candidate is rejected.
        if (PlanStringEdge(value, 1, out var child, out var retain) is { } bad) return bad;
        int source = handles.Resolve(array.Handle, 0);
        if (!TryGrowForAppend(array.Handle, source, array.Capacity, ManagedStringArrayHeaderWords,
            appendRequiresFrame: !Zero.Equals(value)))
            return TernaryVmTrap.MemoryLimitExceeded;

        // The shared relocation path preflighted backing for the header, all
        // nonzero live slots and the eventual nonzero append. A child's
        // positive count remains resident even if it shares a source page.
        // Existing child handles were moved as bits, so ONLY the new edge
        // is retained. Publish the new length last.
        CommitStringEdge(child, retain);
        WriteStringSlot(array.Handle, ManagedStringArrayHeaderWords + array.Length, value);
        Write(array.Handle, 1, FromInt64(array.Length + 1));
        return null;
    }
}
