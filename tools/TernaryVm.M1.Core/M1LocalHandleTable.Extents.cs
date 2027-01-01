namespace Triad.TernaryVm.M1;

/// <summary>
/// Local slot-table extension for linear raw and shared mapping receipts, distinct from
/// managed object backings.
/// </summary>
internal sealed partial class M1LocalHandleTable
{
    // Raw receipts and managed objects share the same local slot/generation
    // namespace. A receipt has no object backing and exactly one owner; a
    // numeric address, a borrow or a descriptor cannot release its mapping.
    /// <summary>
    /// Issue the sole owner of an already reserved raw or shared extent in the common
    /// slot/generation namespace.
    /// </summary>
    /// <param name="extent">Trusted preflighted extent receipt.</param>
    /// <returns>Packed local reference with a new tag and one owner token.</returns>
    internal M1ReferenceWord PublishExtent(M1PageExtent extent)
    {
        if (Closed || AvailableSlots == 0 || extent.Kind is not (M1PageKind.Raw or M1PageKind.Shared))
            throw new InvalidOperationException("Extent publication without successful preflight.");
        int id = reusable.Count != 0 ? reusable.Min : next;
        var handle = new M1LocalHandle(id, Previous(id) + 1);
        var tag = new M1ProtectedTag(incarnation, handle);
        var token = new M1OwnerToken(tag);
        return PublishSlot(handle, new Slot(tag, default, token, null, extent) { Map = map }, token);
    }

    /// <summary>
    /// Resolve a live receipt to its protected extent; this inspection alone does not consume
    /// the owner.
    /// </summary>
    /// <param name="reference">Candidate tagged reference to a linear mapping receipt.</param>
    /// <param name="extent">Receives protected extent on success; null otherwise.</param>
    /// <returns>True for a live authentic extent receipt.</returns>
    internal bool TryInspectExtent(M1ReferenceWord reference, out M1PageExtent? extent)
    {
        extent = Resolve(reference)?.Extent;
        return extent is not null;
    }

    /// <summary>
    /// Consume the sole owner of an already preflighted extent, invalidate its slot and clear
    /// the caller's reference.
    /// </summary>
    /// <param name="reference">Existing owning extent receipt by reference; cleared after token consumption and slot retirement.</param>
    internal void ConsumeExtent(ref M1ReferenceWord reference)
    {
        if (Resolve(reference) is not { Extent: not null } slot || reference.Owner is not { } owner)
            throw new InvalidOperationException("Extent consumption without successful preflight.");
        owner.Consume();
        TotalOwners--;
        RetireSlot(slot);
        reference = default;
    }

    /// <summary>
    /// Remove a live slot while preserving its generation; recycle only IDs whose generation
    /// has not reached the architectural maximum.
    /// </summary>
    /// <param name="slot">Live slot being removed, with its generation retained.</param>
    private void RetireSlot(Slot slot)
    {
        int id = slot.Tag.Handle.Slot;
        map?.Retire(id);
        live.Remove(id);
        if (slot.Tag.Handle.Generation == M1LocalHandle.MaximumGeneration) RetiredCount++;
        else reusable.Add(id);
    }

    /// <summary>
    /// Enumerate trusted raw and shared mapping receipts from currently live local slots.
    /// </summary>
    internal IEnumerable<M1PageExtent> IssuedExtents =>
        live.Values.Select(s => s.Extent).OfType<M1PageExtent>();
}
