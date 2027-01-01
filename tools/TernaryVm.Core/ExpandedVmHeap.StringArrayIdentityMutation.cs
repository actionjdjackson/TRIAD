using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Applies managed string-array mutations in place or by detaching shared backing storage.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    /// <summary>
    /// Determine whether the array identity's backing has exactly one owner.
    /// </summary>
    /// <param name="id">Validated identity and its current backing descriptor.</param>
    /// <returns>True if the backing count represents exactly one owning identity.</returns>
    private bool Exclusive(ArrayIdentity id) =>
        IsExclusiveIdentityBacking(id.Storage.Handle);

    // All aliases observe one publication. The old backing retains at least
    // one other identity, so dropping this link cannot release any children.
    /// <summary>
    /// Build final replacement storage for a shared backing and redirect only this stable
    /// identity after all new ownership obligations are satisfied.
    /// </summary>
    /// <param name="id">Validated identity with a shared backing.</param>
    /// <param name="replacement">Final sparse backing image for the mutated identity.</param>
    /// <param name="result">Receives optional new suffix identity, initially zero.</param>
    /// <param name="suffix">Optional separate suffix backing projection for bulk pop.</param>
    /// <param name="popped">Optional child reference to retain as an owning scalar-pop result.</param>
    /// <returns>Null on commit or ownership, child or resource preflight trap.</returns>
    /// <exception cref="InvalidOperationException">The old backing is not shared as required by the detach transaction.</exception>
    private TernaryVmTrap? Detach(ArrayIdentity id, Projection replacement, out TritNumber result,
        Projection? suffix = null, TritNumber? popped = null)
    {
        result = Zero;
        var old = id.Storage.Handle;
        if (ExpandedVmOwnershipWord.Plan(Read(old, 0), -1, out var drop) is { } bad) return bad;
        if (drop.Action != ExpandedVmOwnershipAction.Write)
            throw new InvalidOperationException("Cannot detach exclusive storage.");
        if (BuildStorage(replacement, out var next, out result, newIdentity: suffix is not null,
            suffix: suffix, popped: popped) is { } failure) return failure;
        PublishDetachedBacking(id.Handle, old, next, drop.Word!);
        return null;
    }

    /// <summary>
    /// Store a child reference with ownership updates, detaching from snapshots when
    /// required.
    /// </summary>
    /// <param name="reference">Packed string-array identity.</param>
    /// <param name="index">Zero-based logical element index.</param>
    /// <param name="value">Incoming child reference to retain as a new edge; zero denotes empty.</param>
    /// <returns>Null on success or validation, bounds, count or resource trap; same-value shared store does not detach.</returns>
    internal TernaryVmTrap? StoreArrayIdentity(TritNumber reference, long index, TritNumber value)
    {
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (Exclusive(id)) return StoreManagedStringElement(a, index, value);
        if (index < 0 || index >= a.Length) return TernaryVmTrap.IndexOutOfBounds;
        int i = (int)index;
        var old = Read(a.Handle, ManagedStringArrayHeaderWords + i);
        if (PlanStringEdge(old, 0, out _, out _) is { } fault) return fault;
        if (value.Equals(old)) return null;
        // Project the existing slots with the replacement child reference substituted.
        IEnumerable<(int, TritNumber)> Edited()
        {
            foreach (var slot in NonzeroCopySpan(CopySpan(a, 0, i), 0)) yield return slot;
            if (!Zero.Equals(value)) yield return (i, value);
            foreach (var slot in NonzeroCopySpan(CopySpan(a, i + 1, a.Length - i - 1), i + 1))
                yield return slot;
        }
        return Detach(id, new(a.Length, a.Capacity, a.FixedCapacity, Edited()), out _);
    }

    /// <summary>
    /// Reserve capacity while preserving contents, ownership and the stable identity.
    /// </summary>
    /// <param name="reference">Packed string-array identity.</param>
    /// <param name="minimum">Requested minimum capacity in child slots.</param>
    /// <returns>Null when already sufficient or reserve succeeds; otherwise validation, fixed-capacity, size or resource trap.</returns>
    internal TernaryVmTrap? ReserveArrayIdentity(TritNumber reference, long minimum)
    {
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (Exclusive(id) || minimum <= a.Capacity) return ReserveManagedStringArray(a, minimum);
        if (a.FixedCapacity) return TernaryVmTrap.IndexOutOfBounds;
        if (minimum > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;
        return Detach(id, Project(a, a.Length) with { Capacity = (int)minimum }, out _);
    }

    /// <summary>
    /// Append a child reference within existing capacity, detaching if necessary.
    /// </summary>
    /// <param name="reference">Packed string-array identity.</param>
    /// <param name="value">Incoming child reference, zero for empty.</param>
    /// <returns>Null on success or validation, full-capacity, count or resource trap.</returns>
    internal TernaryVmTrap? AppendArrayIdentity(TritNumber reference, TritNumber value)
    {
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (a.Length == a.Capacity) return TernaryVmTrap.IndexOutOfBounds;
        if (Exclusive(id)) return AppendManagedStringWithinCapacity(a, value);
        if (PlanStringEdge(value, 0, out _, out _) is { } fault) return fault;
        var slots = Project(a, a.Length).Slots;
        if (!Zero.Equals(value)) slots = slots.Append((a.Length, value));
        return AppendDetached(id, a.Length + 1L, slots, 0);
    }

    /// <summary>
    /// Push a child reference with permitted growth.
    /// </summary>
    /// <param name="reference">Packed string-array identity.</param>
    /// <param name="value">Incoming child reference, zero for empty.</param>
    /// <returns>Null on success or validation, fixed-capacity, count or resource trap; growth uses adaptive candidates.</returns>
    internal TernaryVmTrap? PushArrayIdentity(TritNumber reference, TritNumber value)
    {
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (Exclusive(id)) return PushManagedStringAdaptiveCore(a, value);
        if (a.Length == a.Capacity && a.FixedCapacity) return TernaryVmTrap.IndexOutOfBounds;
        if (PlanStringEdge(value, 0, out _, out _) is { } fault) return fault;
        var slots = Project(a, a.Length).Slots;
        if (!Zero.Equals(value)) slots = slots.Append((a.Length, value));
        return AppendDetached(id, a.Length + 1L, slots, -1);
    }

    /// <summary>
    /// Append another array's child references under the selected growth policy.
    /// </summary>
    /// <param name="reference">Packed destination identity.</param>
    /// <param name="source">Packed source identity, which may alias or share the destination backing.</param>
    /// <param name="policy">Growth selector: -1 adaptive, 0 no growth, 1 three-halves, 2 double, 3 triple.</param>
    /// <returns>Null on success, including empty input, otherwise mode, validation, capacity, count or resource trap.</returns>
    internal TernaryVmTrap? PushManyArrayIdentity(TritNumber reference, TritNumber source, long policy)
    {
        if (policy is < -1 or > 3) return TernaryVmTrap.InvalidSystemCall;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        if (DescribeIdentity(source, out var other) is { } fault) return fault;
        var a = id.Storage;
        var b = other.Storage;
        if (b.Length == 0) return null;
        if (Exclusive(id)) return PushManyManagedStrings(a, b, policy);
        var slots = NonzeroCopySlots(CopySpan(a, 0, a.Length), CopySpan(b, 0, b.Length));
        return AppendDetached(id, (long)a.Length + b.Length, slots, policy);
    }

    /// <summary>
    /// Stage a replacement backing with projected appended slots and publish it after
    /// preflight.
    /// </summary>
    /// <param name="id">Validated identity whose backing is shared.</param>
    /// <param name="length">Final logical element count after append.</param>
    /// <param name="slots">Repeatable nonzero slot projection of the final image.</param>
    /// <param name="policy">Growth policy selector from -1 through 3.</param>
    /// <returns>Null when a candidate commits, otherwise capacity, validation, count or resource trap.</returns>
    private TernaryVmTrap? AppendDetached(ArrayIdentity id, long length,
        IEnumerable<(int, TritNumber)> slots, long policy)
    {
        var a = id.Storage;
        if (length > a.Capacity && (a.FixedCapacity || policy == 0)) return TernaryVmTrap.IndexOutOfBounds;
        if (length > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;
        IEnumerable<int> capacities = length <= a.Capacity ? [a.Capacity] :
            ManagedStringArrayBulkCandidates(a.Capacity, (int)length, policy);
        foreach (int capacity in capacities)
        {
            var fault = Detach(id, new((int)length, capacity, a.FixedCapacity, slots), out _);
            if (fault != TernaryVmTrap.MemoryLimitExceeded) return fault;
        }
        return TernaryVmTrap.MemoryLimitExceeded;
    }

    /// <summary>
    /// Remove and return the final child reference with the required ownership transfer.
    /// </summary>
    /// <param name="reference">Packed identity being shortened.</param>
    /// <param name="result">Receives an owning packed child reference, initially zero; exclusive pop transfers the existing edge, shared pop retains a new one.</param>
    /// <returns>Null on success or validation, empty-array, count or detachment trap.</returns>
    internal TernaryVmTrap? PopArrayIdentity(TritNumber reference, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (Exclusive(id)) return PopManagedStringElement(a, out result);
        if (a.Length == 0) return TernaryVmTrap.IndexOutOfBounds;
        var value = Read(a.Handle, ManagedStringArrayHeaderWords + a.Length - 1);
        if (Detach(id, Project(a, a.Length - 1), out _, popped: value) is { } fault) return fault;
        result = value;
        return null;
    }

    /// <summary>
    /// Clear the current logical sequence, releasing or detaching child edges as required.
    /// </summary>
    /// <param name="reference">Packed identity whose contents are cleared without reducing capacity.</param>
    /// <returns>Null on success or validation, child count or detachment resource trap.</returns>
    internal TernaryVmTrap? ClearArrayIdentity(TritNumber reference)
    {
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (a.Length == 0) return null;
        if (!Exclusive(id)) return Detach(id, new(0, a.Capacity, a.FixedCapacity, []), out _);

        // Validate all duplicate child obligations before clearing any
        // slot. Final child release cannot affect the parent extent.
        var span = CopySpan(a, 0, a.Length);
        if (PlanBulkEdges(span, false, out var counts) is { } fault) return fault;
        foreach (var (index, _) in NonzeroCopySpan(span, 0))
            Write(a.Handle, ManagedStringArrayHeaderWords + index, Zero);
        Write(a.Handle, 1, Zero);
        ReleaseBulkStringEdges(counts);
        return null;
    }

    /// <summary>
    /// Reduce backing capacity to length when allowed while preserving remaining children.
    /// </summary>
    /// <param name="reference">Packed identity whose backing capacity is reduced to length.</param>
    /// <returns>Null on success or validation, fixed-capacity or detachment trap.</returns>
    internal TernaryVmTrap? ShrinkArrayIdentity(TritNumber reference)
    {
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (a.Length == a.Capacity) return null;
        if (a.FixedCapacity) return TernaryVmTrap.IndexOutOfBounds;
        if (!Exclusive(id)) return Detach(id, Project(a, a.Length) with { Capacity = a.Length }, out _);
        ShrinkIdentityBacking(a.Handle, ManagedStringArrayHeaderWords + a.Length);
        return null;
    }

    /// <summary>
    /// Remove a suffix into a new independent identity while preserving the retained prefix
    /// and ownership.
    /// </summary>
    /// <param name="reference">Packed source identity being shortened.</param>
    /// <param name="count">Number of suffix elements to remove.</param>
    /// <param name="result">Receives independently owned packed suffix identity, initially zero.</param>
    /// <returns>Null on success or validation, bounds, count or resource trap; exclusive source transfers suffix edges while shared source retains new edges.</returns>
    internal TernaryVmTrap? PopManyArrayIdentity(TritNumber reference, long count, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (count < 0 || count > a.Length) return TernaryVmTrap.IndexOutOfBounds;
        int n = (int)count, keep = a.Length - n;
        if (n == 0) return CreateArrayIdentity(0, 0, false, out result);
        var span = CopySpan(a, keep, n);
        var suffix = new Projection(n, n, false, NonzeroCopySpan(span, 0));
        if (!Exclusive(id)) return Detach(id, Project(a, keep), out result, suffix);

        // No retain on a transfer, even when a child's count is saturated.
        if (BuildStorage(suffix, out _, out result, newIdentity: true, transfer: true) is { } fault) return fault;
        foreach (var (index, _) in suffix.Slots)
            Write(a.Handle, ManagedStringArrayHeaderWords + keep + index, Zero);
        Write(a.Handle, 1, FromInt64(keep));
        return null;
    }
}
