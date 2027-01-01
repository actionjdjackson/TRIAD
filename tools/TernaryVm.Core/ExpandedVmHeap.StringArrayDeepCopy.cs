using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements deep string-array copying with transactional allocation and preservation of
/// repeated child topology.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    /// <summary>
    /// Records a distinct source string descriptor and the number of references to it in the
    /// source.
    /// </summary>
    /// <param name="Source">Validated descriptor for a distinct nonempty source string.</param>
    /// <param name="Multiplicity">Number of source slots referencing that string.</param>
    private readonly record struct DeepCopyChild(StringDescriptor Source, int Multiplicity);

    // D6A: preserve the source alias topology, not its identities. A new
    // parent owns one edge per live nonzero slot; each distinct source
    // string is cloned exactly once. Empty strings need no allocation.
    /// <summary>
    /// Deep-copy a direct managed array, cloning each distinct nonempty child exactly once and
    /// preserving repeated-reference topology.
    /// </summary>
    /// <param name="reference">Packed source parent reference.</param>
    /// <param name="result">Receives independently owned parent with new child identities, initially zero.</param>
    /// <returns>Null on success or validation, encoding or resource trap.</returns>
    internal TernaryVmTrap? DeepCopyManagedStringArray(TritNumber reference, out TritNumber result)
    {
        result = Zero;
        if (DescribeManagedStringArray(reference, out var array) is { } fault) return fault;
        return DeepCopyManagedStringArray(array, out result, false);
    }

    /// <summary>
    /// Plan all cloned child strings and the result array before allocating, preserving alias
    /// multiplicities within the copy.
    /// </summary>
    /// <param name="array">Validated source string-array descriptor.</param>
    /// <param name="result">Receives a packed direct parent or identity referencing the cloned children, initially zero.</param>
    /// <param name="identity">Whether to publish the result as a separate array identity rather than a direct parent.</param>
    /// <returns>Null after all planned extents and child edges commit, otherwise validation, encoding or resource trap.</returns>
    private TernaryVmTrap? DeepCopyManagedStringArray(StringArrayDescriptor array, out TritNumber result, bool identity)
    {
        result = Zero;
        var span = CopySpan(array, 0, array.Length);
        var indices = new Dictionary<ExpandedVmHandle, int>();
        var children = new List<DeepCopyChild>();

        // Validate every selected descriptor; scan canonical UTF-9T once
        // per distinct child, just like explicit scalar HSTRCOPY.
        // First appearance order is the deterministic allocation order.
        foreach (var (_, value) in NonzeroCopySpan(span, 0))
        {
            if (DescribeString(value, out var child) is { } childFault) return childFault;
            if (indices.TryGetValue(child.Handle, out int index))
            {
                var prior = children[index];
                children[index] = prior with { Multiplicity = checked(prior.Multiplicity + 1) };
            }
            else
            {
                if (ScanString(child, -1, out _) is { } encodingFault) return encodingFault;
                indices.Add(child.Handle, children.Count);
                children.Add(new(child, 1));
            }
        }

        // Plan the whole batch (parent, then each distinct child). Even
        // if total free words suffice, fragmentation may prevent first fit.
        // No new reference counts depend on the old counts.
        var words = new int[children.Count + 1 + (identity ? 1 : 0)];
        words[0] = ManagedStringArrayHeaderWords + array.Capacity;
        for (int i = 0; i < children.Count; i++)
            words[i + 1] = children[i].Source.HeaderWords + children[i].Source.Words;
        if (identity) words[^1] = IdentityWords;
        if (!handles.TryPlanAllocations(words, out var starts))
            return TernaryVmTrap.MemoryLimitExceeded;

        // First fit need not visit addresses in increasing order; several
        // new extents can share a cold page. Charge the union of nonresident
        // pages containing a NONZERO destination write, never spare cells.
        // This set is bounded by FreeFrames + 1, not logical capacity.
        var coldPages = new HashSet<int>();
        int frameBudget = FreeFrames;
        // Check whether the preflighted write can be backed by an existing or budgeted frame.
        bool CanWrite(int address) =>
            memory.Lookup(address).State == ExpandedVmPageState.Resident ||
            !coldPages.Add(address / Width) || coldPages.Count <= frameBudget;

        for (int offset = 0; offset < ManagedStringArrayHeaderWords; offset++)
        {
            if ((offset == 1 && array.Length == 0) || (offset == 2 && array.Capacity == 0)) continue;
            if (!CanWrite(starts[0] + offset)) return TernaryVmTrap.MemoryLimitExceeded;
        }
        foreach (var (index, _) in NonzeroCopySpan(span, 0))
            if (!CanWrite(starts[0] + ManagedStringArrayHeaderWords + index))
                return TernaryVmTrap.MemoryLimitExceeded;

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i].Source;
            int start = starts[i + 1];
            for (int offset = 0; offset < child.HeaderWords; offset++)
                if (!CanWrite(start + offset)) return TernaryVmTrap.MemoryLimitExceeded;
            for (int w = 0; w < child.Words; w++)
                if (!Zero.Equals(Read(child.Handle, child.HeaderWords + w)) &&
                    !CanWrite(start + child.HeaderWords + w))
                    return TernaryVmTrap.MemoryLimitExceeded;
        }

        if (identity && (!CanWrite(starts[^1]) || !CanWrite(starts[^1] + 1)))
            return TernaryVmTrap.MemoryLimitExceeded;

        // Commit only after ALL modeled failures have been preflighted.
        // The positive initial child count represents exactly the new
        // parent's slots, not an extra temporary owner. Source data stays
        // immutable; newly allocated extents are logically disjoint.
        var clones = new TritNumber[children.Count];
        var target = AllocatePreflightedStringArray(starts[0], array.Length, array.Capacity, array.FixedCapacity);
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var source = child.Source;
            clones[i] = AllocatePreflightedString(starts[i + 1], source.Scalars, source.Units,
                source.Words, w => ToInt64(Read(source.Handle, source.HeaderWords + w)),
                child.Multiplicity).Pack();
        }
        foreach (var (index, value) in NonzeroCopySpan(span, 0))
            Write(target, ManagedStringArrayHeaderWords + index, clones[indices[ExpandedVmHandle.Unpack(value)]]);
        if (identity)
        {
            RegisterIdentityBacking(target, IdentityBackingKind.String);
            result = PublishIdentity(starts[^1], target);
        }
        else
        {
            (managedStringArrays ??= new()).Add(target);
            result = target.Pack();
        }
        return null;
    }
}
