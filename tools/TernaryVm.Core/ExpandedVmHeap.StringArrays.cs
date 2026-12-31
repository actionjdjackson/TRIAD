using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Manages protected string-array extents and their reference-counted child edges.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // Record the failing resource after any tentative relocation was rolled back.
    // Relocation reuses the existing identifier. In-place append needs no extent.
    private TernaryVmTrap ArrayPressure(string phase, int words, int? cold = null, int reclaimed = 0)
    {
        if (GrowthMetrics is { } metrics)
        {
            int free = handles.LogicalFreeWords, ids = handles.AvailableIdentifiers;
            string cause = cold.HasValue ? "frames" :
                phase != "relocate" && ids == 0 ? "identifiers" :
                free < words ? "words" : "fragmentation";
            metrics.TerminalArrayFailure = new(phase, cause, words, free,
                handles.LargestFreeExtent, ids, FreeFrames, cold, reclaimed);
        }
        return TernaryVmTrap.MemoryLimitExceeded;
    }

    private const int ManagedStringArrayHeaderWords = ArrayHeaderWords + 1;
    private const int StringArrayTag = ExpandedVmMemoryProfile.StringArrayTag;
    // Sparse, trusted kind information only. No ownership count mirror.
    // Allocated lazily; existing scalar-only profiles do not allocate this set.
    private HashSet<ExpandedVmHandle>? managedStringArrays;
    /// <summary>
    /// Test whether a handle belongs to the trusted managed string-array kind.
    /// </summary>
    internal bool IsManagedStringArray(ExpandedVmHandle handle) =>
        managedStringArrays?.Contains(handle) == true;

    // Host-only diagnostic high water across attempted last-parent releases.
    // Counts distinct entries, not host bytes or modeled ternary words.
    internal int ManagedStringArrayScratchPeakEntries { get; private set; }

    /// <summary>
    /// Describes the live array handle, current element count, reserved capacity and
    /// fixed-capacity policy.
    /// </summary>
    private readonly record struct StringArrayDescriptor(ExpandedVmHandle Handle, int Length, int Capacity, bool FixedCapacity);

    // C4J-D4A heap operations, exposed to opt-in guests by D4B.
    // All nonzero child slots own one reference. D4C/D4D add growth;
    // D5A adds heap-only shallow copying; D7B adds basic compiler lowering.
    internal TernaryVmTrap? CreateManagedStringArray(long length, long capacity, bool fixedCapacity,
        out TritNumber reference)
    {
        reference = Zero;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (length < 0 || capacity < length) return TernaryVmTrap.InvalidAllocationSize;
        if (capacity > ExpandedVmMemoryProfile.LogicalWords - ManagedStringArrayHeaderWords)
            return TernaryVmTrap.MemoryLimitExceeded;
        int words = ManagedStringArrayHeaderWords + (int)capacity;
        if (!handles.TryPeekAllocation(words, out int start))
            return ArrayPressure("new", words);

        // Nonzero header words only. Initial live and inactive slots are
        // canonical empty strings; no need to materialize a zero page.
        int frames = 0, lastPage = -1;
        for (int offset = 0; offset < ManagedStringArrayHeaderWords; offset++)
        {
            if ((offset == 1 && length == 0) || (offset == 2 && capacity == 0)) continue;
            int address = start + offset, page = address / Width;
            if (page == lastPage) continue;
            lastPage = page;
            if (memory.Lookup(address).State != ExpandedVmPageState.Resident) frames++;
        }
        if (frames > FreeFrames) return ArrayPressure("new", words, frames);
        var handle = AllocatePreflightedStringArray(start, (int)length, (int)capacity, fixedCapacity);
        (managedStringArrays ??= new()).Add(handle);
        reference = handle.Pack();
        return null;
    }

    // Only called after the complete extent, identifier and frame preflight.
    // Kind publication is the caller's responsibility after child writes.
    private ExpandedVmHandle AllocatePreflightedStringArray(int start, int length, int capacity, bool fixedCapacity)
    {
        if (!TryAllocate(ManagedStringArrayHeaderWords + capacity, out var handle) ||
            handles.Resolve(handle, 0) != start)
            throw new InvalidOperationException("String-array allocation diverged from preflight.");
        Write(handle, 0, ExpandedVmOwnershipWord.Initial);
        if (length != 0) Write(handle, 1, FromInt64(length));
        if (capacity != 0) Write(handle, 2, FromInt64(capacity));
        Write(handle, 3, FromInt64(fixedCapacity ? -StringArrayTag : StringArrayTag));
        if (GrowthMetrics is { } metrics)
        {
            metrics.ManagedStringArrayParentAllocations++;
            metrics.ManagedStringArrayParentInitialWords += ManagedStringArrayHeaderWords + capacity;
        }
        return handle;
    }

    /// <summary>
    /// Resolve the reference and validate kind, ownership and extent shape before returning
    /// the descriptor.
    /// </summary>
    private TernaryVmTrap? DescribeManagedStringArray(TritNumber reference, out StringArrayDescriptor descriptor, bool backing = false)
    {
        descriptor = default;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (!TryGetLiveHandle(reference, out var handle, out int words))
            return TernaryVmTrap.MemoryBounds;
        if (backing ? !IsIdentityBacking(handle, IdentityBackingKind.String) : !IsManagedStringArray(handle)) return TernaryVmTrap.BufferTypeMismatch;
        if (words < ManagedStringArrayHeaderWords ||
            !ExpandedVmOwnershipWord.IsLiveCount(Read(handle, 0)))
            return TernaryVmTrap.InvalidEncoding;
        long length = ToInt64(Read(handle, 1)), capacity = ToInt64(Read(handle, 2));
        long tag = ToInt64(Read(handle, 3));
        if ((tag != StringArrayTag && tag != -StringArrayTag) ||
            capacity != words - ManagedStringArrayHeaderWords || length < 0 || length > capacity)
            return TernaryVmTrap.InvalidEncoding;
        descriptor = new(handle, (int)length, (int)capacity, tag < 0);
        return null;
    }

    /// <summary>
    /// Return length and capacity of a validated managed string array.
    /// </summary>
    internal TernaryVmTrap? ManagedStringArraySize(TritNumber reference, out int length, out int capacity)
    {
        length = capacity = 0;
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        length = array.Length;
        capacity = array.Capacity;
        return null;
    }

    // Descriptor validation, like HREF, does not scan an immutable UTF-9T
    // payload. The child kind and authoritative count must be valid.
    private TernaryVmTrap? PlanStringEdge(TritNumber reference, long operation,
        out ExpandedVmHandle handle, out ExpandedVmOwnershipPlan plan)
    {
        handle = default;
        plan = default;
        if (Zero.Equals(reference)) return null;
        if (DescribeString(reference, out var descriptor) is { } fault) return fault;
        handle = descriptor.Handle;
        return ExpandedVmOwnershipWord.Plan(Read(handle, 0), operation, out plan);
    }

    /// <summary>
    /// Commit a previously checked child ownership change, including reclamation if
    /// indicated.
    /// </summary>
    private void CommitStringEdge(ExpandedVmHandle handle, ExpandedVmOwnershipPlan plan)
    {
        switch (plan.Action)
        {
            case ExpandedVmOwnershipAction.None: break;
            case ExpandedVmOwnershipAction.Write: Write(handle, 0, plan.Word!); break;
            case ExpandedVmOwnershipAction.Reclaim: ReleaseExtent(handle); break;
            default: throw new InvalidOperationException("Unknown ownership plan.");
        }
    }

    // Owning load, never a borrowed reference that could outlive a slot.
    internal TernaryVmTrap? LoadManagedStringElement(TritNumber reference, long index, out TritNumber result)
    {
        result = Zero;
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return LoadManagedStringElement(array, index, out result);
    }

    /// <summary>
    /// Validate an element index and retain its child reference before returning it.
    /// </summary>
    private TernaryVmTrap? LoadManagedStringElement(StringArrayDescriptor array, long index, out TritNumber result)
    {
        result = Zero;
        if (index < 0 || index >= array.Length) return TernaryVmTrap.IndexOutOfBounds;
        var value = Read(array.Handle, ManagedStringArrayHeaderWords + (int)index);
        if (PlanStringEdge(value, 1, out var child, out var plan) is { } bad) return bad;
        CommitStringEdge(child, plan);
        result = value;
        return null;
    }

    // Within this typed profile, zero into an already-zero nonresident slot
    // is an intentional no-op, distinct from raw HSTORE's frame semantics.
    private bool NeedsFrame(int address, TritNumber value) =>
        !Zero.Equals(value) && memory.Lookup(address).State != ExpandedVmPageState.Resident;

    /// <summary>
    /// Write a checked string slot into the protected backing extent.
    /// </summary>
    private void WriteStringSlot(ExpandedVmHandle handle, int offset, TritNumber value)
    {
        int address = handles.Resolve(handle, offset);
        if (!Zero.Equals(value) || memory.Lookup(address).State == ExpandedVmPageState.Resident)
            Write(handle, offset, value);
    }

    /// <summary>
    /// Resolve a managed string array before storing a child reference.
    /// </summary>
    internal TernaryVmTrap? StoreManagedStringElement(TritNumber reference, long index, TritNumber value)
    {
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return StoreManagedStringElement(array, index, value);
    }

    /// <summary>
    /// Preflight the new and old child edges and replace a slot with consistent ownership
    /// counts.
    /// </summary>
    private TernaryVmTrap? StoreManagedStringElement(StringArrayDescriptor array, long index, TritNumber value)
    {
        if (index < 0 || index >= array.Length) return TernaryVmTrap.IndexOutOfBounds;
        int offset = ManagedStringArrayHeaderWords + (int)index;
        var old = Read(array.Handle, offset);
        // Identity replacement validates the child but must not retain at max.
        if (old.Equals(value)) return PlanStringEdge(value, 0, out _, out _);
        if (PlanStringEdge(value, 1, out var incoming, out var retain) is { } badIncoming)
            return badIncoming;
        if (PlanStringEdge(old, -1, out var outgoing, out var release) is { } badOutgoing)
            return badOutgoing;
        if (NeedsFrame(handles.Resolve(array.Handle, offset), value) && FreeFrames == 0)
            return TernaryVmTrap.MemoryLimitExceeded;

        // Preflight complete. Count words already reside in physical frames.
        // Retain before publication; release displaced obligation afterward.
        CommitStringEdge(incoming, retain);
        WriteStringSlot(array.Handle, offset, value);
        CommitStringEdge(outgoing, release);
        return null;
    }

    // Only the spare-capacity path is admitted here, for either signed tag.
    // Adaptive relocation and the guest append ABI are separate checkpoints.
    internal TernaryVmTrap? AppendManagedStringWithinCapacity(TritNumber reference, TritNumber value)
    {
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return AppendManagedStringWithinCapacity(array, value);
    }

    /// <summary>
    /// Append a child reference when spare capacity exists, publishing length after the slot
    /// update.
    /// </summary>
    private TernaryVmTrap? AppendManagedStringWithinCapacity(StringArrayDescriptor array, TritNumber value)
    {
        if (array.Length == array.Capacity) return TernaryVmTrap.IndexOutOfBounds;
        int offset = ManagedStringArrayHeaderWords + array.Length;
        if (!Zero.Equals(Read(array.Handle, offset))) return TernaryVmTrap.InvalidEncoding;
        if (PlanStringEdge(value, 1, out var incoming, out var retain) is { } bad) return bad;
        int payload = handles.Resolve(array.Handle, offset);
        int lengthAddress = handles.Resolve(array.Handle, 1);
        var newLength = FromInt64(array.Length + 1);
        bool payloadNeeds = NeedsFrame(payload, value), lengthNeeds = NeedsFrame(lengthAddress, newLength);
        int frames = (payloadNeeds ? 1 : 0) +
            (lengthNeeds && (!payloadNeeds || lengthAddress / Width != payload / Width) ? 1 : 0);
        if (frames > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;

        CommitStringEdge(incoming, retain);
        WriteStringSlot(array.Handle, offset, value);
        Write(array.Handle, 1, newLength);
        return null;
    }

    // Transfer the removed slot's obligation to the owning result, without
    // incrementing or decrementing the child's count. Caller must release it.
    internal TernaryVmTrap? PopManagedStringElement(TritNumber reference, out TritNumber result)
    {
        result = Zero;
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return PopManagedStringElement(array, out result);
    }

    /// <summary>
    /// Remove the final child slot and return its reference with the appropriate ownership
    /// transfer.
    /// </summary>
    private TernaryVmTrap? PopManagedStringElement(StringArrayDescriptor array, out TritNumber result)
    {
        result = Zero;
        if (array.Length == 0) return TernaryVmTrap.IndexOutOfBounds;
        int offset = ManagedStringArrayHeaderWords + array.Length - 1;
        var value = Read(array.Handle, offset);
        if (PlanStringEdge(value, 0, out _, out _) is { } bad) return bad;
        WriteStringSlot(array.Handle, offset, Zero);
        // Positive old length occupied a frame, so no new backing is needed.
        Write(array.Handle, 1, FromInt64(array.Length - 1));
        result = value;
        return null;
    }

    /// <summary>
    /// Validate the managed array reference and perform the requested ownership operation.
    /// </summary>
    internal TernaryVmTrap? ManagedStringArrayReference(TritNumber reference, long operation)
    {
        if (managedStrings is null || operation is < -1 or > 1)
            return TernaryVmTrap.InvalidSystemCall;
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return ManagedStringArrayReference(array, operation);
    }

    /// <summary>
    /// Apply the ownership operation to the array descriptor, reclaiming children on final
    /// release.
    /// </summary>
    private TernaryVmTrap? ManagedStringArrayReference(StringArrayDescriptor array, long operation)
    {
        if (ExpandedVmOwnershipWord.Plan(Read(array.Handle, 0), operation, out var plan) is { } bad)
            return bad;
        if (plan.Action != ExpandedVmOwnershipAction.Reclaim)
        {
            if (plan.Action == ExpandedVmOwnershipAction.Write)
                Write(array.Handle, 0, plan.Word!);
            return null;
        }
        return ReleaseLastStringArray(array);
    }

    // Bounded temporary host-side reference model (author-approved).
    // At most one entry per distinct live managed string, and per nonzero
    // resident slot, so no more than InstalledWords entries. No persistent
    // count mirror; heap words are the source of truth for preflight/commit.
    private TernaryVmTrap? ReleaseLastStringArray(StringArrayDescriptor array)
    {
        var multiplicities = new Dictionary<ExpandedVmHandle, int>();
        int start = handles.Resolve(array.Handle, 0) + ManagedStringArrayHeaderWords;
        int end = start + array.Length;
        for (int address = start; address < end; )
        {
            int next = Math.Min(end, (address / Width + 1) * Width);
            if (memory.Lookup(address).State == ExpandedVmPageState.Resident)
                for (int word = address; word < next; word++)
                {
                    var value = memory.Read(word);
                    if (SnapshotWork is { } work) work.ReleaseScanReads++;
                    if (Zero.Equals(value)) continue;
                    if (DescribeString(value, out var child) is { } fault) return fault;
                    multiplicities[child.Handle] = checked(multiplicities.GetValueOrDefault(child.Handle) + 1);
                    ManagedStringArrayScratchPeakEntries = Math.Max(ManagedStringArrayScratchPeakEntries,
                        multiplicities.Count);
                }
            address = next;
        }

        // Aggregate every duplicate before checking sufficiency. No object,
        // extent, page or generation has changed if any child is invalid.
        foreach (var (child, count) in multiplicities)
            if (ToInt64(Read(child, 0)) < count) return TernaryVmTrap.InvalidEncoding;

        // Commit: all child counts are positive, in resident frames, and
        // sufficient. Leaves cannot point back at the parent. No new frame
        // or guest code is needed; release the parent last.
        ReleaseBulkStringEdges(multiplicities);
        ReleaseExtent(array.Handle);
        return null;
    }

    /// <summary>
    /// Release each distinct child according to its preflighted edge multiplicity.
    /// </summary>
    private void ReleaseBulkStringEdges(Dictionary<ExpandedVmHandle, int> multiplicities)
    {
        foreach (var (child, count) in multiplicities)
        {
            long remaining = ToInt64(Read(child, 0)) - count;
            if (remaining == 0)
                ReleaseExtent(child);
            else
            {
                var outcome = BalancedTernaryAlu.Run(AluOperation.Subtract, Read(child, 0), FromInt64(count));
                if (outcome is not IntegerOutcome integer || !ExpandedVmOwnershipWord.IsLiveCount(integer.Value))
                    throw new InvalidOperationException("Preflighted child release failed.");
                Write(child, 0, integer.Value);
            }
        }
    }
}
