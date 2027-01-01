using static Triad.TernaryVm.M1.M1MemoryStatus;

namespace Triad.TernaryVm.M1;

// Opaque host token. Only the exact token recorded at publication is valid.
/// <summary>
/// Opaque trusted revocation token; only the exact token retained by the recipient mapping
/// authorizes that grant's revocation.
/// </summary>
/// <param name="issuer">Original granting process incarnation.</param>
/// <param name="extent">Recipient's trusted shared extent receipt.</param>
internal sealed class M1GrantToken(M1Incarnation issuer, M1PageExtent extent)
{
    /// <summary>
    /// Original granting context identity, independent of numeric PID reuse.
    /// </summary>
    internal M1Incarnation Issuer { get; } = issuer;
    /// <summary>
    /// Recipient extent associated with this exact grant token.
    /// </summary>
    internal M1PageExtent Extent { get; } = extent;
}

/// <summary>
/// Kernel-wide shared-buffer commitment and publication accounting across isolated context
/// roots.
/// </summary>
internal sealed partial class M1MemoryKernel
{
    /// <summary>
    /// Whether the processor currently has an active kernel service frame.
    /// </summary>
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
    /// <param name="pages">Positive shared extent length in pages.</param>
    /// <param name="backing">Optional modeled backing directory; null uses host cells and mapping count.</param>
    internal sealed class SharedBuffer(int pages, M1BackingMap? backing)
    {
        internal readonly SharedCell[] Cells = Enumerable.Range(0, pages).Select(_ => new SharedCell()).ToArray();
        /// <summary>
        /// Number of shared pages with resident payload frames.
        /// </summary>
        internal int Residents => Cells.Count(c => (backing is null ? c.Frame : backing.Frame(c.Id)) is not null);
        internal long HostMappings;
        /// <summary>
        /// Number of mappings sharing this backing, modeled via the first backing ID when
        /// enabled.
        /// </summary>
        internal long Mappings => backing is null ? HostMappings : backing.Read(Cells[0].Id).Mappings;
        internal long Published;
    }

    /// <summary>
    /// One local alias containing its retained receipt, optional revocation token and
    /// originating offer ID.
    /// </summary>
    /// <param name="buffer">Common shared buffer referenced by this mapping.</param>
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
        /// <param name="control">Optional modeled local control map.</param>
        /// <param name="extent">Trusted local extent receipt being recorded.</param>
        /// <param name="publish">True to publish the record; false to require exact agreement with existing protected words.</param>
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
    /// <param name="extent">Candidate shared extent receipt.</param>
    /// <param name="mapping">Receives the validated mapping witness or null when missing.</param>
    /// <returns>True for a known mapping whose protected record agrees.</returns>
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
    /// <returns>One shared buffer witness per local alias; callers deduplicate by identity when counting global backing.</returns>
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
    /// <param name="start">Page-aligned local base in logical words.</param>
    /// <param name="pages">Positive shared page count.</param>
    /// <param name="rights">Read-only or read-write data rights.</param>
    /// <param name="receipt">Receives an authenticated borrow of the retained local receipt; default on denial.</param>
    /// <returns>Success or service-busy, context, validation or reservation status.</returns>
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
    /// <param name="start">Page-aligned local base in logical words.</param>
    /// <param name="pages">Positive number of pages.</param>
    /// <param name="rights">Read-only or read-write rights.</param>
    /// <param name="buffer">Existing backing to alias, or null to create a new buffer.</param>
    /// <param name="issuer">Original issuer incarnation for a grant, or null for an original mapping.</param>
    /// <param name="receipt">Receives local borrowed receipt on success; default otherwise.</param>
    /// <param name="token">Receives grant token for a new alias with issuer; null otherwise.</param>
    /// <param name="offerId">Guest offer/revocation ID, or zero for a trusted direct mapping.</param>
    /// <returns>Status of validation, resource admission and mapping publication.</returns>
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
    /// <param name="source">Authenticated source shared receipt from the original grantor.</param>
    /// <param name="target">Distinct live target context.</param>
    /// <param name="start">Recipient-chosen aligned logical base.</param>
    /// <param name="rights">Requested rights no greater than the source mapping's rights.</param>
    /// <param name="receipt">Receives recipient-local borrowed receipt on success.</param>
    /// <param name="token">Receives exact trusted revocation token on success.</param>
    /// <returns>Success or context, service-busy, access or mapping denial.</returns>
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
    /// <param name="receipt">Authenticated local shared receipt to release.</param>
    /// <returns>Success or invalid-context/receipt or busy-service rejection.</returns>
    internal M1MemoryStatus TryReleaseShared(M1ReferenceWord receipt)
    {
        if (!kernel.IsLive(this)) return InvalidHandle;
        if (kernel.ServiceActive) return ObjectBusy;
        if (!Handles.TryInspectExtent(receipt, out var extent) ||
            !TryMapping(extent!, out var mapping)) return InvalidHandle;
        return DropShared(extent!, mapping);
    }

    // Trusted kernel entry. A supplied grantor must still be the original incarnation.
    /// <summary>
    /// Revoke a specific accepted shared mapping through trusted kernel authority, optionally
    /// requiring the original live issuer.
    /// </summary>
    /// <param name="token">Exact retained grant token.</param>
    /// <param name="grantor">Original live grantor if caller authority is constrained to an issuer; null for unrestricted trusted kernel entry.</param>
    /// <returns>Success or invalid-handle, busy-service or access rejection.</returns>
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
    /// <param name="extent">Live local shared extent to remove.</param>
    /// <param name="mapping">Associated mapping witness retaining the receipt owner.</param>
    /// <returns>Success after local removal and owner consumption.</returns>
    private M1MemoryStatus DropShared(M1PageExtent extent, SharedMapping mapping)
    {
        ForgetShared(extent, mapping);
        // Final page walks still authenticate the published receipt.
        Remove(extent);
        Handles.ConsumeExtent(ref mapping.Owner);
        return Success;
    }
}
