using Triad.Architecture;
using static Triad.TernaryVm.M1.M1ExecutionStatus;

namespace Triad.TernaryVm.M1;

// The only authority crossing roots is the kernel's existing delegation.
// No supervisor reference, return register or lifetime hold enters the target.
internal sealed partial class M1MemoryKernel
{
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

internal sealed partial class M1ContextMemory
{
    private long hostLastPlacement;
    private M1ReferenceWord pendingOwner;
    internal long LastPlacement
    {
        get => Control?.Read(M1ControlMap.Placement) ?? hostLastPlacement;
        set
        {
            if (Control is null) hostLastPlacement = value;
            else Control.Write(M1ControlMap.Placement, [value]);
        }
    }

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

    internal void PublishPlacement(M1PageExtent extent)
    {
        if (pendingOwner != default || !extents.Contains(extent) || extent.Kind != M1PageKind.Raw)
            throw new InvalidOperationException("Invalid placement publication.");
        pendingOwner = Handles.PublishExtent(extent);
        Control?.Write(M1ControlMap.Placement + 1, [pendingOwner.Word, extent.Base, extent.Pages, (long)extent.Rights]);
    }

    internal M1ReferenceWord CollectPlacement()
    {
        if (Handles.TryMove(ref pendingOwner, out var owner) != M1HandleStatus.Success)
            throw new InvalidOperationException("Lost placement during collection.");
        Control?.Clear(M1ControlMap.Placement + 1, 4);
        return owner;
    }
}

internal sealed partial class M1Processor
{
    internal const long PlacePagesSelector = 4392, CollectPlacementSelector = 4393;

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
