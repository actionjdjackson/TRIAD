namespace Triad.TernaryVm.M1;

/// <summary>
/// Processor privilege levels assigned by the trusted scheduler, separate from account
/// numbers.
/// </summary>
internal enum M1ProcessorMode { User = -1, Supervisor = 0, Kernel = 1 }
/// <summary>
/// Guest execution and trusted scheduler outcomes, including protected-boundary, numeric,
/// memory and explicit trap states.
/// </summary>
internal enum M1ExecutionStatus
{
    Success, NoContext, ContextStopped, InvalidHandle, InvalidSystemCall,
    VmInstructionLimit, InvalidProgramCounter, UnmappedAddress, AccessDenied,
    InvalidOpcode, PrivilegeViolation, OwnershipViolation, MemoryBounds,
    StackBounds, MemoryLimitExceeded, ObjectBusy,
    InvalidEncoding, ArithmeticOverflow, DivideByZero, ExplicitTrap, TirInstructionLimit,
    InvalidAllocationSize, IndexOutOfBounds, BufferTypeMismatch, InvalidFloatEncoding, InvalidFloatConversion,
    HandleLimitExceeded, ReferenceOverflow, ObjectBounds, ObjectTypeMismatch
}
/// <summary>
/// Trusted fault recovery choices: retry faulting instruction or continue at recorded
/// successor.
/// </summary>
internal enum M1Recovery { Retry, Continue }
/// <summary>
/// Fault status, faulting instruction address and optional validated recovery destination.
/// </summary>
internal readonly record struct M1Fault(M1ExecutionStatus Status, long Pc, long? Continuation);
/// <summary>
/// Read-only register diagnostic containing a numeric word and provenance flags, not a
/// transferable capability.
/// </summary>
internal readonly record struct M1RegisterObservation(long Word, bool Tagged, bool Owned);
/// <summary>
/// Immutable observation of scheduled context credentials, execution counters, PC/SP, stop
/// state and copied register diagnostics.
/// </summary>
internal sealed record M1ProcessorObservation(
    M1ProcessorMode Mode, int Account, long Pc, int Sp, long Steps, long Budget,
    M1Fault? Fault, IReadOnlyList<M1RegisterObservation> Registers, bool Halted = false);

// Host harness request kinds only: neither guest opcode nor SYS selector values.
// The trusted decoder/binding selects a contract; it does not allow the
// guest to choose a vector, output register set, target root or return state.
internal enum M1HostService { Probe, Copy, RequestPages, ReleasePages, CreateObject, RetainObject, ReleaseObject, MoveOwner, ObjectLoad, ObjectStore, AssignQuota,
    CreateShared, Grant, AcceptGrant, ReleaseShared, Revoke, Publish, Acquire, PlacePages, CollectPlacement, SpillObject, BorrowObject, TakeObject }
/// <summary>
/// Validated host dispatch request; operand meanings depend on the selected service and are
/// not arbitrary return state.
/// </summary>
internal readonly record struct M1HostRequest(M1HostService Kind, long Source = 0, long Destination = 0, long Count = 0);
/// <summary>
/// Harness-declared numeric service output identified by destination register.
/// </summary>
internal readonly record struct M1RegisterOutput(int Register, long Word);
/// <summary>
/// Opaque single-frame identity witness; holds no caller state or authority to choose a
/// process.
/// </summary>
internal sealed class M1ServiceTicket { }

/// <summary>
/// Kernel integration of processor scheduling and context-incarnation liveness.
/// </summary>
internal sealed partial class M1MemoryKernel
{
    private M1Processor? processor;
    internal M1Processor Processor => processor ??= new(this);
    /// <summary>
    /// Verify that a context is not closed and is the exact active instance in the kernel
    /// directory.
    /// </summary>
    internal bool IsLive(M1ContextMemory memory) =>
        !memory.Closed && contexts.TryGetValue(memory.Incarnation.ProcessId, out var found) &&
        ReferenceEquals(memory, found);
}

/// <summary>
/// Serialized, isolated P3 host-reference processor. Only the trusted scheduler and
/// isolated guest decoder use these methods.
/// </summary>
internal sealed partial class M1Processor(M1MemoryKernel kernel)
{
    internal const int RegisterCount = 9;

    /// <summary>
    /// Saved per-context execution state, using protected modeled words where enabled and a
    /// separate host reference otherwise.
    /// </summary>
    private sealed class Context
    {
        private readonly M1ExecutionMap? map;
        private readonly M1ProcessorMode hostMode;
        private readonly int hostAccount;
        private long pc, budget, steps;
        private M1Fault? fault;
        private bool halted;

        /// <summary>
        /// Initialize register bank, trusted mode/account, entry PC and initial instruction
        /// budget for an activated image.
        /// </summary>
        internal Context(M1ContextMemory memory, M1ProcessorMode mode, int account, long limit)
        {
            Memory = memory;
            map = memory.Execution;
            Registers = new(map);
            if (map is null)
            {
                hostMode = mode;
                hostAccount = account;
            }
            else map.Write(M1ExecutionMap.Mode, [(long)mode, account]);
            Pc = memory.Image!.Value.EntryPoint;
            Budget = limit;
        }

        internal M1ContextMemory Memory { get; }
        internal M1RegisterBank Registers { get; }
        internal M1ProcessorMode Mode => map is null ? hostMode : map.Word(M1ExecutionMap.Mode) switch
        {
            -1 => M1ProcessorMode.User,
            0 => M1ProcessorMode.Supervisor,
            _ => throw new InvalidOperationException("Invalid saved mode.")
        };
        internal int Account => map is null ? hostAccount : checked((int)map.Word(M1ExecutionMap.Account));
        internal long Pc
        {
            get => map?.Word(M1ExecutionMap.Pc) ?? pc;
            set { if (map is null) pc = value; else map.Write(M1ExecutionMap.Pc, [value]); }
        }
        internal long Budget
        {
            get => map?.Counter(M1ExecutionMap.Budget) ?? budget;
            set { if (map is null) budget = value; else map.SetCounter(M1ExecutionMap.Budget, value); }
        }
        internal long Steps
        {
            get => map?.Counter(M1ExecutionMap.Steps) ?? steps;
            set { if (map is null) steps = value; else map.SetCounter(M1ExecutionMap.Steps, value); }
        }
        internal M1Fault? Fault
        {
            get => map is null ? fault : map.ReadFault();
            set
            {
                if (map is null) fault = value;
                else if (value is { } f) map.Write(M1ExecutionMap.Fault, [(long)f.Status, f.Pc, f.Continuation ?? -1]);
                else map.Clear(M1ExecutionMap.Fault, 3);
            }
        }
        internal bool Halted
        {
            get => map is null ? halted : map.Word(M1ExecutionMap.Halted) switch
            {
                0 => false, 1 => true, _ => throw new InvalidOperationException("Invalid halt flag.")
            };
            set { if (map is null) halted = value; else map.Write(M1ExecutionMap.Halted, [value ? 1 : 0]); }
        }

        /// <summary>
        /// Reconcile modeled scheduled-state marker with the trusted scheduler and
        /// kernel-frame state.
        /// </summary>
        internal void CheckSchedule(bool selected, bool inKernel)
        {
            if (map is not null && map.Word(M1ExecutionMap.Scheduled) != (inKernel ? 2 : selected ? 1 : 0))
                throw new InvalidOperationException("Invalid scheduled processor mode.");
        }
    }

    private readonly Dictionary<M1ContextMemory, Context> states = new();
    private Context? current;
    // Separate protected host kernel stack. Exactly one non-nested service frame
    // may be live; this is not a guest-addressable payload stack.
    private readonly Stack<ServiceFrame> kernelStack = new();
    internal int KernelDepth => kernelStack.Count;
    internal int? CurrentPid => current?.Memory.Incarnation.ProcessId;
    internal M1ProcessorMode? Mode => kernelStack.Count != 0 ? M1ProcessorMode.Kernel : current?.Mode;

    // Kernel assigns processor mode and account; neither is derived from the
    // other. In particular even account 1 cannot choose Kernel mode.
    internal M1ExecutionStatus TryRegister(M1ContextMemory memory, M1ProcessorMode mode, int account, long budget)
    {
        if (!kernel.IsLive(memory) || memory.Image is null) return M1ExecutionStatus.InvalidHandle;
        if (mode is not (M1ProcessorMode.User or M1ProcessorMode.Supervisor))
            return M1ExecutionStatus.PrivilegeViolation;
        if (account <= 0 || budget < 0) return M1ExecutionStatus.InvalidSystemCall;
        if (states.ContainsKey(memory)) return M1ExecutionStatus.ObjectBusy;
        states.Add(memory, new(memory, mode, account, budget));
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Select a live registered runnable context while no service frame is active; update
    /// modeled scheduled markers.
    /// </summary>
    internal M1ExecutionStatus TrySchedule(M1ContextMemory memory)
    {
        if (kernelStack.Count != 0) return M1ExecutionStatus.PrivilegeViolation;
        if (!kernel.IsLive(memory) || !states.TryGetValue(memory, out var state))
            return M1ExecutionStatus.InvalidHandle;
        if (state.Halted || state.Fault is not null) return M1ExecutionStatus.ContextStopped;
        current?.CheckSchedule(true, false);
        state.CheckSchedule(ReferenceEquals(current, state), false);
        current?.Memory.Execution?.Clear(M1ExecutionMap.Scheduled, 1);
        state.Memory.Execution?.Write(M1ExecutionMap.Scheduled, [1]);
        current = state;
        return M1ExecutionStatus.Success;
    }

    // Trusted diagnostics only; values/flags are copied and no owning token,
    // mutable register bank, frame or root is exposed.
    internal M1ExecutionStatus TryObserve(M1ContextMemory memory, out M1ProcessorObservation? observation)
    {
        observation = null;
        if (!kernel.IsLive(memory) || !states.TryGetValue(memory, out var c))
            return M1ExecutionStatus.InvalidHandle;
        observation = new(c.Mode, c.Account, c.Pc, c.Memory.StackPointer, c.Steps, c.Budget, c.Fault,
            Array.AsReadOnly(c.Registers.Select(r => new M1RegisterObservation(r.Word, r.Tag is not null, r.Owner is not null)).ToArray()), c.Halted);
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Require a scheduled, unstopped guest context and prohibit guest operations while
    /// inside the kernel.
    /// </summary>
    private M1ExecutionStatus Guest(out Context? c)
    {
        c = current;
        c?.CheckSchedule(true, kernelStack.Count != 0);
        if (c is null) return M1ExecutionStatus.NoContext;
        if (kernelStack.Count != 0) return M1ExecutionStatus.PrivilegeViolation;
        if (c.Halted || c.Fault is not null) return M1ExecutionStatus.ContextStopped;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Map expected memory-kernel outcomes to their corresponding execution statuses.
    /// </summary>
    internal static M1ExecutionStatus FromMemory(M1MemoryStatus status) => status switch
    {
        M1MemoryStatus.Success => M1ExecutionStatus.Success,
        M1MemoryStatus.InvalidHandle => M1ExecutionStatus.InvalidHandle,
        M1MemoryStatus.InvalidSystemCall => M1ExecutionStatus.InvalidSystemCall,
        M1MemoryStatus.MemoryBounds => M1ExecutionStatus.MemoryBounds,
        M1MemoryStatus.UnmappedAddress => M1ExecutionStatus.UnmappedAddress,
        M1MemoryStatus.AccessDenied => M1ExecutionStatus.AccessDenied,
        M1MemoryStatus.MemoryLimitExceeded => M1ExecutionStatus.MemoryLimitExceeded,
        M1MemoryStatus.HandleLimitExceeded => M1ExecutionStatus.HandleLimitExceeded,
        M1MemoryStatus.ObjectBusy => M1ExecutionStatus.ObjectBusy,
        M1MemoryStatus.InvalidProgramCounter => M1ExecutionStatus.InvalidProgramCounter,
        M1MemoryStatus.StackBounds => M1ExecutionStatus.StackBounds,
        M1MemoryStatus.OwnershipViolation => M1ExecutionStatus.OwnershipViolation,
        _ => throw new InvalidOperationException("Unexpected execution-time memory status.")
    };

    /// <summary>
    /// Stop a context with a precise fault at its current PC and optional recovery
    /// continuation.
    /// </summary>
    private static M1ExecutionStatus Stop(Context c, M1ExecutionStatus status, long? continuation)
    {
        c.Fault = new(status, c.Pc, continuation);
        return status;
    }

    // The guest decoder and trusted decoded-event harness share this gate for
    // each attempted instruction. Budget comes before fetch; all successfully
    // admitted attempts, even fetch faults, cost exactly one guest step.
    private M1ExecutionStatus BeginAttempt(out Context? c) => BeginAttempt(out c, out _);

    /// <summary>
    /// Check runnable state and budget before charging one attempt and fetching the
    /// instruction word; fetch faults have no continuation.
    /// </summary>
    private M1ExecutionStatus BeginAttempt(out Context? c, out long word)
    {
        word = 0;
        var status = Guest(out c);
        if (status != M1ExecutionStatus.Success) return status;
        if (c!.Steps >= c.Budget) return Stop(c, M1ExecutionStatus.VmInstructionLimit, null);
        c.Steps++;
        status = FromMemory(c.Memory.TryFetch(c.Pc, out word));
        return status == M1ExecutionStatus.Success ? status : Stop(c, status, null);
    }

    /// <summary>
    /// Advance PC after a successful ordinary instruction, or record its precise fault and
    /// candidate successor on denial.
    /// </summary>
    private static M1ExecutionStatus FinishAttempt(Context c, M1ExecutionStatus status)
    {
        long next = c.Pc + 1;
        if (status != M1ExecutionStatus.Success) return Stop(c, status, next);
        c.Pc = next;
        return M1ExecutionStatus.Success;
    }

    // Synthetic decoded events retained for protected-boundary verification.
    internal M1ExecutionStatus TryAdvance()
    {
        var status = BeginAttempt(out var c);
        return status == M1ExecutionStatus.Success ? FinishAttempt(c!, status) : status;
    }

    /// <summary>
    /// Harness event that charges an admitted instruction and stops it with an invalid-opcode
    /// fault.
    /// </summary>
    internal M1ExecutionStatus TryInvalidOpcode()
    {
        var status = BeginAttempt(out var c);
        return status == M1ExecutionStatus.Success ? FinishAttempt(c!, M1ExecutionStatus.InvalidOpcode) : status;
    }

    /// <summary>
    /// Harness event that tests denial of guest edits to protected state through the normal
    /// attempt gate.
    /// </summary>
    internal M1ExecutionStatus TryProtectedEdit()
    {
        var status = BeginAttempt(out var c);
        return status == M1ExecutionStatus.Success ? FinishAttempt(c!, M1ExecutionStatus.PrivilegeViolation) : status;
    }

    /// <summary>
    /// Check an architectural register index against the nine-register bank.
    /// </summary>
    private static bool RegisterValid(int r) => r >= 0 && r < RegisterCount;
    /// <summary>
    /// Check a scalar against the signed 27-trit range.
    /// </summary>
    private static bool WordValid(long word) => word >= -M1LocalHandle.MaximumWord && word <= M1LocalHandle.MaximumWord;

    /// <summary>
    /// Harness numeric-write event with instruction attempt accounting and operand
    /// validation.
    /// </summary>
    internal M1ExecutionStatus TryNumericWrite(int register, long word)
    {
        var status = BeginAttempt(out var c);
        if (status != M1ExecutionStatus.Success) return status;
        if (!RegisterValid(register) || !WordValid(word))
            return FinishAttempt(c!, M1ExecutionStatus.InvalidOpcode);
        return FinishAttempt(c!, WriteNumeric(c!, register, word));
    }

    /// <summary>
    /// Harness register-copy event using the same borrow and destination-owner rules as the
    /// guest MOVE instruction.
    /// </summary>
    internal M1ExecutionStatus TryRegisterMove(int source, int destination)
    {
        var status = BeginAttempt(out var c);
        if (status != M1ExecutionStatus.Success) return status;
        if (!RegisterValid(source) || !RegisterValid(destination))
            return FinishAttempt(c!, M1ExecutionStatus.InvalidOpcode);
        return FinishAttempt(c!, MoveRegister(c!, source, destination));
    }

    /// <summary>
    /// Replace a register with a numeric word only if no live owner occupies it; do not
    /// propagate a tag.
    /// </summary>
    private static M1ExecutionStatus WriteNumeric(Context c, int register, long word)
    {
        if (c.Registers[register].Owner is not null) return M1ExecutionStatus.OwnershipViolation;
        c.Registers[register] = M1ReferenceWord.Numeric(word);
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Copy numeric data or a validated borrow into a register, preserving an existing owner
    /// on self-copy and forbidding destructive overwrite.
    /// </summary>
    private static M1ExecutionStatus MoveRegister(Context c, int source, int destination)
    {
        var value = c.Registers[source];
        if (value.Tag is not null && c.Memory.Handles.TryBorrow(value, out value) != M1HandleStatus.Success)
            return M1ExecutionStatus.InvalidHandle;
        if (source == destination) return M1ExecutionStatus.Success;
        if (c.Registers[destination].Owner is not null)
            return M1ExecutionStatus.OwnershipViolation;
        c.Registers[destination] = value;
        return M1ExecutionStatus.Success;
    }

    // Trusted setup/transfer boundary for future allocating and typed-entry
    // services. No naked numeric tag minting. Transfer consumes the caller's
    // original owner token before publishing its replacement in the bank.
    internal M1ExecutionStatus TryMoveOwnerIn(int register, ref M1ReferenceWord owner)
    {
        var status = Guest(out var c);
        if (status != M1ExecutionStatus.Success) return status;
        if (!RegisterValid(register)) return M1ExecutionStatus.InvalidSystemCall;
        if (c!.Memory.Handles.TryBorrow(owner, out _) != M1HandleStatus.Success)
            return M1ExecutionStatus.InvalidHandle;
        if (owner.Owner is null || c.Registers[register].Owner is not null)
            return M1ExecutionStatus.OwnershipViolation;
        if (c.Memory.Handles.TryMove(ref owner, out var moved) != M1HandleStatus.Success)
            throw new InvalidOperationException("Register owner changed after preflight.");
        c.Registers[register] = moved;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Transfer an owner out of the selected guest register using the protected table and
    /// clear its source.
    /// </summary>
    internal M1ExecutionStatus TryTakeOwnerOut(int register, out M1ReferenceWord owner)
    {
        owner = default;
        var status = Guest(out var c);
        if (status != M1ExecutionStatus.Success) return status;
        if (!RegisterValid(register)) return M1ExecutionStatus.InvalidSystemCall;
        if (c!.Registers[register].Owner is null) return M1ExecutionStatus.OwnershipViolation;
        var source = c.Registers[register];
        if (c.Memory.Handles.TryMove(ref source, out owner) != M1HandleStatus.Success)
            throw new InvalidOperationException("Register lost its protected owner.");
        c.Registers[register] = source;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Inspect a register as a borrow for trusted harness use; accept canonical null but
    /// never export its owner token.
    /// </summary>
    internal M1ExecutionStatus TryBorrowRegister(int register, out M1ReferenceWord borrow)
    {
        borrow = default;
        var status = Guest(out var c);
        if (status != M1ExecutionStatus.Success) return status;
        if (!RegisterValid(register)) return M1ExecutionStatus.InvalidSystemCall;
        var value = c!.Registers[register];
        if (value == default) return M1ExecutionStatus.Success;
        return c.Memory.Handles.TryBorrow(value, out borrow) == M1HandleStatus.Success
            ? M1ExecutionStatus.Success : M1ExecutionStatus.InvalidHandle;
    }

    // Trusted recovery may retry the faulting instruction or continue at its
    // recorded executable successor. A fetch/budget failure has no continuation.
    internal M1ExecutionStatus TryRecover(M1ContextMemory memory, M1Recovery recovery)
    {
        if (kernelStack.Count != 0) return M1ExecutionStatus.PrivilegeViolation;
        if (!kernel.IsLive(memory) || !states.TryGetValue(memory, out var c))
            return M1ExecutionStatus.InvalidHandle;
        if (c.Fault is not { } fault) return M1ExecutionStatus.InvalidSystemCall;
        if (recovery is not (M1Recovery.Retry or M1Recovery.Continue)) return M1ExecutionStatus.InvalidSystemCall;
        long? target = recovery == M1Recovery.Retry ? fault.Pc : fault.Continuation;
        if (target is null) return M1ExecutionStatus.InvalidProgramCounter;
        var status = FromMemory(c.Memory.TryFetch(target.Value, out _));
        if (status != M1ExecutionStatus.Success) return status;
        c.Pc = target.Value;
        c.Fault = null;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Extend a live context's budget through trusted recovery, checking positive increment
    /// and Int64 overflow outside kernel service.
    /// </summary>
    internal M1ExecutionStatus TryExtendBudget(M1ContextMemory memory, long additional)
    {
        if (kernelStack.Count != 0) return M1ExecutionStatus.PrivilegeViolation;
        if (!kernel.IsLive(memory) || !states.TryGetValue(memory, out var c))
            return M1ExecutionStatus.InvalidHandle;
        if (additional <= 0 || additional > long.MaxValue - c.Budget)
            return M1ExecutionStatus.InvalidSystemCall;
        c.Budget += additional;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Detach the exiting context's processor state and cancel its active frame; context
    /// teardown consumes the owners.
    /// </summary>
    internal void OnExit(M1ContextMemory memory)
    {
        if (!states.Remove(memory, out var c)) return;
        if (ReferenceEquals(current, c))
        {
            kernelStack.Clear();
            current = null;
        }
        // Context.Close consumes all table owners, including register owners.
        // The detached bank is unreachable. Close clears its modeled records.
    }

    /// <summary>
    /// Reconcile scheduler selection, saved counters and modes, register provenance, unique
    /// owners and the protected service frame.
    /// </summary>
    internal void ValidateInvariants()
    {
        if (current is not null && (!states.TryGetValue(current.Memory, out var found) || !ReferenceEquals(found, current)))
            throw new InvalidOperationException("Invalid scheduled incarnation.");
        foreach (var (memory, c) in states)
        {
            bool selected = ReferenceEquals(current, c);
            c.CheckSchedule(selected, selected && kernelStack.Count != 0);
            if (!kernel.IsLive(memory) || memory.Image is null || c.Mode is not (M1ProcessorMode.User or M1ProcessorMode.Supervisor) ||
                c.Account <= 0 || c.Steps < 0 || c.Steps > c.Budget || (c.Halted && c.Fault is not null) ||
                (c.Fault is { } fault && (fault.Status == M1ExecutionStatus.Success || fault.Pc != c.Pc)))
                throw new InvalidOperationException("Invalid protected context.");
            var owners = new HashSet<M1OwnerToken>();
            foreach (var r in c.Registers)
                if (!WordValid(r.Word) || (r.Tag is { } tag && (!ReferenceEquals(tag.Incarnation, memory.Incarnation) ||
                    r.Word != tag.Handle.Pack())) ||
                    (r.Owner is { } owner && (!owners.Add(owner) ||
                        memory.Handles.TryBorrow(r, out _) != M1HandleStatus.Success)))
                    throw new InvalidOperationException("Invalid register provenance.");
        }
        if (kernelStack.Count > 1 || (kernelStack.TryPeek(out var frame) && !FrameValid(frame)))
            throw new InvalidOperationException("Invalid protected kernel stack.");
    }
}
