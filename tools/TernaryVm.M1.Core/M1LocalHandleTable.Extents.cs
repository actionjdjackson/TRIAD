namespace Triad.TernaryVm.M1;

internal sealed partial class M1LocalHandleTable
{
    // Raw receipts and managed objects share the same local slot/generation
    // namespace. A receipt has no object backing and exactly one owner; a
    // numeric address, a borrow or a descriptor cannot release its mapping.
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

    internal bool TryInspectExtent(M1ReferenceWord reference, out M1PageExtent? extent)
    {
        extent = Resolve(reference)?.Extent;
        return extent is not null;
    }

    internal void ConsumeExtent(ref M1ReferenceWord reference)
    {
        if (Resolve(reference) is not { Extent: not null } slot || reference.Owner is not { } owner)
            throw new InvalidOperationException("Extent consumption without successful preflight.");
        owner.Consume();
        TotalOwners--;
        RetireSlot(slot);
        reference = default;
    }

    private void RetireSlot(Slot slot)
    {
        int id = slot.Tag.Handle.Slot;
        map?.Retire(id);
        live.Remove(id);
        if (slot.Tag.Handle.Generation == M1LocalHandle.MaximumGeneration) RetiredCount++;
        else reusable.Add(id);
    }

    internal IEnumerable<M1PageExtent> IssuedExtents =>
        live.Values.Select(s => s.Extent).OfType<M1PageExtent>();
}
