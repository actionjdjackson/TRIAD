using static Triad.TernaryVm.M1.M1MemoryStatus;

namespace Triad.TernaryVm.M1;

// Opaque host token. Only the exact token recorded at publication is valid.
internal sealed class M1GrantToken(M1Incarnation issuer, M1PageExtent extent)
{
    internal M1Incarnation Issuer { get; } = issuer;
    internal M1PageExtent Extent { get; } = extent;
}

internal sealed partial class M1MemoryKernel
{
    internal bool ServiceActive => processor?.KernelDepth > 0;

    private void ValidateSharedLedger()
    {
        foreach (var c in contexts.Values) c.ValidateLinks();
        var buffers = contexts.Values.SelectMany(c => c.SharedBuffers()).GroupBy(b => b);
        long committed = contexts.Values.Sum(c => (long)c.MappedPages);
        long resident = contexts.Values.Sum(c => (long)c.ResidentPages);
        foreach (var group in buffers)
        {
            long duplicates = group.LongCount() - 1;
            if (group.Key.Mappings != duplicates + 1)
                throw new InvalidOperationException("Shared mapping count mismatch.");
            committed -= duplicates * group.Key.Cells.Length;
            resident -= duplicates * group.Key.Residents;
        }
        if (Sequences is not null && Sequences.Store.Usage.ActiveWords != buffers.LongCount())
            throw new InvalidOperationException("Sequence record count mismatch.");
        if (CommittedPages != committed || ResidentPages != resident ||
            ResidentPages > CommittedPages || CommittedPages > CapacityPages)
            throw new InvalidOperationException("Unique backing ledger mismatch.");
    }
}

internal sealed partial class M1ContextMemory
{
    internal sealed class SharedCell { internal long[]? Frame; internal int Id; }
    internal sealed class SharedBuffer(int pages, M1BackingMap? backing)
    {
        internal readonly SharedCell[] Cells = Enumerable.Range(0, pages).Select(_ => new SharedCell()).ToArray();
        internal int Residents => Cells.Count(c => (backing is null ? c.Frame : backing.Frame(c.Id)) is not null);
        internal long HostMappings;
        internal long Mappings => backing is null ? HostMappings : backing.Read(Cells[0].Id).Mappings;
        internal long Published;
    }

    private sealed class SharedMapping(SharedBuffer buffer)
    {
        internal readonly SharedBuffer Buffer = buffer;
        internal M1ReferenceWord Owner;
        internal M1GrantToken? Grant;
        internal long OfferId;
        internal void Record(M1ControlMap? control, M1PageExtent extent, bool publish = false)
        {
            if (control is null) return;
            long address = M1ControlMap.GrantAt(extent.StartPage);
            ReadOnlySpan<long> words = [Owner.Word, Buffer.Cells[0].Id, extent.Pages, (long)extent.Rights,
                Grant?.Issuer.ProcessId ?? 0, OfferId, 1];
            if (publish) control.Write(address, words);
            else control.Expect(address, words);
        }
    }

    private readonly Dictionary<M1PageExtent, SharedMapping> shared = new();

    private bool TryMapping(M1PageExtent extent,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SharedMapping? mapping)
    {
        if (!shared.TryGetValue(extent, out mapping)) return false;
        mapping.Record(Control, extent);
        return true;
    }

    internal IEnumerable<SharedBuffer> SharedBuffers()
    {
        if (extents.Count(e => e.Kind == M1PageKind.Shared) != shared.Count)
            throw new InvalidOperationException("Shared extent mismatch.");
        foreach (var (extent, m) in shared)
        {
            if (extent.Kind != M1PageKind.Shared || !extents.Contains(extent) ||
                m.Buffer.Cells.Length != extent.Pages || m.Owner.Owner is null ||
                !Handles.TryInspectExtent(m.Owner, out var issued) || issued != extent ||
                (m.Grant is { } grant && (grant.Extent != extent || grant.Issuer == Incarnation)))
                throw new InvalidOperationException("Invalid shared receipt.");
            m.Record(Control, extent);
            yield return m.Buffer;
        }
    }

    internal M1MemoryStatus TryCreateShared(long start, long pages, M1DataRights rights,
        out M1ReferenceWord receipt)
    {
        receipt = default;
        if (kernel.ServiceActive) return ObjectBusy;
        return MapShared(start, pages, rights, null, null, out receipt, out _);
    }

    private M1MemoryStatus MapShared(long start, long pages, M1DataRights rights,
        SharedBuffer? buffer, M1Incarnation? issuer, out M1ReferenceWord receipt, out M1GrantToken? token, long offerId = 0)
    {
        receipt = default;
        token = null;
        if (!kernel.IsLive(this)) return InvalidHandle;
        if (pages <= 0 || rights is not (M1DataRights.ReadOnly or M1DataRights.ReadWrite))
            return InvalidSystemCall;
        if (start < 0 || start >= Top || start % Width != 0 || pages > (Top-start)/Width)
            return MemoryBounds;
        if (Handles.AvailableSlots == 0) return HandleLimitExceeded;
        var status = Reserve((int)(start/Width), (int)pages, rights, M1PageKind.Shared,
            out var extent, buffer);
        if (status != Success) return status;
        var mapping = shared[extent!];
        mapping.Owner = Handles.PublishExtent(extent!);
        if (issuer is not null) token = mapping.Grant = new(issuer, extent!);
        mapping.OfferId = offerId;
        mapping.Record(Control, extent!, true);
        if (Handles.TryBorrow(mapping.Owner, out receipt) != M1HandleStatus.Success)
            throw new InvalidOperationException("Shared publication failed.");
        return Success;
    }

    internal M1MemoryStatus TryGrantShared(M1ReferenceWord source, M1ContextMemory target,
        long start, M1DataRights rights, out M1ReferenceWord receipt, out M1GrantToken? token)
    {
        receipt = default;
        token = null;
        if (!kernel.IsLive(this) || !kernel.IsLive(target)) return InvalidHandle;
        if (kernel.ServiceActive) return ObjectBusy;
        if (!Handles.TryInspectExtent(source, out var extent)) return InvalidHandle;
        if (target == this || !TryMapping(extent!, out var mapping) ||
            mapping.Grant is not null || rights > extent!.Rights) return AccessDenied;
        return target.MapShared(start, extent.Pages, rights, mapping.Buffer, Incarnation, out receipt, out token);
    }

    internal M1MemoryStatus TryReleaseShared(M1ReferenceWord receipt)
    {
        if (!kernel.IsLive(this)) return InvalidHandle;
        if (kernel.ServiceActive) return ObjectBusy;
        if (!Handles.TryInspectExtent(receipt, out var extent) ||
            !TryMapping(extent!, out var mapping)) return InvalidHandle;
        return DropShared(extent!, mapping);
    }

    // Trusted kernel entry. A supplied grantor must still be the original incarnation.
    internal M1MemoryStatus TryRevokeShared(M1GrantToken? token, M1ContextMemory? grantor)
    {
        if (!kernel.IsLive(this)) return InvalidHandle;
        if (kernel.ServiceActive) return ObjectBusy;
        if (token is null || !TryMapping(token.Extent, out var mapping) || mapping.Grant != token)
            return InvalidHandle;
        if (grantor is not null && (!kernel.IsLive(grantor) || token.Issuer != grantor.Incarnation))
            return AccessDenied;
        return DropShared(token.Extent, mapping);
    }

    private M1MemoryStatus DropShared(M1PageExtent extent, SharedMapping mapping)
    {
        ForgetShared(extent, mapping);
        // Final page walks still authenticate the published receipt.
        Remove(extent);
        Handles.ConsumeExtent(ref mapping.Owner);
        return Success;
    }
}
