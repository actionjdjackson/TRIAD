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
/// <param name="Status">Architectural fault classification.</param>
/// <param name="Pc">Word address of the faulting instruction.</param>
/// <param name="Continuation">Candidate successor word address, or null when no continuation is recorded.</param>
internal readonly record struct M1Fault(M1ExecutionStatus Status, long Pc, long? Continuation);
/// <summary>
/// Read-only register diagnostic containing a numeric word and provenance flags, not a
/// transferable capability.
/// </summary>
/// <param name="Word">Signed numeric register word.</param>
/// <param name="Tagged">True if the register has a protected provenance tag.</param>
/// <param name="Owned">True if it carries an owner token; observation does not transfer that token.</param>
internal readonly record struct M1RegisterObservation(long Word, bool Tagged, bool Owned);
/// <summary>
/// Immutable observation of scheduled context credentials, execution counters, PC/SP, stop
/// state and copied register diagnostics.
/// </summary>
/// <param name="Mode">Trusted guest execution privilege of the observed context.</param>
/// <param name="Account">Trusted account number, separate from CPU privilege.</param>
/// <param name="Pc">Saved program counter in logical words.</param>
/// <param name="Sp">Current context stack pointer in logical words.</param>
/// <param name="Steps">Cumulative admitted guest instruction attempts.</param>
/// <param name="Budget">Maximum admitted guest steps permitted for this context.</param>
/// <param name="Fault">Recorded precise fault, or null.</param>
/// <param name="Registers">Read-only collection of copied register observations.</param>
/// <param name="Halted">Whether the guest has halted.</param>
internal sealed record M1ProcessorObservation(
    M1ProcessorMode Mode, int Account, long Pc, int Sp, long Steps, long Budget,
    M1Fault? Fault, IReadOnlyList<M1RegisterObservation> Registers, bool Halted = false);

// Host harness request kinds only: neither guest opcode nor SYS selector values.
// The trusted decoder/binding selects a contract; it does not allow the
// guest to choose a vector, output register set, target root or return state.
/// <summary>
/// Trusted harness service request kinds, distinct from guest instruction numbers and SYS
/// selector encodings.
/// </summary>
internal enum M1HostService { Probe, Copy, RequestPages, ReleasePages, CreateObject, RetainObject, ReleaseObject, MoveOwner, ObjectLoad, ObjectStore, AssignQuota,
    CreateShared, Grant, AcceptGrant, ReleaseShared, Revoke, Publish, Acquire, PlacePages, CollectPlacement, SpillObject, BorrowObject, TakeObject }
/// <summary>
/// Validated host dispatch request; operand meanings depend on the selected service and are
/// not arbitrary return state.
/// </summary>
/// <param name="Kind">Trusted selected service request kind.</param>
/// <param name="Source">Service-specific source operand, interpreted only by the binding.</param>
/// <param name="Destination">Service-specific destination operand, interpreted only by the binding.</param>
/// <param name="Count">Service-specific size or numeric operand, interpreted only by the binding.</param>
internal readonly record struct M1HostRequest(M1HostService Kind, long Source = 0, long Destination = 0, long Count = 0);
/// <summary>
/// Harness-declared numeric service output identified by destination register.
/// </summary>
/// <param name="Register">Destination architectural register index.</param>
/// <param name="Word">Numeric output word to publish.</param>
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
    /// <summary>
    /// Lazily created processor associated with this memory kernel.
    /// </summary>
    internal M1Processor Processor => processor ??= new(this);
    /// <summary>
    /// Verify that a context is not closed and is the exact active instance in the kernel
    /// directory.
    /// </summary>
    /// <param name="memory">Context identity to compare with the kernel directory.</param>
    /// <returns>True only for the exact active, non-closed context instance.</returns>
    internal bool IsLive(M1ContextMemory memory) =>
        !memory.Closed && contexts.TryGetValue(memory.Incarnation.ProcessId, out var found) &&
        ReferenceEquals(memory, found);
}

/// <summary>
/// Serialized, isolated P3 host-reference processor. Only the trusted scheduler and
/// isolated guest decoder use these methods.
/// </summary>
/// <param name="kernel">Trusted memory kernel supplying context identity, memory and lifecycle integration.</param>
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
        /// <param name="memory">Activated context memory with an installed image.</param>
        /// <param name="mode">Trusted guest mode assigned by the scheduler.</param>
        /// <param name="account">Trusted account number.</param>
        /// <param name="limit">Initial guest attempt budget.</param>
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

        /// <summary>
        /// The context's associated memory and protected state.
        /// </summary>
        internal M1ContextMemory Memory { get; }
        /// <summary>
        /// Context-local register bank, backed by modeled words when execution modeling is
        /// enabled.
        /// </summary>
        internal M1RegisterBank Registers { get; }
        /// <summary>
        /// Saved guest privilege mode, checked against modeled representation when present.
        /// </summary>
        internal M1ProcessorMode Mode => map is null ? hostMode : map.Word(M1ExecutionMap.Mode) switch
        {
            -1 => M1ProcessorMode.User,
            0 => M1ProcessorMode.Supervisor,
            _ => throw new InvalidOperationException("Invalid saved mode.")
        };
        /// <summary>
        /// Saved trusted account number, independent of privilege.
        /// </summary>
        internal int Account => map is null ? hostAccount : checked((int)map.Word(M1ExecutionMap.Account));
        /// <summary>
        /// Saved program counter in logical word addresses; setter updates the authoritative
        /// host or modeled field.
        /// </summary>
        internal long Pc
        {
            get => map?.Word(M1ExecutionMap.Pc) ?? pc;
            set { if (map is null) pc = value; else map.Write(M1ExecutionMap.Pc, [value]); }
        }
        /// <summary>
        /// Saved maximum guest instruction-attempt budget.
        /// </summary>
        internal long Budget
        {
            get => map?.Counter(M1ExecutionMap.Budget) ?? budget;
            set { if (map is null) budget = value; else map.SetCounter(M1ExecutionMap.Budget, value); }
        }
        /// <summary>
        /// Saved cumulative admitted guest instruction-attempt count.
        /// </summary>
        internal long Steps
        {
            get => map?.Counter(M1ExecutionMap.Steps) ?? steps;
            set { if (map is null) steps = value; else map.SetCounter(M1ExecutionMap.Steps, value); }
        }
        /// <summary>
        /// Saved precise fault and optional continuation, or null when no fault is recorded.
        /// </summary>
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
        /// <summary>
        /// Saved guest halt flag, distinct from a recoverable fault.
        /// </summary>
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
        /// <param name="selected">Whether this context is currently selected by the trusted scheduler.</param>
        /// <param name="inKernel">Whether the selected context owns the active kernel frame.</param>
        /// <exception cref="InvalidOperationException">The modeled scheduled marker disagrees with the trusted scheduler state.</exception>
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
    /// <summary>
    /// Number of active protected service frames (the supported service path permits one
    /// non-nested frame).
    /// </summary>
    internal int KernelDepth => kernelStack.Count;
    /// <summary>
    /// Numeric process ID of the selected context, or null when no context is scheduled.
    /// </summary>
    internal int? CurrentPid => current?.Memory.Incarnation.ProcessId;
    /// <summary>
    /// Kernel mode while a service frame is active; otherwise selected guest privilege, or null
    /// without a context.
    /// </summary>
    internal M1ProcessorMode? Mode => kernelStack.Count != 0 ? M1ProcessorMode.Kernel : current?.Mode;

    // Kernel assigns processor mode and account; neither is derived from the
    // other. In particular even account 1 cannot choose Kernel mode.
    /// <summary>
    /// Register saved processor state for a live context with an activated image, using trusted
    /// guest credentials.
    /// </summary>
    /// <param name="memory">Live context memory instance with an image.</param>
    /// <param name="mode">User or supervisor privilege assigned by the trusted kernel.</param>
    /// <param name="account">Positive account number separate from mode.</param>
    /// <param name="budget">Nonnegative instruction-attempt limit.</param>
    /// <returns>Success on registration; otherwise invalid handle, privilege violation, invalid system call or busy status.</returns>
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
    /// <param name="memory">Live registered context instance to select.</param>
    /// <returns>Success on selection; otherwise privilege, invalid-handle or stopped-context status.</returns>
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
    /// <summary>
    /// Capture copied register values and flags with the context's saved observation, without
    /// exporting capabilities.
    /// </summary>
    /// <param name="memory">Live registered context identity to observe.</param>
    /// <param name="observation">Read-only observation on success; null on rejection.</param>
    /// <returns>Success or invalid handle.</returns>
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
    /// <param name="c">Current context candidate, if one is scheduled; usable for guest work only on success.</param>
    /// <returns>Success, no context, privilege violation or context stopped.</returns>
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
    /// <param name="status">Expected kernel memory-operation status.</param>
    /// <returns>Corresponding guest execution status.</returns>
    /// <exception cref="InvalidOperationException">The status is not an expected execution-time outcome.</exception>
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
    /// <param name="c">Context to mark faulted.</param>
    /// <param name="status">Fault classification to record.</param>
    /// <param name="continuation">Candidate successor word address, if applicable.</param>
    /// <returns>The recorded status.</returns>
    private static M1ExecutionStatus Stop(Context c, M1ExecutionStatus status, long? continuation)
    {
        c.Fault = new(status, c.Pc, continuation);
        return status;
    }

    // The guest decoder and trusted decoded-event harness share this gate for
    // each attempted instruction. Budget comes before fetch; all successfully
    // admitted attempts, even fetch faults, cost exactly one guest step.
    /// <summary>
    /// Use the shared instruction-attempt gate without exposing the fetched word to a synthetic
    /// harness event.
    /// </summary>
    /// <param name="c">Candidate selected context; usable for guest execution only on success.</param>
    /// <returns>Attempt admission/fetch status, including budget and context failures.</returns>
    private M1ExecutionStatus BeginAttempt(out Context? c) => BeginAttempt(out c, out _);

    /// <summary>
    /// Check runnable state and budget before charging one attempt and fetching the
    /// instruction word; fetch faults have no continuation.
    /// </summary>
    /// <param name="c">Candidate selected context, usable for guest execution only on success.</param>
    /// <param name="word">Fetched instruction word on success; not valid for execution on failure.</param>
    /// <returns>Success after charging one admitted attempt and fetching; otherwise context, budget or fetch fault status.</returns>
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
    /// <param name="c">Context on which an instruction attempt was admitted.</param>
    /// <param name="status">Outcome of the ordinary instruction body.</param>
    /// <returns>Success with PC advanced, or the recorded precise fault status.</returns>
    private static M1ExecutionStatus FinishAttempt(Context c, M1ExecutionStatus status)
    {
        long next = c.Pc + 1;
        if (status != M1ExecutionStatus.Success) return Stop(c, status, next);
        c.Pc = next;
        return M1ExecutionStatus.Success;
    }

    // Synthetic decoded events retained for protected-boundary verification.
    /// <summary>
    /// Charge and fetch through the ordinary attempt gate, then advance PC for a successful
    /// synthetic event.
    /// </summary>
    /// <returns>Success or the gate's recorded failure status.</returns>
    internal M1ExecutionStatus TryAdvance()
    {
        var status = BeginAttempt(out var c);
        return status == M1ExecutionStatus.Success ? FinishAttempt(c!, status) : status;
    }

    /// <summary>
    /// Harness event that charges an admitted instruction and stops it with an invalid-opcode
    /// fault.
    /// </summary>
    /// <returns>Invalid opcode fault after successful attempt admission, or an earlier gate failure.</returns>
    internal M1ExecutionStatus TryInvalidOpcode()
    {
        var status = BeginAttempt(out var c);
        return status == M1ExecutionStatus.Success ? FinishAttempt(c!, M1ExecutionStatus.InvalidOpcode) : status;
    }

    /// <summary>
    /// Harness event that tests denial of guest edits to protected state through the normal
    /// attempt gate.
    /// </summary>
    /// <returns>Privilege violation fault after successful admission, or an earlier gate failure.</returns>
    internal M1ExecutionStatus TryProtectedEdit()
    {
        var status = BeginAttempt(out var c);
        return status == M1ExecutionStatus.Success ? FinishAttempt(c!, M1ExecutionStatus.PrivilegeViolation) : status;
    }

    /// <summary>
    /// Check an architectural register index against the nine-register bank.
    /// </summary>
    /// <param name="r">Candidate architectural register index.</param>
    /// <returns>True for indices zero through eight.</returns>
    private static bool RegisterValid(int r) => r >= 0 && r < RegisterCount;
    /// <summary>
    /// Check a scalar against the signed 27-trit range.
    /// </summary>
    /// <param name="word">Candidate signed host integer.</param>
    /// <returns>True when it fits the signed 27-trit word range.</returns>
    private static bool WordValid(long word) => word >= -M1LocalHandle.MaximumWord && word <= M1LocalHandle.MaximumWord;

    /// <summary>
    /// Harness numeric-write event with instruction attempt accounting and operand
    /// validation.
    /// </summary>
    /// <param name="register">Destination architectural register index.</param>
    /// <param name="word">Signed numeric word to write without provenance.</param>
    /// <returns>Success or attempt, invalid operand, or destination-owner failure status.</returns>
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
    /// <param name="source">Source architectural register index.</param>
    /// <param name="destination">Destination architectural register index.</param>
    /// <returns>Success or attempt, invalid operand, invalid borrow or ownership failure.</returns>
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
    /// <param name="c">Admitted context whose register bank is modified.</param>
    /// <param name="register">Validated destination register index.</param>
    /// <param name="word">Validated signed numeric value.</param>
    /// <returns>Success after replacing the register, or ownership violation if a live owner occupies it.</returns>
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
    /// <param name="c">Admitted context supplying handle table and registers.</param>
    /// <param name="source">Validated source register index.</param>
    /// <param name="destination">Validated destination register index.</param>
    /// <returns>Success, invalid handle, or ownership violation.</returns>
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
    /// <summary>
    /// Move a protected owner into a register through the trusted transfer boundary without
    /// admitting a guest instruction.
    /// </summary>
    /// <param name="register">Destination register index, which must not contain an owner.</param>
    /// <param name="owner">Caller-owned tagged word passed by reference; cleared on success after its token is consumed and a replacement owner is installed in the register.</param>
    /// <returns>Success or a guest-state, index, handle or ownership failure.</returns>
    /// <exception cref="InvalidOperationException">The protected owner changed after successful preflight.</exception>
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
    /// <param name="register">Source architectural register index carrying an owner.</param>
    /// <param name="owner">Transferred protected owner on success; default on rejection.</param>
    /// <returns>Success or a context, index or ownership failure.</returns>
    /// <exception cref="InvalidOperationException">The register lost its protected owner despite the initial check.</exception>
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
    /// <param name="register">Architectural register index to inspect.</param>
    /// <param name="borrow">Non-owning reference on success, including canonical null; default on rejection.</param>
    /// <returns>Success or a context, index or invalid handle failure.</returns>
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
    /// <summary>
    /// Attempt trusted recovery of a precise fault, validating the retry or continue
    /// instruction address before clearing the fault.
    /// </summary>
    /// <param name="memory">Live registered faulted context instance.</param>
    /// <param name="recovery">Retry at fault PC or continue at the recorded successor.</param>
    /// <returns>Success or a privilege, handle, invalid recovery or fetch failure.</returns>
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
    /// <param name="memory">Live registered context instance.</param>
    /// <param name="additional">Positive number of guest instruction attempts to add to the total limit.</param>
    /// <returns>Success after extending the budget, or a privilege, handle or invalid increment failure.</returns>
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
    /// <param name="memory">Exiting context memory instance; context closure owns actual owner cleanup.</param>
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
    /// <exception cref="InvalidOperationException">Saved execution or processor ownership invariants do not hold.</exception>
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
