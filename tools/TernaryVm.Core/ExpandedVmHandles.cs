namespace Triad.TernaryVm;

/// <summary>
/// Expanded single-address-space reference: a 12-trit identifier and 15-trit generation,
/// separate from M1 protected tags.
/// </summary>
/// <param name="Identifier">Unsigned allocation identifier; zero is allowed with a positive generation.</param>
/// <param name="Generation">Unsigned generation, positive for a live candidate or zero with identifier zero for null.</param>
public readonly record struct ExpandedVmHandle(int Identifier, int Generation)
{
    public const int IdentifierCount = 531441;
    public const int MaximumGeneration = 14348906;
    /// <summary>
    /// Pack a validated identifier and generation into independently centered fields of a
    /// 27-trit word.
    /// </summary>
    /// <returns>Centered 27-trit encoding of this handle; encoding does not establish liveness.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Handle fields are outside the permitted domain.</exception>
    public TritNumber Pack()
    {
        Validate();
        return TernaryVmInteger.FromInt64(Center(Generation, MaximumGeneration + 1) * IdentifierCount + Center(Identifier, IdentifierCount));
    }
    /// <summary>
    /// Represent an unsigned field in its centered balanced radix.
    /// </summary>
    /// <param name="n">Unsigned field value.</param>
    /// <param name="radix">Odd ternary radix defining the field.</param>
    /// <returns>Signed centered residue of the input.</returns>
    private static long Center(int n, int radix) => n > radix / 2 ? n - radix : n;
    /// <summary>
    /// Decode the two centered fields and validate their permitted unsigned ranges; liveness
    /// is checked separately.
    /// </summary>
    /// <param name="word">Non-null 27-trit handle word.</param>
    /// <returns>Decoded fields, including canonical null, with no liveness guarantee.</returns>
    /// <exception cref="ArgumentException">Word width is not 27.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Decoded fields are invalid.</exception>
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
    /// <summary>
    /// Number of identifiers currently associated with live extents.
    /// </summary>
    public int LiveCount => live.Count;
    /// <summary>
    /// Total words committed to live logical extents, not resident payload.
    /// </summary>
    public int LiveWords => logical.LiveWords;
    /// <summary>
    /// Reusable plus not-yet-issued identifiers, excluding retired ones.
    /// </summary>
    internal int AvailableIdentifiers => reusable.Count + identifierCount - next;
    /// <summary>
    /// Unallocated logical words, possibly fragmented.
    /// </summary>
    internal int LogicalFreeWords => logical.FreeWords;
    /// <summary>
    /// Largest contiguous unallocated logical word span, or zero.
    /// </summary>
    internal int LargestFreeExtent => logical.LargestFreeExtent;
    /// <summary>
    /// Inclusive low boundary of this allocator's logical arena.
    /// </summary>
    internal int LogicalStart => logical.Start;
    /// <summary>
    /// Cumulative identifiers retired after their final allowed generation.
    /// </summary>
    public int RetiredCount { get; private set; }
    /// <summary>
    /// Set up logical extent and identifier pools with configurable resource and generation
    /// limits for verification.
    /// </summary>
    /// <param name="start">Inclusive logical arena start in words.</param>
    /// <param name="endExclusive">Exclusive logical arena limit in words.</param>
    /// <param name="identifierCount">Number of allocation identifiers available in this arena.</param>
    /// <param name="generationLimit">Last positive generation allowed per identifier.</param>
    /// <exception cref="ArgumentOutOfRangeException">Identifier, generation or arena limits are invalid.</exception>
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
    /// <summary>
    /// Probe a single allocation without reserving either resource; no intervening mutation may
    /// occur before the planned allocation.
    /// </summary>
    /// <param name="words">Positive requested logical word count.</param>
    /// <param name="address">Receives the first fitting logical base or -1.</param>
    /// <returns>True when both an identifier and a suitable logical extent are available.</returns>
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
    /// <summary>
    /// Simulate ordered first-fit allocations without consuming handles or generations.
    /// </summary>
    /// <param name="wordCounts">Requested positive logical word counts, in allocation order.</param>
    /// <param name="starts">Receives predicted bases on success; empty on rejection.</param>
    /// <returns>True when all requests fit within both identifier and logical space limits.</returns>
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
    /// <param name="words">Positive requested logical extent size in words.</param>
    /// <param name="handle">Receives the new generation-qualified handle or canonical null on exhaustion.</param>
    /// <returns>True if an extent and identifier were allocated.</returns>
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
    /// <param name="handle">Candidate live handle.</param>
    /// <returns>Current logical base and extent word count.</returns>
    /// <exception cref="InvalidOperationException">Handle is null, stale or absent.</exception>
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
    /// <param name="handle">Generation-qualified live handle.</param>
    /// <param name="offset">Nonnegative word offset from the extent base.</param>
    /// <param name="words">Positive span length in words.</param>
    /// <returns>Absolute logical start of the checked span.</returns>
    /// <exception cref="InvalidOperationException">Handle is not live.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Span exceeds the live extent or has invalid length.</exception>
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
    /// <param name="Source">Existing logical base in words.</param>
    /// <param name="SourceWords">Current extent size in words.</param>
    /// <param name="Destination">Proposed replacement logical base.</param>
    /// <param name="DestinationWords">Proposed replacement extent size in words.</param>
    internal readonly record struct GrowthPlan(int Source, int SourceWords, int Destination, int DestinationWords);

    // Synchronous host-only preparation. The old extent remains resolvable until success.
    // The caller must leave its own state unchanged on rejection. Only logical space
    // is rolled back here. No second handle is issued, even temporarily.
    /// <summary>
    /// Reserve a larger logical extent and ask the caller to prepare relocation while the
    /// original handle still resolves; retain that identity on success.
    /// </summary>
    /// <param name="handle">Live handle whose extent grows.</param>
    /// <param name="words">New word count larger than the existing extent.</param>
    /// <param name="prepare">Synchronous callback receiving old and new extents; must preserve its own state on rejection, and must not mutate this allocator.</param>
    /// <returns>True if preparation and publication complete; false on logical exhaustion or callback rejection. The allocator releases the unused extent in either case.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Requested extent is not larger.</exception>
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
    /// <param name="handle">Live handle to shrink in place.</param>
    /// <param name="words">Positive retained word count smaller than the current extent.</param>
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
    /// <param name="handle">Live handle to invalidate and release; identifiers at the generation limit retire.</param>
    /// <exception cref="InvalidOperationException">Handle is not live or allocator is preparing relocation.</exception>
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
