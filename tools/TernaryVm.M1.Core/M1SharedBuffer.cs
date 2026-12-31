using static Triad.TernaryVm.M1.M1MemoryStatus;

namespace Triad.TernaryVm.M1;

// Opaque host token. Only the exact token recorded at publication is valid.
internal sealed class M1GrantToken(M1Incarnation issuer, M1PageExtent extent)
{
    internal M1Incarnation Issuer { get; } = issuer;
    internal M1PageExtent Extent { get; } = extent;
}

/// <summary>
/// Kernel-wide shared-buffer commitment and publication accounting across isolated context
/// roots.
/// </summary>
internal sealed partial class M1MemoryKernel
{
    internal bool ServiceActive => processor?.KernelDepth > 0;

    /// <summary>
    /// Reconcile unique shared backing counts, mapped and resident pages, sequence records
    /// and global capacity after deduplicating aliases.
    /// </summary>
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

/// <summary>
/// Context extension for dedicated shared extents and protected local mapping receipts.
/// </summary>
internal sealed partial class M1ContextMemory
{
    /// <summary>
    /// One shared page's host frame or modeled backing ID; all accepted aliases refer to the
    /// same cell.
    /// </summary>
    internal sealed class SharedCell { internal long[]? Frame; internal int Id; }
    /// <summary>
    /// Shared buffer backing with ordered page cells, alias count and host-reference
    /// publication sequence.
    /// </summary>
    internal sealed class SharedBuffer(int pages, M1BackingMap? backing)
    {
        internal readonly SharedCell[] Cells = Enumerable.Range(0, pages).Select(_ => new SharedCell()).ToArray();
        internal int Residents => Cells.Count(c => (backing is null ? c.Frame : backing.Frame(c.Id)) is not null);
        internal long HostMappings;
        internal long Mappings => backing is null ? HostMappings : backing.Read(Cells[0].Id).Mappings;
        internal long Published;
    }

    /// <summary>
    /// One local alias containing its retained receipt, optional revocation token and
    /// originating offer ID.
    /// </summary>
    private sealed class SharedMapping(SharedBuffer buffer)
    {
        internal readonly SharedBuffer Buffer = buffer;
        internal M1ReferenceWord Owner;
        internal M1GrantToken? Grant;
        internal long OfferId;
        /// <summary>
        /// Publish or authenticate the seven-word modeled grant record against the local
        /// mapping witness.
        /// </summary>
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

    /// <summary>
    /// Resolve a shared mapping and validate its protected grant record if modeled.
    /// </summary>
    private bool TryMapping(M1PageExtent extent,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SharedMapping? mapping)
    {
        if (!shared.TryGetValue(extent, out mapping)) return false;
        mapping.Record(Control, extent);
        return true;
    }

    /// <summary>
    /// Enumerate and validate each local shared alias for global unique-backing accounting.
    /// </summary>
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

    /// <summary>
    /// Create a dedicated shared buffer through a trusted non-service entry with chosen
    /// address and permissions.
    /// </summary>
    internal M1MemoryStatus TryCreateShared(long start, long pages, M1DataRights rights,
        out M1ReferenceWord receipt)
    {
        receipt = default;
        if (kernel.ServiceActive) return ObjectBusy;
        return MapShared(start, pages, rights, null, null, out receipt, out _);
    }

    /// <summary>
    /// Reserve new shared pages or map an existing backing at a validated recipient range,
    /// retaining the owner internally and returning a local borrow.
    /// </summary>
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

    /// <summary>
    /// Trusted direct grant path: validate original grantor and non-escalating rights, then
    /// install a recipient-local alias.
    /// </summary>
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

    /// <summary>
    /// Trusted release of a valid local shared receipt while no service is active.
    /// </summary>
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

    /// <summary>
    /// Remove affected offers, unmap the local alias and consume its retained owner, leaving
    /// other mappings intact.
    /// </summary>
    private M1MemoryStatus DropShared(M1PageExtent extent, SharedMapping mapping)
    {
        ForgetShared(extent, mapping);
        // Final page walks still authenticate the published receipt.
        Remove(extent);
        Handles.ConsumeExtent(ref mapping.Owner);
        return Success;
    }
}
