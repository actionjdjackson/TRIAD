using Triad.Architecture;
using static Triad.TernaryVm.M1.M1ExecutionStatus;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Processor-side guest bindings for dedicated shared pages, read-only grant offers,
/// revocation and sequencing.
/// </summary>
internal sealed partial class M1Processor
{
    internal const long CreateSharedSelector = 4385, GrantSelector = 4386, AcceptGrantSelector = 4387,
        ReleaseSharedSelector = 4388, RevokeSelector = 4389, PublishSelector = 4390, AcquireSelector = 4391;

    /// <summary>
    /// Map selectors 4385 through 4391 to shared-service requests and validate their numeric
    /// register operands before protected entry.
    /// </summary>
    private M1ExecutionStatus ExecuteShared(Context c, long selector)
    {
        var kind = selector switch
        {
            CreateSharedSelector => M1HostService.CreateShared,
            GrantSelector => M1HostService.Grant,
            AcceptGrantSelector => M1HostService.AcceptGrant,
            ReleaseSharedSelector => M1HostService.ReleaseShared,
            RevokeSelector => M1HostService.Revoke,
            PublishSelector => M1HostService.Publish,
            AcquireSelector => M1HostService.Acquire,
            _ => throw new InvalidOperationException()
        };
        long first = 0, second = 0;
        if (kind is M1HostService.CreateShared or M1HostService.AcceptGrant or M1HostService.Revoke)
        {
            var status = ReadNumeric(c,0,out first);
            if (status != Success) return FinishAttempt(c,status);
            if (first <= 0 || (kind == M1HostService.CreateShared &&
                first > ExpandedMemoryGeometry.LogicalWords / ExpandedMemoryGeometry.PageWords))
                return FinishAttempt(c,InvalidSystemCall);
        }
        if (kind is M1HostService.CreateShared or M1HostService.Grant or M1HostService.AcceptGrant or M1HostService.Acquire)
        {
            var status = ReadNumeric(c,2,out second);
            if (status != Success) return FinishAttempt(c,status);
            if ((kind is M1HostService.Grant or M1HostService.Acquire) && second <= 0)
                return FinishAttempt(c,InvalidSystemCall);
        }
        var entered = EnterValidatedService(c,new(kind,first,second),out var ticket);
        return entered == Success ? TryCompleteService(ticket,[]) : entered;
    }

    /// <summary>
    /// Check declared numeric output registers, invoke the authenticated shared operation and
    /// publish only its designated results.
    /// </summary>
    private static M1ExecutionStatus CompleteShared(ServiceFrame frame)
    {
        var kind = frame.Request.Kind;
        int output = kind switch
        {
            M1HostService.Grant or M1HostService.AcceptGrant or M1HostService.Acquire => 3,
            M1HostService.Publish => 2,
            _ => -1
        };
        if (output >= 0 && frame.Registers[output].Owner is not null) return OwnershipViolation;
        var status = frame.Root.ApplyShared(frame.Ticket, out var receipt, out long value);
        if (status != Success) return status;
        if (kind is M1HostService.CreateShared or M1HostService.AcceptGrant or
            M1HostService.ReleaseShared or M1HostService.Revoke)
            frame.Caller.Registers[0] = receipt;
        if (output >= 0) frame.Caller.Registers[output] = M1ReferenceWord.Numeric(value);
        return Success;
    }

    /// <summary>
    /// Authenticate the saved shared request and its caller root, returning the frozen r0
    /// reference to the trusted context.
    /// </summary>
    internal bool ReadSharedFrame(M1ServiceTicket ticket, M1ContextMemory root,
        out M1HostRequest request, out M1ReferenceWord reference)
    {
        request = default;
        reference = default;
        if (!ValidateReturn(ticket,out var frame) || frame.Root != root ||
            frame.Request.Kind is < M1HostService.CreateShared or > M1HostService.Acquire) return false;
        request = frame.Request;
        reference = frame.Registers[0];
        return true;
    }
}
