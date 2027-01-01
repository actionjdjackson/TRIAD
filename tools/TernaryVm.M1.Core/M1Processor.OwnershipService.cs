using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Processor-side bindings for raw page grants, reference-free managed objects, explicit
/// owner movement and protected object spills.
/// </summary>
internal sealed partial class M1Processor
{
    internal const long RequestPagesSelector = 4376, ReleasePagesSelector = 4377,
        CreateObjectSelector = 4378, RetainObjectSelector = 4379, ReleaseObjectSelector = 4380,
        MoveOwnerSelector = 4381, ObjectLoadSelector = 4382, ObjectStoreSelector = 4383;
    internal const int WordObjectType = 27;

    /// <summary>
    /// Translate local handle-table outcomes into guest execution statuses.
    /// </summary>
    /// <param name="status">Handle-table outcome from a trusted operation.</param>
    /// <returns>Corresponding guest execution status.</returns>
    private static M1ExecutionStatus FromHandle(M1HandleStatus status) => status switch
    {
        M1HandleStatus.Success => M1ExecutionStatus.Success,
        M1HandleStatus.InvalidHandle => M1ExecutionStatus.InvalidHandle,
        M1HandleStatus.HandleLimitExceeded => M1ExecutionStatus.HandleLimitExceeded,
        M1HandleStatus.ReferenceOverflow => M1ExecutionStatus.ReferenceOverflow,
        M1HandleStatus.OwnershipViolation => M1ExecutionStatus.OwnershipViolation,
        M1HandleStatus.ObjectBounds => M1ExecutionStatus.ObjectBounds,
        M1HandleStatus.ObjectBusy => M1ExecutionStatus.ObjectBusy,
        M1HandleStatus.MemoryLimitExceeded => M1ExecutionStatus.MemoryLimitExceeded,
        _ => throw new InvalidOperationException("Unexpected M1 handle status.")
    };

    /// <summary>
    /// Check that a numeric register index may participate in the owner-transfer ABI.
    /// </summary>
    /// <param name="register">Numeric candidate architectural register index.</param>
    /// <returns>True only for approved owner-transfer registers 0, 1, 2, 6, 7 or 8.</returns>
    private static bool TransferRegister(long register) => register is 0 or 1 or 2 or 6 or 7 or 8;

    // Only the encoded SYS dispatcher can enter these fixed contracts. The
    // synthetic asynchronous host harness is still limited to Probe and Copy.
    /// <summary>
    /// Decode approved raw extent, object and protected spill selectors and check numeric
    /// request shapes before entering the saved service frame.
    /// </summary>
    /// <param name="c">Scheduled caller.</param>
    /// <param name="selector">Family-six selector word, already read from r5.</param>
    /// <returns>Status of selector/operand validation and protected service entry or completion.</returns>
    private M1ExecutionStatus ExecuteOwnershipService(Context c, long selector)
    {
        var kind = selector switch
        {
            4394 => M1HostService.SpillObject,
            4395 => M1HostService.BorrowObject,
            4396 => M1HostService.TakeObject,
            RequestPagesSelector => M1HostService.RequestPages,
            ReleasePagesSelector => M1HostService.ReleasePages,
            CreateObjectSelector => M1HostService.CreateObject,
            RetainObjectSelector => M1HostService.RetainObject,
            ReleaseObjectSelector => M1HostService.ReleaseObject,
            MoveOwnerSelector => M1HostService.MoveOwner,
            ObjectLoadSelector => M1HostService.ObjectLoad,
            ObjectStoreSelector => M1HostService.ObjectStore,
            _ => M1HostService.Probe
        };
        if (kind == M1HostService.Probe) return FinishAttempt(c, M1ExecutionStatus.InvalidSystemCall);
        // Validate request shapes before the protected continuation check.
        // All identity, destination and lifetime checks finish inside the frame.
        M1ExecutionStatus status;
        long a = 0, b = 0, d = 0;
        switch (kind)
        {
            case M1HostService.SpillObject:
            case M1HostService.BorrowObject:
            case M1HostService.TakeObject:
                status = ReadNumeric(c, 3, out a);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                break;
            case M1HostService.RequestPages:
                status = ReadNumeric(c, 0, out a);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                status = ReadNumeric(c, 2, out b);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                if (a <= 0 || a > ExpandedMemoryGeometry.LogicalWords / ExpandedMemoryGeometry.PageWords || b is < -1 or > 1)
                    return FinishAttempt(c, M1ExecutionStatus.InvalidSystemCall);
                break;
            case M1HostService.CreateObject:
                status = ReadNumeric(c, 0, out a);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                status = ReadNumeric(c, 2, out b);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                status = ReadNumeric(c, 3, out d);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                if (a != WordObjectType) return FinishAttempt(c, M1ExecutionStatus.ObjectTypeMismatch);
                if (b <= 0 || b > ExpandedMemoryGeometry.LogicalWords)
                    return FinishAttempt(c, M1ExecutionStatus.InvalidSystemCall);
                if (d < 0 || d >= ExpandedMemoryGeometry.LogicalWords || b > ExpandedMemoryGeometry.LogicalWords - d)
                    return FinishAttempt(c, M1ExecutionStatus.ObjectBounds);
                break;
            case M1HostService.MoveOwner:
                status = ReadNumeric(c, 3, out a);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                status = ReadNumeric(c, 4, out b);
                if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
                if (!TransferRegister(a) || !TransferRegister(b))
                    return FinishAttempt(c, M1ExecutionStatus.InvalidSystemCall);
                break;
        }
        status = EnterValidatedService(c, new(kind, a, b, d), out var ticket);
        return status == M1ExecutionStatus.Success ? TryCompleteService(ticket, []) : status;
    }

    // The frame has been fully validated before this dispatch. No guest
    // callback or output mask is accepted. Stage/validate all destinations
    // before any allocation, retain, consuming move or release.
    /// <summary>
    /// Dispatch a validated ownership request, preserving owner destinations and publishing
    /// only the authorized allocation, retain, move, release or scalar effect.
    /// </summary>
    /// <param name="frame">Authenticated saved service frame with protected caller and register state.</param>
    /// <returns>Execution status of the fixed ownership operation.</returns>
    private static M1ExecutionStatus CompleteOwnershipService(ServiceFrame frame)
    {
        var c = frame.Caller;
        var registers = c.Registers;
        var table = frame.Root.Handles;
        var reference = frame.Registers[0];
        var request = frame.Request;
        M1ExecutionStatus status;
        switch (request.Kind)
        {
            case M1HostService.SpillObject:
                if (table.TryInspectExtent(reference, out _)) return M1ExecutionStatus.ObjectTypeMismatch;
                status = FromMemory(frame.Root.TryMoveToStack(request.Source, ref reference));
                if (status == M1ExecutionStatus.Success) registers[0] = reference;
                return status;
            case M1HostService.BorrowObject:
            case M1HostService.TakeObject:
                if (registers[0].Owner is not null) return M1ExecutionStatus.OwnershipViolation;
                status = FromMemory(frame.Root.TryLoadStackReference(request.Source, out var stackValue));
                if (status != M1ExecutionStatus.Success) return status;
                if (table.TryInspect(stackValue, out _, out _) != M1HandleStatus.Success)
                    return M1ExecutionStatus.InvalidHandle;
                if (request.Kind == M1HostService.TakeObject)
                {
                    status = FromMemory(frame.Root.TryTakeStackOwner(request.Source, out stackValue));
                    if (status != M1ExecutionStatus.Success) return status;
                }
                registers[0] = stackValue;
                return M1ExecutionStatus.Success;
            case M1HostService.RequestPages:
                if (registers[0].Owner is not null || registers[2].Owner is not null)
                    return M1ExecutionStatus.OwnershipViolation;
                if (table.AvailableSlots == 0) return M1ExecutionStatus.HandleLimitExceeded;
                status = FromMemory(frame.Root.TryReserveLowest(request.Source, (M1DataRights)request.Destination, out var extent));
                if (status != M1ExecutionStatus.Success) return status;
                registers[0] = table.PublishExtent(extent!);
                registers[2] = M1ReferenceWord.Numeric(extent!.Base);
                return M1ExecutionStatus.Success;
            case M1HostService.ReleasePages:
                if (table.TryBorrow(reference, out _) != M1HandleStatus.Success)
                    return M1ExecutionStatus.InvalidHandle;
                if (!table.TryInspectExtent(reference, out var raw))
                    return M1ExecutionStatus.ObjectTypeMismatch;
                if (reference.Owner is null) return M1ExecutionStatus.OwnershipViolation;
                status = FromMemory(frame.Root.TryRelease(raw));
                if (status != M1ExecutionStatus.Success) return status;
                table.ConsumeExtent(ref reference);
                registers[0] = reference;
                return M1ExecutionStatus.Success;
            case M1HostService.CreateObject:
                if (registers[0].Owner is not null) return M1ExecutionStatus.OwnershipViolation;
                int words = (int)request.Destination;
                status = FromHandle(table.TryInstall(new(WordObjectType, (int)request.Count, words, words), out var created));
                if (status == M1ExecutionStatus.Success) registers[0] = created;
                return status;
            case M1HostService.RetainObject:
                if (table.TryBorrow(reference, out _) != M1HandleStatus.Success)
                    return M1ExecutionStatus.InvalidHandle;
                if (table.TryInspectExtent(reference, out _)) return M1ExecutionStatus.OwnershipViolation;
                if (registers[2].Owner is not null) return M1ExecutionStatus.OwnershipViolation;
                status = FromHandle(table.TryRetain(reference, out var retained));
                if (status == M1ExecutionStatus.Success) registers[2] = retained;
                return status;
            case M1HostService.ReleaseObject:
                if (table.TryBorrow(reference, out _) != M1HandleStatus.Success)
                    return M1ExecutionStatus.InvalidHandle;
                if (table.TryInspectExtent(reference, out _)) return M1ExecutionStatus.ObjectTypeMismatch;
                status = FromHandle(table.TryRelease(ref reference, out _));
                if (status == M1ExecutionStatus.Success) registers[0] = reference;
                return status;
            case M1HostService.MoveOwner:
                int source = (int)request.Source, destination = (int)request.Destination;
                if (table.TryBorrow(registers[source], out _) != M1HandleStatus.Success)
                    return M1ExecutionStatus.InvalidHandle;
                if (registers[source].Owner is null) return M1ExecutionStatus.OwnershipViolation;
                if (source == destination) return M1ExecutionStatus.Success;
                if (registers[destination].Owner is not null) return M1ExecutionStatus.OwnershipViolation;
                var original = registers[source];
                status = FromHandle(table.TryMove(ref original, out var moved));
                if (status == M1ExecutionStatus.Success) registers[source] = original;
                if (status == M1ExecutionStatus.Success) registers[destination] = moved;
                return status;
            case M1HostService.ObjectLoad:
            case M1HostService.ObjectStore:
                if (table.TryBorrow(reference, out _) != M1HandleStatus.Success)
                    return M1ExecutionStatus.InvalidHandle;
                if (table.TryInspect(reference, out var descriptor, out _) != M1HandleStatus.Success ||
                    descriptor.Type != WordObjectType)
                    return M1ExecutionStatus.ObjectTypeMismatch;
                status = ReadNumeric(c, 3, out long offset);
                if (status != M1ExecutionStatus.Success) return status;
                if (offset < 0 || offset >= descriptor.LogicalLength)
                    return M1ExecutionStatus.ObjectBounds;
                if (request.Kind == M1HostService.ObjectLoad)
                {
                    status = FromHandle(table.TryReadWord(reference, (int)offset, out long loaded));
                    return status == M1ExecutionStatus.Success ? WriteNumeric(c, 2, loaded) : status;
                }
                status = ReadNumeric(c, 2, out long data);
                if (status != M1ExecutionStatus.Success) return status;
                return FromHandle(table.TryWriteWord(reference, (int)offset, data));
            default:
                throw new InvalidOperationException("Unrecognized validated ownership request.");
        }
    }
}
