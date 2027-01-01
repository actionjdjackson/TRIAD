using static Triad.TernaryVm.M1.M1ExecutionStatus;
using static Triad.TernaryVm.M1.M1Processor;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Kernel-provisioned directed peer links and guest grant offer/accept/revoke lifecycles.
/// </summary>
internal sealed partial class M1ContextMemory
{
    // Both endpoints have local names for this directed link. Each offer
    // has a separate, never-recycled name scoped to the sender.
    /// <summary>
    /// Trusted directed link connecting two distinct context incarnations, with a local ID at
    /// each endpoint and at most one pending offer.
    /// </summary>
    /// <param name="from">Sending context.</param>
    /// <param name="to">Receiving context.</param>
    /// <param name="send">Sender-local peer ID.</param>
    /// <param name="receive">Recipient-local peer ID.</param>
    private sealed class Link(M1ContextMemory from, M1ContextMemory to, long send, long receive)
    {
        internal readonly M1ContextMemory From = from, To = to;
        internal readonly long Send = send, Receive = receive;
        private long hostPending;
        /// <summary>
        /// First metadata word of the directed-link record in the sender's control map.
        /// </summary>
        private long Address => M1ControlMap.LinkAt(To.Incarnation.ProcessId);
        /// <summary>
        /// Authenticate the modeled endpoint IDs of a directed link against its trusted
        /// witness.
        /// </summary>
        internal void Check() => From.Control?.Expect(Address, [Send, Receive]);
        /// <summary>
        /// Publish a new link record with no pending offer.
        /// </summary>
        internal void Open() => From.Control?.Write(Address, [Send, Receive, 0, 0]);
        /// <summary>
        /// Clear the four-word directed link record on closure.
        /// </summary>
        internal void Close() => From.Control?.Clear(Address, 4);
        /// <summary>
        /// Current pending sender-local offer ID, or zero; modeled mode authenticates the
        /// source receipt and link witnesses.
        /// </summary>
        internal long Pending
        {
            get
            {
                if (From.Control is not { } map) return hostPending;
                Check();
                long id = map.Read(Address + 2);
                if (id == 0)
                {
                    map.Expect(Address + 3, [0]);
                    return 0;
                }
                if (!From.offers.TryGetValue(id, out var offer) || offer.Link != this ||
                    offer.Accepted is not null || !From.TryMapping(offer.Source, out var mapping))
                    throw new InvalidOperationException("Invalid protected pending grant.");
                // A packed receipt can be negative even though the offer ID cannot.
                map.Expect(Address + 3, [mapping.Owner.Word]);
                return id;
            }
        }
        /// <summary>
        /// Set or clear the pending offer ID and encoded source receipt in the authoritative
        /// link representation.
        /// </summary>
        /// <param name="id">Pending offer ID, or zero to clear.</param>
        /// <param name="source">Packed source receipt word, or zero when clearing; may be signed.</param>
        internal void SetPending(long id, long source)
        {
            if (From.Control is { } map) map.Write(Address + 2, [id, source]);
            else hostPending = id;
        }
    }
    /// <summary>
    /// Sender-local offer record pointing to the source extent and optionally an accepted
    /// recipient revocation token.
    /// </summary>
    /// <param name="Link">Directed sender-to-recipient peer link.</param>
    /// <param name="Source">Original source shared extent receipt.</param>
    /// <param name="Accepted">Accepted recipient revocation token, or null while pending.</param>
    private sealed record Offer(Link Link, M1PageExtent Source, M1GrantToken? Accepted);
    private readonly Dictionary<long,Link> peers = new();
    private readonly Dictionary<long,Offer> offers = new();
    private long hostPeer, hostOffer;
    /// <summary>
    /// High-water mark of local peer IDs for this context.
    /// </summary>
    private long LastPeer
    {
        get => Control?.LastPeer ?? hostPeer;
        set { if (Control is null) hostPeer = value; else Control.LastPeer = value; }
    }
    /// <summary>
    /// High-water mark of this context's issued offer/revocation IDs.
    /// </summary>
    private long LastOffer
    {
        get => Control?.LastOffer ?? hostOffer;
        set { if (Control is null) hostOffer = value; else Control.LastOffer = value; }
    }

    /// <summary>
    /// Provision or recover a directed link between live distinct contexts, using separate
    /// monotonically issued local IDs.
    /// </summary>
    /// <param name="target">Live distinct target context.</param>
    /// <param name="send">Receives sender-local peer ID on success; zero on denial.</param>
    /// <param name="receive">Receives recipient-local peer ID on success; zero on denial.</param>
    /// <returns>Success or privilege, handle, access or ID-exhaustion rejection.</returns>
    internal M1ExecutionStatus TryConnectShared(M1ContextMemory target, out long send, out long receive)
    {
        send = receive = 0;
        if (kernel.ServiceActive) return PrivilegeViolation;
        if (!kernel.IsLive(this) || !kernel.IsLive(target)) return InvalidHandle;
        if (target == this) return AccessDenied;
        foreach (var existing in peers.Values)
            if (existing.To == target)
            {
                existing.Check();
                send = existing.Send;
                receive = existing.Receive;
                return Success;
            }
        if (LastPeer == M1LocalHandle.MaximumWord || target.LastPeer == M1LocalHandle.MaximumWord)
            return HandleLimitExceeded;
        send = ++LastPeer;
        receive = ++target.LastPeer;
        var link = new Link(this,target,send,receive);
        link.Open();
        peers.Add(send,link);
        target.peers.Add(receive,link);
        return Success;
    }

    /// <summary>
    /// Authenticate the saved shared request and implement creation, pending offer, read-only
    /// acceptance, release, revocation or sequence operations under the caller's root.
    /// </summary>
    /// <param name="ticket">Opaque service ticket for the saved shared-operation request.</param>
    /// <param name="receipt">Receives a new or accepted local borrowed receipt when applicable, default otherwise.</param>
    /// <param name="value">Receives operation-specific offer ID, accepted page count, sequence or readiness flag; zero if not applicable.</param>
    /// <returns>Execution status of authorization, mapping or shared operation.</returns>
    internal M1ExecutionStatus ApplyShared(M1ServiceTicket ticket, out M1ReferenceWord receipt, out long value)
    {
        receipt = default;
        value = 0;
        if (!kernel.Processor.ReadSharedFrame(ticket,this,out var request,out var source))
            return PrivilegeViolation;
        long first = request.Source, second = request.Destination;
        switch (request.Kind)
        {
            case M1HostService.CreateShared:
                return FromMemory(MapShared(second,first,M1DataRights.ReadWrite,null,null,out receipt,out _));
            case M1HostService.Grant:
                if (!Handles.TryInspectExtent(source,out var extent)) return InvalidHandle;
                if (!TryMapping(extent!,out var mapping) || mapping.Grant is not null ||
                    !peers.TryGetValue(second,out var link) || link.From != this) return AccessDenied;
                if (link.Pending != 0) return ObjectBusy;
                if (LastOffer == M1LocalHandle.MaximumWord) return HandleLimitExceeded;
                value = ++LastOffer;
                link.SetPending(value, source.Word);
                offers.Add(value,new(link,extent!,null));
                return Success;
            case M1HostService.AcceptGrant:
                if (!peers.TryGetValue(first,out var incoming) || incoming.To != this) return AccessDenied;
                long pendingId = incoming.Pending;
                if (pendingId == 0) return InvalidHandle;
                var sender = incoming.From;
                var pending = sender.offers[pendingId];
                var buffer = sender.shared[pending.Source].Buffer;
                var status = MapShared(second,pending.Source.Pages,M1DataRights.ReadOnly,
                    buffer,sender.Incarnation,out receipt,out var accepted,pendingId);
                if (status != M1MemoryStatus.Success) return FromMemory(status);
                sender.offers[pendingId] = pending with { Accepted = accepted };
                incoming.SetPending(0, 0);
                value = pending.Source.Pages;
                return Success;
            case M1HostService.ReleaseShared:
                if (!Handles.TryInspectExtent(source,out var local) ||
                    !TryMapping(local!,out var held)) return InvalidHandle;
                return FromMemory(DropShared(local!,held));
            case M1HostService.Revoke:
                if (!offers.TryGetValue(first,out var offer)) return InvalidHandle;
                offer.Link.Check();
                if (offer.Accepted is not { } token)
                {
                    if (offer.Link.Pending != first) throw new InvalidOperationException("Missing pending offer.");
                    offer.Link.SetPending(0, 0);
                    offers.Remove(first);
                    return Success;
                }
                var recipient = offer.Link.To;
                if (!recipient.TryMapping(token.Extent,out var granted) || granted.Grant != token || granted.OfferId != first)
                    return InvalidHandle;
                return FromMemory(recipient.DropShared(token.Extent,granted));
            case M1HostService.Publish:
            case M1HostService.Acquire:
                return SharedSequence(source,request.Kind == M1HostService.Publish,second,out value);
            default:
                return PrivilegeViolation;
        }
    }

    // Trusted scheduler only. Kernel revocation remains possible after
    // sender exit or loss of the guest's last register borrow.
    /// <summary>
    /// Enumerate accepted local grant tokens for trusted scheduler revocation, even after
    /// issuer exit.
    /// </summary>
    internal IEnumerable<M1GrantToken> ActiveGrants =>
        shared.Values.Select(mapping => mapping.Grant).OfType<M1GrantToken>();

    /// <summary>
    /// Remove the corresponding accepted offer record or cancel pending offers when a source
    /// mapping is released.
    /// </summary>
    /// <param name="extent">Shared extent whose mapping is ending.</param>
    /// <param name="mapping">Mapping witness identifying either an accepted grant or original source.</param>
    private void ForgetShared(M1PageExtent extent, SharedMapping mapping)
    {
        if (mapping.Grant is { } token)
        {
            foreach (var link in peers.Values)
                if (link.To == this && link.From.Incarnation == token.Issuer)
                {
                    foreach (var (id,offer) in link.From.offers)
                        if (offer.Accepted == token)
                        {
                            link.From.offers.Remove(id);
                            return;
                        }
                }
            return;
        }
        foreach (var link in peers.Values)
            if (link.From == this && link.Pending != 0 && offers[link.Pending].Source == extent)
            {
                offers.Remove(link.Pending);
                link.SetPending(0, 0);
            }
    }

    /// <summary>
    /// Remove both endpoints of all links and cancel outstanding offers on context exit;
    /// accepted mappings retain independent lifetimes.
    /// </summary>
    private void CloseLinks()
    {
        foreach (var link in peers.Values)
        {
            link.Close();
            if (link.From == this) link.To.peers.Remove(link.Receive);
            else
            {
                link.From.peers.Remove(link.Send);
                foreach (var (id,offer) in link.From.offers)
                    if (offer.Link == link) link.From.offers.Remove(id);
            }
        }
        peers.Clear();
        offers.Clear();
    }

    /// <summary>
    /// Validate peer identities on both endpoints and reconcile pending and accepted offers
    /// with their source or recipient mappings.
    /// </summary>
    internal void ValidateLinks()
    {
        foreach (var (id,link) in peers)
            if (!kernel.IsLive(link.From) || !kernel.IsLive(link.To) ||
                id <= 0 || id > LastPeer || link.From == link.To ||
                !(link.From == this && link.Send == id || link.To == this && link.Receive == id) ||
                link.From.peers.GetValueOrDefault(link.Send) != link ||
                link.To.peers.GetValueOrDefault(link.Receive) != link ||
                (link.Pending != 0 && (!link.From.offers.TryGetValue(link.Pending,out var offer) ||
                    offer.Link != link || offer.Accepted is not null)))
                throw new InvalidOperationException("Broken shared peer link.");
        foreach (var (id,offer) in offers)
        {
            var link = offer.Link;
            if (id <= 0 || id > LastOffer || link.From != this || peers.GetValueOrDefault(link.Send) != link ||
                (offer.Accepted is { } token
                    ? token.Issuer != Incarnation || token.Extent.Rights != M1DataRights.ReadOnly ||
                      link.To.shared.GetValueOrDefault(token.Extent)?.Grant != token
                    : link.Pending != id || !shared.ContainsKey(offer.Source)))
                throw new InvalidOperationException("Invalid pending or accepted grant.");
        }
    }
}
