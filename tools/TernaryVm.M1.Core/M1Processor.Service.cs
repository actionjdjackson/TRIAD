namespace Triad.TernaryVm.M1;

/// <summary>
/// Protected service entry, frozen caller snapshot validation, dispatch and single-use return
/// logic.
/// </summary>
internal sealed partial class M1Processor
{
    // Saved caller state and protected continuation are never supplied by the
    // guest, nor returned through a ticket. Memory is the private root identity.
    /// <summary>
    /// Frozen trusted snapshot of the scheduled caller, including memory identity,
    /// continuation, register witnesses and request; exposes only an opaque single-use ticket.
    /// </summary>
    /// <param name="caller">Scheduled caller after the instruction admission checks.</param>
    /// <param name="request">Validated operation request and numeric arguments.</param>
    private sealed class ServiceFrame(Context caller, M1HostRequest request)
    {
        /// <summary>
        /// Exact scheduled processor context captured on entry.
        /// </summary>
        internal Context Caller { get; } = caller;
        /// <summary>
        /// Private caller memory root captured on entry.
        /// </summary>
        internal M1ContextMemory Root { get; } = caller.Memory;
        /// <summary>
        /// Opaque caller process incarnation.
        /// </summary>
        internal M1Incarnation Incarnation { get; } = caller.Memory.Incarnation;
        /// <summary>
        /// Caller processor mode saved before kernel entry.
        /// </summary>
        internal M1ProcessorMode Mode { get; } = caller.Mode;
        /// <summary>
        /// Caller accounting-context identifier saved before entry.
        /// </summary>
        internal int Account { get; } = caller.Account;
        /// <summary>
        /// Program counter of the admitted service attempt.
        /// </summary>
        internal long FaultPc { get; } = caller.Pc;
        /// <summary>
        /// Validated next instruction address, one word beyond the faulting PC.
        /// </summary>
        internal long Continuation { get; } = caller.Pc + 1;
        /// <summary>
        /// Saved absolute stack pointer in logical words.
        /// </summary>
        internal int Sp { get; } = caller.Memory.StackPointer;
        /// <summary>
        /// Saved instruction budget after admission.
        /// </summary>
        internal long Budget { get; } = caller.Budget;
        /// <summary>
        /// Saved total attempted instruction count.
        /// </summary>
        internal long Steps { get; } = caller.Steps;
        /// <summary>
        /// Snapshot of the register bank including opaque capability witnesses.
        /// </summary>
        internal M1ReferenceWord[] Registers { get; } = caller.Registers.ToArray();
        /// <summary>
        /// Fixed operation requested through the protected service frame.
        /// </summary>
        internal M1HostRequest Request { get; } = request;
        /// <summary>
        /// Opaque identity token authenticating this specific service frame.
        /// </summary>
        internal M1ServiceTicket Ticket { get; } = new();

        /// <summary>
        /// Install or compare the modeled service-frame snapshot against the saved trusted
        /// caller and request.
        /// </summary>
        /// <param name="install">True to install modeled snapshot; false to check equality to the saved witness.</param>
        /// <returns>True in host mode or when modeled frame installation/comparison succeeds.</returns>
        internal bool CheckSnapshot(bool install = false) =>
            Root.Execution?.FrameMatches(install, Incarnation.ProcessId, Mode, Account, FaultPc,
                Continuation, Sp, Budget, Steps, Request, Registers) ?? true;

        /// <summary>
        /// Clear the consumed modeled frame and mark the caller scheduled outside kernel
        /// mode.
        /// </summary>
        internal void Leave()
        {
            Root.Execution?.Clear(M1ExecutionMap.Frame, M1ExecutionMap.FrameSize);
            Root.Execution?.Write(M1ExecutionMap.Scheduled, [1]);
        }
    }

    /// <summary>
    /// Validate caller incarnation, saved state, registers, budget and executable
    /// continuation before dispatching a service.
    /// </summary>
    /// <param name="frame">Candidate protected service frame.</param>
    /// <returns>True only if caller, root, mode, scheduling, counters, registers and executable continuation still agree.</returns>
    private bool FrameValid(ServiceFrame frame) =>
        ReferenceEquals(current, frame.Caller) &&
        kernel.IsLive(frame.Root) && frame.CheckSnapshot() &&
        (frame.Root.Execution is null || frame.Root.Execution.Word(M1ExecutionMap.Scheduled) == 2) &&
        ReferenceEquals(frame.Root, frame.Caller.Memory) &&
        ReferenceEquals(frame.Incarnation, frame.Root.Incarnation) &&
        frame.Caller.Mode == frame.Mode && frame.Caller.Account == frame.Account &&
        frame.Caller.Pc == frame.FaultPc && frame.Caller.Fault is null && !frame.Caller.Halted &&
        frame.Root.StackPointer == frame.Sp &&
        frame.Caller.Budget == frame.Budget && frame.Caller.Steps == frame.Steps &&
        frame.Registers.SequenceEqual(frame.Caller.Registers) &&
        frame.Root.TryFetch(frame.Continuation, out _) == M1MemoryStatus.Success;

    /// <summary>
    /// Enter a trusted harness service through the same budget and fetch gate as an
    /// instruction attempt.
    /// </summary>
    /// <param name="request">Trusted harness request, limited to Probe or Copy.</param>
    /// <param name="ticket">Receives opaque service ticket on success; null otherwise.</param>
    /// <returns>Status of instruction admission, request and continuation validation.</returns>
    internal M1ExecutionStatus TryEnterService(M1HostRequest request, out M1ServiceTicket? ticket)
    {
        ticket = null;
        var status = BeginAttempt(out var c);
        if (status != M1ExecutionStatus.Success) return status;
        return EnterAfterAttempt(c!, request, out ticket);
    }

    /// <summary>
    /// Validate the limited harness Probe or Copy request following an admitted instruction
    /// attempt.
    /// </summary>
    /// <param name="c">Scheduled caller after one charged attempt.</param>
    /// <param name="request">Limited harness request with validated operation shape required.</param>
    /// <param name="ticket">Receives service ticket only on success.</param>
    /// <returns>Status of request validation and protected entry.</returns>
    private M1ExecutionStatus EnterAfterAttempt(Context c, M1HostRequest request, out M1ServiceTicket? ticket)
    {
        ticket = null;
        if (request.Kind is not (M1HostService.Probe or M1HostService.Copy) ||
            (request.Kind == M1HostService.Probe && (request.Source != 0 || request.Destination != 0 || request.Count != 0)) ||
            (request.Kind == M1HostService.Copy && request.Count < 0))
            return FinishAttempt(c!, M1ExecutionStatus.InvalidSystemCall);
        return EnterValidatedService(c, request, out ticket);
    }

    /// <summary>
    /// Validate continuation fetch before capturing caller state and entering the single
    /// protected kernel frame; return an opaque ticket.
    /// </summary>
    /// <param name="c">Admitted scheduled caller context.</param>
    /// <param name="request">Validated fixed service request.</param>
    /// <param name="ticket">Receives opaque ticket after protected frame publication; otherwise null.</param>
    /// <returns>Success or continuation validation status.</returns>
    private M1ExecutionStatus EnterValidatedService(Context c, M1HostRequest request, out M1ServiceTicket? ticket)
    {
        ticket = null;
        // The fixed trusted host vector refuses entry at a nonexecutable
        // continuation. No service mutation can precede this check.
        var status = FromMemory(c.Memory.TryFetch(c.Pc + 1, out _));
        if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
        var frame = new ServiceFrame(c, request);
        frame.CheckSnapshot(install: true);
        c.Memory.Execution?.Write(M1ExecutionMap.Scheduled, [2]);
        kernelStack.Push(frame);
        ticket = frame.Ticket;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Handle a missing, corrupt or foreign return ticket by stopping only the scheduled
    /// caller, without applying untrusted state.
    /// </summary>
    /// <returns>NoContext if no caller is scheduled; otherwise PrivilegeViolation, stopping the active caller when applicable.</returns>
    private M1ExecutionStatus BadReturn()
    {
        // Only the scheduled caller is affected. A foreign/fabricated ticket
        // is never looked up or used to select another process.
        if (kernelStack.TryPop(out var frame))
        {
            frame.Leave();
            // The live bank was frozen, not swapped for a guest-controlled
            // bank. The protected snapshot remains authoritative for valid
            // fields; no input return state is applied.
            return Stop(frame.Caller, M1ExecutionStatus.PrivilegeViolation, frame.Continuation);
        }
        if (current is null) return M1ExecutionStatus.NoContext;
        if (current.Halted || current.Fault is not null) return M1ExecutionStatus.PrivilegeViolation;
        return Stop(current, M1ExecutionStatus.PrivilegeViolation, null);
    }

    /// <summary>
    /// Authenticate the current protected service frame by exact ticket identity and full
    /// saved-state validation.
    /// </summary>
    /// <param name="ticket">Candidate opaque service ticket, possibly null or stale.</param>
    /// <param name="frame">Receives authenticated active frame on success; null otherwise.</param>
    /// <returns>True when exact ticket identity and full saved state agree.</returns>
    private bool ValidateReturn(M1ServiceTicket? ticket, out ServiceFrame frame)
    {
        if (kernelStack.TryPeek(out var saved) && ReferenceEquals(saved.Ticket, ticket) && FrameValid(saved))
        {
            frame = saved;
            return true;
        }
        frame = null!;
        return false;
    }

    // Test-only host Probe contract declares r0 as its single numeric output.
    // Copy declares none; its guest ABI is bound only by the M1 decoder.
    // Complete validates the ENTIRE return before dispatching the operation.
    // No external effect callback is accepted and no arbitrary return state is
    // supplied. Copy uses only the saved caller's private root.
    /// <summary>
    /// Authenticate a service return before dispatching its fixed effect. Only the harness
    /// Probe accepts a caller-supplied numeric r0 output; all other outputs are derived from
    /// the saved request.
    /// </summary>
    /// <param name="ticket">Opaque active service ticket.</param>
    /// <param name="outputs">Declared numeric output span for Probe, empty for other services.</param>
    /// <returns>Success with continuation restored, or status of rejected return or operation fault.</returns>
    internal M1ExecutionStatus TryCompleteService(M1ServiceTicket? ticket, ReadOnlySpan<M1RegisterOutput> outputs)
    {
        if (!ValidateReturn(ticket, out var frame)) return BadReturn();
        if (frame.Request.Kind == M1HostService.Probe)
        {
            if (outputs.Length != 1 || outputs[0].Register != 0 || !WordValid(outputs[0].Word))
                return BadReturn();
            if (frame.Registers[0].Owner is not null)
                return FinishService(frame, M1ExecutionStatus.OwnershipViolation);
            frame.Caller.Registers[0] = M1ReferenceWord.Numeric(outputs[0].Word);
            return FinishService(frame, M1ExecutionStatus.Success);
        }

        if (!outputs.IsEmpty) return BadReturn();
        var request = frame.Request;
        if (request.Kind is >= M1HostService.CreateShared and <= M1HostService.Acquire)
            return FinishService(frame, CompleteShared(frame));
        if (request.Kind is M1HostService.PlacePages or M1HostService.CollectPlacement)
            return FinishService(frame, CompletePlacement(frame));
        if (request.Kind == M1HostService.AssignQuota)
            return FinishService(frame, kernel.AssignFromFrame(frame.Ticket));
        var status = request.Kind == M1HostService.Copy
            ? FromMemory(frame.Root.TryCopy(request.Source, request.Destination, request.Count))
            : CompleteOwnershipService(frame);
        return FinishService(frame, status);
    }

    // Trusted cancellation/denial, not a guest-selected fault or new PC.
    /// <summary>
    /// Deny a validated active service through the trusted entry and consume its frame without
    /// applying an operation effect.
    /// </summary>
    /// <param name="ticket">Candidate opaque service ticket.</param>
    /// <returns>AccessDenied for a valid frame; bad-return status otherwise.</returns>
    internal M1ExecutionStatus TryDenyService(M1ServiceTicket? ticket)
    {
        if (!ValidateReturn(ticket, out var frame)) return BadReturn();
        return FinishService(frame, M1ExecutionStatus.AccessDenied);
    }

    /// <summary>
    /// Consume the expected frame; stop at the faulting PC on denial or resume at its
    /// validated continuation on success.
    /// </summary>
    /// <param name="frame">Exact active protected frame being consumed.</param>
    /// <param name="status">Result status of the authorized service dispatch.</param>
    /// <returns>Same status, resuming at the saved continuation after success or stopping the caller on denial.</returns>
    private M1ExecutionStatus FinishService(ServiceFrame frame, M1ExecutionStatus status)
    {
        if (!ReferenceEquals(kernelStack.Pop(), frame))
            throw new InvalidOperationException("Kernel frame changed during serialized service.");
        frame.Leave();
        // All non-output registers, SP, roots, credentials and budget remain in
        // their frozen process state. Success publishes only declared outputs.
        if (status != M1ExecutionStatus.Success) return Stop(frame.Caller, status, frame.Continuation);
        frame.Caller.Pc = frame.Continuation;
        return M1ExecutionStatus.Success;
    }
}
