namespace Triad.TernaryVm;

/// <summary>
/// Expanded single-address-space reference: a 12-trit identifier and 15-trit generation,
/// separate from M1 protected tags.
/// </summary>
public readonly record struct ExpandedVmHandle(int Identifier, int Generation)
{
    public const int IdentifierCount = 531441;
    public const int MaximumGeneration = 14348906;
    /// <summary>
    /// Pack a validated identifier and generation into independently centered fields of a
    /// 27-trit word.
    /// </summary>
    public TritNumber Pack()
    {
        Validate();
        return TernaryVmInteger.FromInt64(Center(Generation, MaximumGeneration + 1) * IdentifierCount + Center(Identifier, IdentifierCount));
    }
    /// <summary>
    /// Represent an unsigned field in its centered balanced radix.
    /// </summary>
    private static long Center(int n, int radix) => n > radix / 2 ? n - radix : n;
    /// <summary>
    /// Decode the two centered fields and validate their permitted unsigned ranges; liveness
    /// is checked separately.
    /// </summary>
    public static ExpandedVmHandle Unpack(TritNumber word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Width != 27) throw new ArgumentException("Expected 27 trits.", nameof(word));
        long n = TernaryVmInteger.ToInt64(word);
        long id = n % IdentifierCount;
        if (id > IdentifierCount / 2) id -= IdentifierCount;
        if (id < -IdentifierCount / 2) id += IdentifierCount;
        long gen = (n - id) / IdentifierCount;
        var result = new ExpandedVmHandle((int)(id < 0 ? id + IdentifierCount : id), (int)(gen < 0 ? gen + MaximumGeneration + 1 : gen));
        result.Validate();
        return result;
    }
    /// <summary>
    /// Validate handle fields, allowing canonical null and identifier zero with a positive
    /// generation.
    /// </summary>
    private void Validate()
    {
        if (this == default) return;
        if (Identifier < 0 || Identifier >= IdentifierCount || Generation <= 0 || Generation > MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(ExpandedVmHandle));
    }
}

/// <summary>Single-threaded, address-space-local handle metadata. No payload mapping.</summary>
public sealed class ExpandedVmHandleAllocator
{
    private readonly ExpandedVmLogicalAllocator logical;
    private readonly int identifierCount, generationLimit;
    private readonly SortedSet<int> reusable = new();
    private readonly Dictionary<int, int> generations = new();
    private readonly Dictionary<int, (int Address, int Words)> live = new();
    private int next;
    private bool preparingGrowth;
    public int LiveCount => live.Count;
    public int LiveWords => logical.LiveWords;
    internal int AvailableIdentifiers => reusable.Count + identifierCount - next;
    internal int LogicalFreeWords => logical.FreeWords;
    internal int LargestFreeExtent => logical.LargestFreeExtent;
    internal int LogicalStart => logical.Start;
    public int RetiredCount { get; private set; }
    /// <summary>
    /// Set up logical extent and identifier pools with configurable resource and generation
    /// limits for verification.
    /// </summary>
    public ExpandedVmHandleAllocator(int start = 0, int endExclusive = ExpandedVmMemoryProfile.LogicalWords,
        int identifierCount = ExpandedVmHandle.IdentifierCount, int generationLimit = ExpandedVmHandle.MaximumGeneration)
    {
        if (identifierCount < 1 || identifierCount > ExpandedVmHandle.IdentifierCount) throw new ArgumentOutOfRangeException(nameof(identifierCount));
        if (generationLimit < 1 || generationLimit > ExpandedVmHandle.MaximumGeneration) throw new ArgumentOutOfRangeException(nameof(generationLimit));
        logical = new(start, endExclusive);
        this.identifierCount = identifierCount;
        this.generationLimit = generationLimit;
    }
    // Probe both resources without consuming an identifier or generation.
    // The caller is single-threaded and must not mutate the allocator between
    // this probe and its eventual TryAllocate call.
    internal bool TryPeekAllocation(int words, out int address)
    {
        RequireIdle();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        address = -1;
        return (reusable.Count != 0 || next != identifierCount) &&
            logical.TryFindFirstFit(words, out address);
    }

    // Each allocation requires one unissued or reusable identifier.
    // Retired identifiers are in neither set. No generations are consumed.
    internal bool TryPlanAllocations(IReadOnlyList<int> wordCounts, out int[] starts)
    {
        RequireIdle();
        starts = System.Array.Empty<int>();
        if (wordCounts.Count > reusable.Count + identifierCount - next) return false;
        return logical.TryPlanAllocations(wordCounts, out starts);
    }

    /// <summary>
    /// Allocate a logical extent and lowest available ID, incrementing its generation only
    /// after successful allocation.
    /// </summary>
    public bool TryAllocate(int words, out ExpandedVmHandle handle)
    {
        RequireIdle();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        handle = default;
        if (reusable.Count == 0 && next == identifierCount) return false;
        if (!logical.TryAllocate(words, out int address)) return false;
        int id;
        if (reusable.Count != 0) { id = reusable.Min; reusable.Remove(id); }
        else { id = next++; }
        int generation = generations.GetValueOrDefault(id) + 1;
        generations[id] = generation;
        live.Add(id, (address, words));
        handle = new(id, generation);
        return true;
    }
    /// <summary>
    /// Resolve the extent only when identifier and positive generation match a live
    /// allocation.
    /// </summary>
    private (int Address, int Words) Require(ExpandedVmHandle handle)
    {
        if (handle.Generation <= 0 || !live.TryGetValue(handle.Identifier, out var extent) || generations[handle.Identifier] != handle.Generation)
            throw new InvalidOperationException("Invalid or stale allocation handle.");
        return extent;
    }
    /// <summary>
    /// Resolve a positive word span relative to a live extent, checking bounds before address
    /// arithmetic.
    /// </summary>
    public int Resolve(ExpandedVmHandle handle, int offset, int words = 1)
    {
        var extent = Require(handle);
        if (offset < 0 || words <= 0 || offset >= extent.Words || words > extent.Words - offset)
            throw new ArgumentOutOfRangeException(nameof(offset));
        return extent.Address + offset;
    }
    /// <summary>
    /// Reject allocator mutation while a growth relocation callback is preparing a
    /// replacement extent.
    /// </summary>
    private void RequireIdle()
    {
        if (preparingGrowth)
            throw new InvalidOperationException("Cannot mutate the allocator while preparing relocation.");
    }

    /// <summary>
    /// Host-only relocation proposal containing old and new logical bases and word counts.
    /// </summary>
    internal readonly record struct GrowthPlan(int Source, int SourceWords, int Destination, int DestinationWords);

    // Synchronous host-only preparation. The old extent remains resolvable until success.
    // The caller must leave its own state unchanged on rejection. Only logical space
    // is rolled back here. No second handle is issued, even temporarily.
    internal bool TryRelocateForGrowth(ExpandedVmHandle handle, int words, Func<GrowthPlan, bool> prepare)
    {
        RequireIdle();
        ArgumentNullException.ThrowIfNull(prepare);
        var source = Require(handle);
        if (words <= source.Words)
            throw new ArgumentOutOfRangeException(nameof(words), "Relocation requires a larger extent.");
        if (!logical.TryAllocate(words, out int destination)) return false;

        bool committed = false;
        preparingGrowth = true;
        try
        {
            if (!prepare(new GrowthPlan(source.Address, source.Words, destination, words))) return false;
            live[handle.Identifier] = (destination, words);
            committed = true;
            return true;
        }
        finally
        {
            preparingGrowth = false;
            logical.Release(committed ? source.Address : destination);
        }
    }

    /// <summary>
    /// Shrink a live extent in place and update its size without changing handle identity.
    /// </summary>
    internal void Shrink(ExpandedVmHandle handle, int words)
    {
        RequireIdle();
        var extent = Require(handle);
        logical.Shrink(extent.Address, words);
        live[handle.Identifier] = (extent.Address, words);
    }

    /// <summary>
    /// Reconcile the handle table with logical allocator invariants and require unique
    /// matching live extents.
    /// </summary>
    internal void ValidateInvariants()
    {
        RequireIdle();
        logical.ValidateInvariants();
        if (logical.LiveExtentCount != live.Count)
            throw new InvalidOperationException("Unexpected logical extent count.");
        var addresses = new HashSet<int>();
        foreach (var extent in live.Values)
            if (!addresses.Add(extent.Address) || logical.GetSize(extent.Address) != extent.Words)
                throw new InvalidOperationException("Handle and logical extent disagree.");
    }

    /// <summary>
    /// Release a validated logical extent and recycle its identifier unless the configured
    /// last generation was reached.
    /// </summary>
    public void Release(ExpandedVmHandle handle)
    {
        RequireIdle();
        var extent = Require(handle);
        logical.Release(extent.Address);
        live.Remove(handle.Identifier);
        if (handle.Generation == generationLimit) RetiredCount++;
        else reusable.Add(handle.Identifier);
    }
}
