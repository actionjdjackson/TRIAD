using Triad.Architecture;
using static Triad.TernaryVm.M1.M1ExecutionStatus;

namespace Triad.TernaryVm.M1;

// The only authority crossing roots is the kernel's existing delegation.
// No supervisor reference, return register or lifetime hold enters the target.
/// <summary>
/// Trusted kernel extension for delegated supervisor placement of private subordinate raw
/// extents without sharing payload or ownership authority.
/// </summary>
internal sealed partial class M1MemoryKernel
{
    /// <summary>
    /// Authenticate a supervisor placement frame and delegation, reserve the target's lowest
    /// free raw range and publish only an untagged audit receipt to the supervisor.
    /// </summary>
    /// <param name="ticket">Opaque validated supervisor placement service ticket.</param>
    /// <param name="receipt">Receives negative untagged supervisor-local audit receipt on success, zero otherwise.</param>
    /// <returns>Success or privilege, access, pending-placement, handle-limit or reservation rejection.</returns>
    internal M1ExecutionStatus PlaceFromFrame(M1ServiceTicket ticket, out long receipt)
    {
        receipt = 0;
        if (processor is null || !processor.ReadPlacementFrame(ticket, out var supervisor, out var request))
            return PrivilegeViolation;
        if (!delegations.TryGetValue(supervisor, out var group) ||
            !group.ById.TryGetValue(request.Source, out var target) ||
            !IsLive(target) || group.Find(target) != request.Source) return AccessDenied;
        if (target.PendingPlacement() is not null) return ObjectBusy;
        long last = supervisor.LastPlacement;
        if (last == M1LocalHandle.MaximumWord || target.Handles.AvailableSlots == 0)
            return HandleLimitExceeded;
        var status = target.TryReserveLowest(request.Count, (M1DataRights)request.Destination, out var extent);
        if (status != M1MemoryStatus.Success) return M1Processor.FromMemory(status);

        // Serialized publication. All recoverable guest checks precede reservation.
        target.PublishPlacement(extent!);
        supervisor.LastPlacement = last + 1;
        receipt = -(last + 1);
        return Success;
    }
}

/// <summary>
/// Private subordinate placement state and explicit collection of the pending target-local
/// owner.
/// </summary>
internal sealed partial class M1ContextMemory
{
    private long hostLastPlacement;
    private M1ReferenceWord pendingOwner;
    /// <summary>
    /// High-water mark of issued local placement audit IDs, stored in protected control
    /// metadata when modeled.
    /// </summary>
    internal long LastPlacement
    {
        get => Control?.Read(M1ControlMap.Placement) ?? hostLastPlacement;
        set
        {
            if (Control is null) hostLastPlacement = value;
            else Control.Write(M1ControlMap.Placement, [value]);
        }
    }

    /// <summary>
    /// Validate the pending placement owner and modeled record, or require the empty record
    /// when nothing awaits collection.
    /// </summary>
    /// <returns>Pending raw extent receipt when one awaits collection; null for an authenticated empty record.</returns>
    internal M1PageExtent? PendingPlacement()
    {
        if (pendingOwner == default)
        {
            Control?.Expect(M1ControlMap.Placement + 1, [0, 0, 0, 0]);
            return null;
        }
        if (pendingOwner.Owner is null || !Handles.TryInspectExtent(pendingOwner, out var e) ||
            e is not { Kind: M1PageKind.Raw } || !extents.Contains(e))
            throw new InvalidOperationException("Lost subordinate placement owner.");
        Control?.Expect(M1ControlMap.Placement + 1, [pendingOwner.Word, e.Base, e.Pages, (long)e.Rights]);
        return e;
    }

    /// <summary>
    /// Publish an already reserved raw extent as the target's one pending owner and record
    /// its base, page count and rights.
    /// </summary>
    /// <param name="extent">Already reserved local raw extent awaiting its sole receiving owner.</param>
    internal void PublishPlacement(M1PageExtent extent)
    {
        if (pendingOwner != default || !extents.Contains(extent) || extent.Kind != M1PageKind.Raw)
            throw new InvalidOperationException("Invalid placement publication.");
        pendingOwner = Handles.PublishExtent(extent);
        Control?.Write(M1ControlMap.Placement + 1, [pendingOwner.Word, extent.Base, extent.Pages, (long)extent.Rights]);
    }

    /// <summary>
    /// Transfer the pending owner for collection and clear the modeled placement record.
    /// </summary>
    /// <returns>Transferred local owner for the pending raw extent, separate from the supervisor audit receipt.</returns>
    internal M1ReferenceWord CollectPlacement()
    {
        if (Handles.TryMove(ref pendingOwner, out var owner) != M1HandleStatus.Success)
            throw new InvalidOperationException("Lost placement during collection.");
        Control?.Clear(M1ControlMap.Placement + 1, 4);
        return owner;
    }
}

/// <summary>
/// Processor bindings for supervisor placement and subordinate collection services.
/// </summary>
internal sealed partial class M1Processor
{
    internal const long PlacePagesSelector = 4392, CollectPlacementSelector = 4393;

    /// <summary>
    /// Decode selectors 4392 and 4393; validate supervisor mode and numeric request fields
    /// before entering the protected service.
    /// </summary>
    /// <param name="c">Scheduled caller context.</param>
    /// <param name="selector">Approved placement or collection selector.</param>
    /// <returns>Status of guest checks and protected service entry or completion.</returns>
    private M1ExecutionStatus ExecutePlacement(Context c, long selector)
    {
        M1HostRequest request = new(M1HostService.CollectPlacement);
        if (selector == PlacePagesSelector)
        {
            if (c.Mode != M1ProcessorMode.Supervisor) return FinishAttempt(c, AccessDenied);
            var status = ReadNumeric(c, 0, out long id);
            if (status != Success) return FinishAttempt(c, status);
            status = ReadNumeric(c, 2, out long pages);
            if (status != Success) return FinishAttempt(c, status);
            status = ReadNumeric(c, 3, out long rights);
            if (status != Success) return FinishAttempt(c, status);
            if (id <= 0 || pages is <= 0 or > ExpandedMemoryGeometry.LogicalPages || rights is < -1 or > 1)
                return FinishAttempt(c, InvalidSystemCall);
            request = new(M1HostService.PlacePages, id, rights, pages);
        }
        var entered = EnterValidatedService(c, request, out var ticket);
        return entered == Success ? TryCompleteService(ticket, []) : entered;
    }

    /// <summary>
    /// Authenticate the saved placement frame and expose its supervisor root and request to
    /// the trusted kernel.
    /// </summary>
    /// <param name="ticket">Candidate opaque service ticket.</param>
    /// <param name="root">Receives authenticated supervisor root on success; null otherwise.</param>
    /// <param name="request">Receives frozen request on success; default otherwise.</param>
    /// <returns>True only for an active validated supervisor placement frame.</returns>
    internal bool ReadPlacementFrame(M1ServiceTicket ticket, out M1ContextMemory root, out M1HostRequest request)
    {
        root = null!;
        request = default;
        if (!ValidateReturn(ticket, out var frame) || frame.Mode != M1ProcessorMode.Supervisor ||
            frame.Request.Kind != M1HostService.PlacePages) return false;
        root = frame.Root;
        request = frame.Request;
        return true;
    }

    /// <summary>
    /// Complete placement or collection after checking output registers; return only the
    /// declared audit receipt or subordinate owner and extent facts.
    /// </summary>
    /// <param name="frame">Validated protected service frame with frozen input and output ownership state.</param>
    /// <returns>Success or output ownership, authorization, reservation or missing-placement rejection.</returns>
    private M1ExecutionStatus CompletePlacement(ServiceFrame frame)
    {
        var bank = frame.Caller.Registers;
        var saved = frame.Registers;
        if (saved[4].Owner is not null) return OwnershipViolation;
        if (frame.Request.Kind == M1HostService.PlacePages)
        {
            var status = kernel.PlaceFromFrame(frame.Ticket, out long receipt);
            if (status == Success) bank[4] = M1ReferenceWord.Numeric(receipt);
            return status;
        }
        if (saved[0].Owner is not null || saved[2].Owner is not null || saved[3].Owner is not null)
            return OwnershipViolation;
        if (frame.Root.PendingPlacement() is not { } e) return InvalidHandle;
        bank[0] = frame.Root.CollectPlacement();
        bank[2] = M1ReferenceWord.Numeric(e.Base);
        bank[3] = M1ReferenceWord.Numeric(e.Pages);
        bank[4] = M1ReferenceWord.Numeric((long)e.Rights);
        return Success;
    }
}
