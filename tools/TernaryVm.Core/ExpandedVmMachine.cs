using IdentityKind = Triad.TernaryVm.ExpandedVmHeap.IdentityBackingKind;

namespace Triad.TernaryVm;

/// <summary>Bounds are word addresses. StackBase is exclusive. One guard page precedes StackLimit.</summary>
public sealed record ExpandedVmLayout
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const int End = ExpandedVmMemoryProfile.LogicalWords;
    public const int DefaultStackLimit = End - Page * Page;

    /// <summary>
    /// Exclusive end of the installed image in logical words.
    /// </summary>
    public int ImageEnd { get; }
    /// <summary>
    /// Page-aligned heap base immediately after the image and its padding.
    /// </summary>
    public int HeapStart { get; }
    /// <summary>
    /// Inclusive base of the guard page separating the heap and stack.
    /// </summary>
    public int GuardStart => StackLimit - Page;
    /// <summary>
    /// Inclusive lowest permitted active stack address.
    /// </summary>
    public int StackLimit { get; }
    /// <summary>
    /// Exclusive high boundary of the reserved stack.
    /// </summary>
    public int StackBase { get; }

    /// <summary>
    /// Validate image, stack reservation and heap boundaries for the expanded address-space
    /// layout.
    /// </summary>
    /// <param name="imageWords">Number of contiguous installed image words.</param>
    /// <param name="stackLimit">Page-aligned low stack limit, with room for the guard page.</param>
    /// <param name="stackBase">Page-aligned exclusive high stack boundary.</param>
    /// <exception cref="ArgumentOutOfRangeException">Stack boundaries violate geometry or heap separation.</exception>
    internal ExpandedVmLayout(int imageWords, int stackLimit, int stackBase)
    {
        ImageEnd = imageWords;
        HeapStart = ((imageWords + Page - 1) / Page) * Page;
        if (stackBase <= 0 || stackBase > End || stackBase % Page != 0)
            throw new ArgumentOutOfRangeException(nameof(stackBase));
        if (stackLimit < HeapStart + Page || stackLimit >= stackBase || stackLimit % Page != 0)
            throw new ArgumentOutOfRangeException(nameof(stackLimit));
        StackBase = stackBase;
        StackLimit = stackLimit;
    }
}

/// <summary>
/// Categories of expanded-memory transfer denial, separating access layout and physical
/// backing failures.
/// </summary>
public enum ExpandedVmAccessFailure
{
    OutsideAddressSpace, ReadOnlyImage, ImagePadding, ProtectedHeap, GuardPage,
    InactiveStack, Unassigned, Unmapped, FrameExhaustion, StackBounds
}

/// <summary>
/// Diagnostic recording the memory opcode, attempted address and access-specific failure
/// reason.
/// </summary>
/// <param name="Opcode">Opcode attempting the memory transfer or stack adjustment.</param>
/// <param name="Address">Attempted logical word address, possibly outside the space.</param>
/// <param name="Reason">Specific layout, mapping or backing failure.</param>
public readonly record struct ExpandedVmAccessFault(
    TernaryVmOpcode Opcode, long Address, ExpandedVmAccessFailure Reason);

/// <summary>
/// Detached expanded-machine execution snapshot including CPU state, protected-memory layout
/// and mapping/resource counts.
/// </summary>
/// <param name="State">Current ready, running, halted or trapped state.</param>
/// <param name="ProgramCounter">Current logical instruction address.</param>
/// <param name="StackPointer">Current logical stack pointer.</param>
/// <param name="MachineSteps">Cumulative attempted instruction steps.</param>
/// <param name="Trap">Terminal trap, or null.</param>
/// <param name="UnsupportedOpcode">Unsupported decoded opcode if execution rejected one.</param>
/// <param name="Registers">Detached view of the nine GPR words.</param>
/// <param name="Layout">Immutable logical address-space layout.</param>
/// <param name="ImageFrames">Resident image frames, including padding within final page.</param>
/// <param name="StackFrames">Resident active stack frames.</param>
/// <param name="HeapFrames">Resident protected heap frames.</param>
/// <param name="FreeFrames">Unallocated physical frames in the shared pool.</param>
/// <param name="ReservedTableEntries">Root plus leaf entry slots reserved in page tables.</param>
public sealed record ExpandedVmSnapshot(TernaryVmState State, int ProgramCounter, int StackPointer,
    long MachineSteps, TernaryVmTrap? Trap, TernaryVmOpcode? UnsupportedOpcode,
    IReadOnlyList<TritNumber> Registers, ExpandedVmLayout Layout, int ImageFrames,
    int StackFrames, int HeapFrames, int FreeFrames, int ReservedTableEntries)
{
    /// <summary>
    /// Executable image version, five or six.
    /// </summary>
    public int ImageVersion { get; init; } = 5;
    /// <summary>
    /// Detailed memory access fault when a transfer or stack adjustment was denied.
    /// </summary>
    public ExpandedVmAccessFault? AccessFault { get; init; }
    /// <summary>
    /// Mapped stack pages, including nonresident pages.
    /// </summary>
    public int StackPages { get; init; }
    /// <summary>
    /// Mapped protected heap pages, including nonresident pages.
    /// </summary>
    public int HeapPages { get; init; }
}

/// <summary>Opt-in v5/v6 expanded memory execution; complex FLOAT requires v6.</summary>
public sealed class ExpandedVmMachine
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private readonly ExpandedVmMemory memory = new();
    private readonly bool enableAdaptivePush;
    private readonly bool enableStringServices;
    private readonly bool enableStringOwnership;
    private readonly bool enableStringArrays;
    private readonly bool enableStringArrayBulkMutation;
    private readonly bool enableStringArrayIdentities;
    private readonly bool enableComplexArrayIdentities;
    /// <summary>
    /// Protected heap service instance sharing the machine's frame pool.
    /// </summary>
    internal ExpandedVmHeap Heap { get; }
    private readonly TritNumber[] registers = new TritNumber[TernaryVmMachine.RegisterCount];
    /// <summary>
    /// Optional live growth instrumentation for this machine's heap; null if disabled.
    /// </summary>
    public ExpandedVmGrowthMetrics? GrowthMetrics => Heap.GrowthMetrics;
    private TernaryFloatAluMetrics floatMetrics;
    /// <summary>
    /// Cumulative scalar floating-point ALU work metrics.
    /// </summary>
    public TernaryFloatAluMetrics FloatMetrics => floatMetrics;
    private TernaryComplexAluMetrics complexMetrics;
    /// <summary>
    /// Cumulative complex ALU work metrics.
    /// </summary>
    public TernaryComplexAluMetrics ComplexMetrics => complexMetrics;
    /// <summary>
    /// Loaded expanded image version; complex opcodes require version six.
    /// </summary>
    public int ImageVersion { get; }
    /// <summary>
    /// Immutable image, heap, guard and stack bounds in logical words.
    /// </summary>
    public ExpandedVmLayout Layout { get; }
    /// <summary>
    /// Logical address of the current instruction; halt or trap retains its address.
    /// </summary>
    public int ProgramCounter { get; private set; }
    /// <summary>
    /// Logical address at the bottom of the currently active stack.
    /// </summary>
    public int StackPointer { get; private set; }
    /// <summary>
    /// Cumulative attempted machine steps, including faulting fetches.
    /// </summary>
    public long MachineSteps { get; private set; }
    /// <summary>
    /// Current execution state.
    /// </summary>
    public TernaryVmState State { get; private set; } = TernaryVmState.Ready;
    /// <summary>
    /// Terminal trap reason, or null before a trap.
    /// </summary>
    public TernaryVmTrap? Trap { get; private set; }
    /// <summary>
    /// Decoded but unsupported opcode, or null if no such fault occurred.
    /// </summary>
    public TernaryVmOpcode? UnsupportedOpcode { get; private set; }

    /// <summary>
    /// Detailed reason and attempted address of a failed memory transfer or stack adjustment.
    /// </summary>
    public ExpandedVmAccessFault? AccessFault { get; private set; }

    /// <summary>
    /// Construct the expanded-profile machine with image, stack bounds, demand-zero memory,
    /// independent heap service and optional research feature gates.
    /// </summary>
    /// <param name="image">Version-five or version-six image to install and validate.</param>
    /// <param name="stackLimit">Inclusive page-aligned lower stack limit.</param>
    /// <param name="stackBase">Exclusive page-aligned upper stack boundary.</param>
    /// <param name="profileGrowth">Enable heap growth and frame accounting instrumentation.</param>
    /// <param name="enableAdaptivePush">Enable experimental adaptive push services.</param>
    /// <param name="enableStringServices">Enable managed string services.</param>
    /// <param name="enableStringOwnership">Enable string ownership, requiring string services.</param>
    /// <param name="enableStringArrays">Enable managed string arrays, requiring ownership.</param>
    /// <param name="enableStringArrayBulkMutation">Enable string-array bulk mutation, requiring string arrays.</param>
    /// <param name="enableStringArrayIdentities">Enable array identity services, requiring string arrays; complex identities additionally require v6.</param>
    /// <exception cref="ArgumentException">Image version or feature dependency is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Stack bounds are invalid.</exception>
    /// <exception cref="FormatException">Decodable branch targets lie outside the image.</exception>
    public ExpandedVmMachine(TernaryVmImage image,
        int stackLimit = ExpandedVmLayout.DefaultStackLimit,
        int stackBase = ExpandedVmMemoryProfile.LogicalWords, bool profileGrowth = false,
        bool enableAdaptivePush = false, bool enableStringServices = false,
        bool enableStringOwnership = false, bool enableStringArrays = false,
        bool enableStringArrayBulkMutation = false, bool enableStringArrayIdentities = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        this.enableAdaptivePush = enableAdaptivePush;
        this.enableStringServices = enableStringServices;
        if (enableStringOwnership && !enableStringServices)
            throw new ArgumentException("String ownership requires expanded string services.", nameof(enableStringOwnership));
        this.enableStringOwnership = enableStringOwnership;
        if (enableStringArrays && !enableStringOwnership)
            throw new ArgumentException("String arrays require expanded string ownership.", nameof(enableStringArrays));
        this.enableStringArrays = enableStringArrays;
        if (enableStringArrayBulkMutation && !enableStringArrays)
            throw new ArgumentException("String-array bulk mutation requires expanded string arrays.", nameof(enableStringArrayBulkMutation));
        this.enableStringArrayBulkMutation = enableStringArrayBulkMutation;
        if (enableStringArrayIdentities && !enableStringArrays)
            throw new ArgumentException("Array identities require expanded string arrays.", nameof(enableStringArrayIdentities));
        this.enableStringArrayIdentities = enableStringArrayIdentities;
        if (image.Version is not (5 or 6))
            throw new ArgumentException("Expected a TRIADVM 5 or 6 image.", nameof(image));
        ImageVersion = image.Version;
        enableComplexArrayIdentities = ImageVersion == 6 && enableStringArrayIdentities;

        Layout = new(image.Words.Count, stackLimit, stackBase);
        TernaryVmImageCodec.ValidateBranchTargets(image.Words, image.Version);
        // Each page consumes one frame even if its first word is zero.
        // Only the constructor may write the image. Fetch always uses the mapped copy.
        for (int i = 0; i < Layout.ImageEnd; i++)
        {
            if (i % Page == 0) memory.Map(i);
            memory.Write(i, image.Words[i]);
        }
        Heap = new(memory, Layout, enableStringOwnership, enableComplexArrayIdentities);
        if (profileGrowth)
        {
            Heap.GrowthMetrics = new();
            Heap.GrowthMetrics.Observe(0, memory.AllocatedFrames);
        }
        Array.Fill(registers, TernaryVmInteger.FromInt64(0));
        ProgramCounter = image.EntryPoint;
        StackPointer = Layout.StackBase;
    }

    /// <summary>
    /// Return the machine state and detached register view with current memory and heap
    /// statistics.
    /// </summary>
    /// <returns>Detached snapshot with register copy, logical layout, trap, resident and mapped counts.</returns>
    public ExpandedVmSnapshot Snapshot() => new(State, ProgramCounter, StackPointer, MachineSteps,
        Trap, UnsupportedOpcode, Array.AsReadOnly((TritNumber[])registers.Clone()), Layout,
        Layout.HeapStart / Page, memory.ResidentPages - Layout.HeapStart / Page - Heap.ResidentPages,
        Heap.ResidentPages,
        memory.FreeFrames, memory.ReservedTableEntries)
        {
            ImageVersion = ImageVersion,
            AccessFault = this.AccessFault,
            StackPages = memory.MappedPages - Layout.HeapStart / Page - Heap.MappedPages,
            HeapPages = Heap.MappedPages
        };

    // Read-only inspection of installed words, including after a terminal fault.
    /// <summary>
    /// Inspect installed image payload without executing an instruction, including after a
    /// terminal fault.
    /// </summary>
    /// <param name="address">Word address strictly inside the installed image.</param>
    /// <returns>Word currently installed at the requested address.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Address lies outside the installed image.</exception>
    internal TritNumber InspectImageWord(int address) =>
        address >= 0 && address < Layout.ImageEnd ? memory.Read(address)
            : throw new ArgumentOutOfRangeException(nameof(address));

    /// <summary>
    /// Run the expanded guest to terminal state or the supplied instruction-attempt budget.
    /// </summary>
    /// <param name="maxInstructions">Positive number of additional instruction attempts allowed.</param>
    /// <returns>Halted, Trapped or VmInstructionLimit; a budget stop leaves execution resumable.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Budget is not positive.</exception>
    public TernaryVmStopReason Run(long maxInstructions)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInstructions);
        for (long i = 0; i < maxInstructions && !Terminal; i++) Step();
        return State switch
        {
            TernaryVmState.Halted => TernaryVmStopReason.Halted,
            TernaryVmState.Trapped => TernaryVmStopReason.Trapped,
            _ => TernaryVmStopReason.VmInstructionLimit
        };
    }

    /// <summary>
    /// Whether execution has halted or trapped, making subsequent steps no-ops.
    /// </summary>
    private bool Terminal => State is TernaryVmState.Halted or TernaryVmState.Trapped;

    /// <summary>
    /// Attempt one guest fetch, version-aware decode and execution, recording machine traps
    /// and unsupported opcodes.
    /// </summary>
    public void Step()
    {
        if (Terminal) return;
        GrowthMetrics?.Observe(Heap.LiveWords, memory.AllocatedFrames);
        MachineSteps++;
        State = TernaryVmState.Running;
        if (ProgramCounter < 0 || ProgramCounter >= Layout.ImageEnd)
        {
            Fail(TernaryVmTrap.InvalidProgramCounter);
            return;
        }

        TernaryVmInstruction op;
        try
        {
            op = TernaryVmInstructionCodec.Decode(memory.Read(ProgramCounter), imageVersion: ImageVersion == 5 ? 4 : ImageVersion);
        }
        catch (TernaryVmDecodeException ex)
        {
            Fail(ex.Trap);
            return;
        }

        switch (op.Opcode)
        {
            case TernaryVmOpcode.Float:
                var floatFault = TernaryVmInstructionCodec.IsComplexFunction(op.FloatFunction)
                    ? TernaryVmComplexExecution.Execute(op, registers, ref complexMetrics)
                    : TernaryVmFloatExecution.Execute(op, registers, ref floatMetrics);
                if (floatFault.HasValue)
                    Fail(floatFault.Value);
                else ProgramCounter++;
                return;
            case TernaryVmOpcode.Halt:
                State = TernaryVmState.Halted;
                return;
            case TernaryVmOpcode.LoadImmediate:
                registers[op.Destination] = TernaryVmInteger.FromInt64(op.Immediate);
                ProgramCounter++;
                return;
            case TernaryVmOpcode.Move:
                registers[op.Destination] = registers[op.SourceA];
                ProgramCounter++;
                return;
            case TernaryVmOpcode.Add:
            case TernaryVmOpcode.AddImmediate:
            case TernaryVmOpcode.Subtract:
            case TernaryVmOpcode.Negate:
            case TernaryVmOpcode.Multiply:
            case TernaryVmOpcode.Divide:
            case TernaryVmOpcode.Remainder:
            case TernaryVmOpcode.MultiplyByThree:
            case TernaryVmOpcode.Compare:
                ExecuteScalar(op);
                return;
            case TernaryVmOpcode.CheckWidth:
                if (op.Immediate is < 1 or > TernaryVmInteger.WordWidth)
                {
                    Fail(TernaryVmTrap.InvalidEncoding);
                    return;
                }
                long bound = TernaryVmInteger.MaximumForWidth((int)op.Immediate);
                long checkedValue = TernaryVmInteger.ToInt64(registers[op.Destination]);
                if (checkedValue < -bound || checkedValue > bound)
                    Fail(TernaryVmTrap.ArithmeticOverflow);
                else ProgramCounter++;
                return;
            case TernaryVmOpcode.Trap:
                Fail(op.Immediate switch
                {
                    1 => TernaryVmTrap.ExplicitTrap,
                    2 => TernaryVmTrap.TirInstructionLimit,
                    10 => TernaryVmTrap.InvalidAllocationSize,
                    11 => TernaryVmTrap.MemoryLimitExceeded,
                    12 => TernaryVmTrap.IndexOutOfBounds,
                    13 => TernaryVmTrap.BufferTypeMismatch,
                    _ => TernaryVmTrap.InvalidEncoding
                });
                return;
            case TernaryVmOpcode.SystemCall:
                SystemCall(op.Immediate);
                return;
            case TernaryVmOpcode.AdjustStack:
                AdjustStack(op.Immediate);
                return;
            case TernaryVmOpcode.LoadStack:
            case TernaryVmOpcode.StoreStack:
            case TernaryVmOpcode.Load:
            case TernaryVmOpcode.Store:
                AccessFault = Transfer(memory, Layout, StackPointer, registers, op);
                if (AccessFault is { } fault)
                {
                    Fail(fault.Reason switch
                    {
                        ExpandedVmAccessFailure.FrameExhaustion => TernaryVmTrap.MemoryLimitExceeded,
                        ExpandedVmAccessFailure.StackBounds => TernaryVmTrap.StackBounds,
                        _ => TernaryVmTrap.MemoryBounds
                    });
                    return;
                }
                ProgramCounter++;
                return;
            case TernaryVmOpcode.Branch:
            case TernaryVmOpcode.BranchZero:
            case TernaryVmOpcode.BranchNegative:
            case TernaryVmOpcode.BranchPositive:
                long value = TernaryVmInteger.ToInt64(registers[op.SourceA]);
                bool take = op.Opcode switch
                {
                    TernaryVmOpcode.BranchZero => value == 0,
                    TernaryVmOpcode.BranchNegative => value < 0,
                    TernaryVmOpcode.BranchPositive => value > 0,
                    _ => true
                };
                // Targets were checked before installation. Fall-through can reach ImageEnd.
                ProgramCounter = checked((int)(ProgramCounter + 1L + (take ? op.Immediate : 0)));
                return;
            default:
                UnsupportedOpcode = op.Opcode;
                Fail(TernaryVmTrap.InvalidOpcode);
                return;
        }
    }

    /// <summary>
    /// Dispatch scalar arithmetic, field, float, stack, memory, branch and halt operations in
    /// the expanded profile.
    /// </summary>
    /// <param name="op">Decoded integer arithmetic or comparison instruction; other instruction families dispatch in Step.</param>
    /// <remarks>This helper handles only the integer ALU and comparison subset. Step dispatches other opcode families separately.</remarks>
    private void ExecuteScalar(TernaryVmInstruction op)
    {
        var left = registers[op.SourceA];
        var right = registers[op.SourceB];
        AluOutcome outcome = op.Opcode switch
        {
            TernaryVmOpcode.Add => BalancedTernaryAlu.Run(AluOperation.Add, left, right),
            TernaryVmOpcode.AddImmediate => BalancedTernaryAlu.Run(AluOperation.Add, left, TernaryVmInteger.FromInt64(op.Immediate)),
            TernaryVmOpcode.Subtract => BalancedTernaryAlu.Run(AluOperation.Subtract, left, right),
            TernaryVmOpcode.Negate => BalancedTernaryAlu.Run(AluOperation.Negate, left),
            TernaryVmOpcode.Multiply => BalancedTernaryAlu.Run(AluOperation.Multiply, left, right),
            TernaryVmOpcode.Divide => BalancedTernaryAlu.Run(AluOperation.Divide, left, right),
            TernaryVmOpcode.Remainder => BalancedTernaryAlu.Run(AluOperation.Remainder, left, right),
            TernaryVmOpcode.MultiplyByThree => BalancedTernaryAlu.Run(AluOperation.Multiply, left, TernaryVmInteger.FromInt64(3)),
            TernaryVmOpcode.Compare => BalancedTernaryAlu.Run(AluOperation.Compare, left, right),
            _ => throw new InvalidOperationException("Unexpected scalar opcode.")
        };
        switch (outcome)
        {
            case IntegerOutcome result:
                registers[op.Destination] = result.Value;
                break;
            case TritOutcome comparison:
                registers[op.Destination] = TernaryVmInteger.FromInt64(comparison.Value);
                break;
            case TrapOutcome failure:
                Fail(failure.Trap switch
                {
                    AluTrap.Overflow => TernaryVmTrap.ArithmeticOverflow,
                    AluTrap.DivideByZero => TernaryVmTrap.DivideByZero,
                    _ => throw new ArgumentOutOfRangeException(nameof(failure))
                });
                return;
            default:
                throw new InvalidOperationException("Unexpected scalar ALU outcome.");
        }
        ProgramCounter++;
    }

    /// <summary>
    /// Dispatch supported expanded monitor calls by service and selector, checking profile
    /// and feature gates before typed heap operations.
    /// </summary>
    /// <param name="service">Decoded SYS service number; only 13 is supported, with the selector in r5 and operands in the defined guest registers. Successful calls set r1 to zero and advance PC.</param>
    private void SystemCall(long service)
    {
        const int allocate = 5 * 729 + 1;
        const int free = allocate + 1;
        const int load = allocate + 2;
        const int store = allocate + 3;
        const int reserve = 3651; // 3650 remains invalid.
        if (service != 13)
        {
            Fail(TernaryVmTrap.InvalidSystemCall);
            return;
        }

        long selector = TernaryVmInteger.ToInt64(registers[5]);
        // Inspect a reference's managed array identity type to select the appropriate
        // protected array service.
        bool TryIdentityKind(TritNumber reference, out IdentityKind kind)
        {
            if (Heap.ClassifyArrayIdentity(reference, out kind) is not { } fault) return true;
            Fail(fault);
            return false;
        }
        // Recognize a primitive array identity tag supported by the expanded services.
        static bool IsPrimitiveIdentityTag(long tag) => tag is >= 1 and <= 31 || tag == ExpandedVmMemoryProfile.CharArrayTag;
        switch (selector)
        {
            case allocate:
                long words = TernaryVmInteger.ToInt64(registers[0]);
                if (words <= 0)
                {
                    Fail(TernaryVmTrap.InvalidAllocationSize);
                    return;
                }
                // A 27-trit count can exceed Int32. Check before narrowing.
                if (words > Layout.GuardStart - Layout.HeapStart ||
                    !Heap.TryAllocate((int)words, out var handle))
                {
                    Fail(TernaryVmTrap.MemoryLimitExceeded);
                    return;
                }
                registers[0] = handle.Pack();
                break;
            case free:
                if (enableStringOwnership && Heap.TryGetLiveHandle(registers[0], out var freeHandle, out _) &&
                    Heap.IsManagedObject(freeHandle))
                {
                    Fail(TernaryVmTrap.BufferTypeMismatch);
                    return;
                }
                if (!Heap.TryRelease(registers[0]))
                {
                    Fail(TernaryVmTrap.MemoryBounds);
                    return;
                }
                break;
            case reserve:
                if (GrowthMetrics is { } growth) growth.Requests++;
                if (!Heap.TryGetLiveHandle(registers[0], out var array, out _))
                {
                    if (GrowthMetrics is { } invalid) invalid.Failures++;
                    Fail(TernaryVmTrap.MemoryBounds);
                    return;
                }
                // Check the full signed words before narrowing in the heap.
                if (Heap.ReserveArray(array, TernaryVmInteger.ToInt64(registers[2]),
                    TernaryVmInteger.ToInt64(registers[3])) is { } fault)
                {
                    if (GrowthMetrics is { } failed) failed.Failures++;
                    Fail(fault);
                    return;
                }
                break;
            case 3653 when enableAdaptivePush:
                if (!Heap.TryGetLiveHandle(registers[0], out var adaptiveArray, out _))
                {
                    Fail(TernaryVmTrap.MemoryBounds);
                    return;
                }
                if (Heap.PushAdaptive(adaptiveArray, TernaryVmInteger.ToInt64(registers[2]),
                    TernaryVmInteger.ToInt64(registers[3])) is { } adaptiveFault)
                {
                    Fail(adaptiveFault);
                    return;
                }
                break;
            case 3655 when enableStringServices:
                if (CreateStackString(out var stringReference) is { } createFault)
                {
                    Fail(createFault);
                    return;
                }
                registers[0] = stringReference;
                break;
            case 3656 when enableStringServices:
                if (Heap.ValidateStringReference(registers[0]) is { } checkFault)
                {
                    Fail(checkFault);
                    return;
                }
                break;
            case 3657 when enableStringServices:
                if (Heap.StringCount(registers[0], out int scalarCount) is { } countFault)
                {
                    Fail(countFault);
                    return;
                }
                registers[3] = TernaryVmInteger.FromInt64(scalarCount);
                break;
            case 3658 when enableStringServices:
                if (Heap.StringAt(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                    out int character) is { } indexFault)
                {
                    Fail(indexFault);
                    return;
                }
                registers[3] = TernaryVmInteger.FromInt64(character);
                break;
            case 3659 when enableStringServices:
                if (Heap.StringCompare(registers[0], registers[2], out int comparison) is { } compareFault)
                {
                    Fail(compareFault);
                    return;
                }
                registers[3] = TernaryVmInteger.FromInt64(comparison);
                break;
            case 3660 when enableStringServices:
                if (Heap.StringConcat(registers[0], registers[2], out var concatenation) is { } concatFault)
                {
                    Fail(concatFault);
                    return;
                }
                registers[0] = concatenation;
                break;
            case 3661 when enableStringServices:
                if (Heap.StringSlice(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                    TernaryVmInteger.ToInt64(registers[3]), out var substring) is { } sliceFault)
                {
                    Fail(sliceFault);
                    return;
                }
                registers[0] = substring;
                break;
            case 3662 when enableStringOwnership:
                if (Heap.CopyManagedString(registers[0], out var copy) is { } copyFault)
                {
                    Fail(copyFault);
                    return;
                }
                registers[0] = copy;
                break;
            case 3663 when enableStringOwnership:
                long operation = TernaryVmInteger.ToInt64(registers[2]);
                if ((enableStringArrays
                    ? Heap.ManagedObjectReference(registers[0], operation, enableStringArrayIdentities)
                    : Heap.StringReference(registers[0], operation)) is { } refFault)
                {
                    Fail(refFault);
                    return;
                }
                break;
            case 3664 when enableStringArrays: // HSANEW
                long signedTag = TernaryVmInteger.ToInt64(registers[3]);
                if (signedTag != ExpandedVmMemoryProfile.StringArrayTag &&
                    signedTag != -ExpandedVmMemoryProfile.StringArrayTag)
                {
                    Fail(TernaryVmTrap.BufferTypeMismatch);
                    return;
                }
                if (Heap.CreateManagedStringArray(TernaryVmInteger.ToInt64(registers[0]),
                    TernaryVmInteger.ToInt64(registers[2]), signedTag < 0, out var newStringArray) is { } arrayCreateFault)
                {
                    Fail(arrayCreateFault);
                    return;
                }
                registers[0] = newStringArray;
                break;
            case 3665 when enableStringArrays: // HSAINFO
                if (Heap.ManagedStringArraySize(registers[0], out int stringArrayLength,
                    out int stringArrayCapacity) is { } arrayInfoFault)
                {
                    Fail(arrayInfoFault);
                    return;
                }
                registers[2] = TernaryVmInteger.FromInt64(stringArrayLength);
                registers[3] = TernaryVmInteger.FromInt64(stringArrayCapacity);
                break;
            case 3666 when enableStringArrays: // HSALOAD (owning result)
                if (Heap.LoadManagedStringElement(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                    out var loadedString) is { } arrayLoadFault)
                {
                    Fail(arrayLoadFault);
                    return;
                }
                registers[3] = loadedString;
                break;
            case 3667 when enableStringArrays: // HSASTORE (retain, then replace)
                if (Heap.StoreManagedStringElement(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                    registers[3]) is { } arrayStoreFault)
                {
                    Fail(arrayStoreFault);
                    return;
                }
                break;
            case 3668 when enableStringArrays: // HSAAPPEND (spare capacity only)
                if (Heap.AppendManagedStringWithinCapacity(registers[0], registers[2]) is { } arrayAppendFault)
                {
                    Fail(arrayAppendFault);
                    return;
                }
                break;
            case 3669 when enableStringArrays: // HSAPOP (transfer removed owner)
                if (Heap.PopManagedStringElement(registers[0], out var poppedString) is { } arrayPopFault)
                {
                    Fail(arrayPopFault);
                    return;
                }
                registers[3] = poppedString;
                break;
            case 3670 when enableStringArrays: // HSARESERVE
                if (GrowthMetrics is { } managedGrowth) managedGrowth.Requests++;
                if (Heap.ReserveManagedStringArray(registers[0],
                    TernaryVmInteger.ToInt64(registers[2])) is { } arrayReserveFault)
                {
                    if (GrowthMetrics is { } failedManagedGrowth) failedManagedGrowth.Failures++;
                    Fail(arrayReserveFault);
                    return;
                }
                break;
            case 3671 when enableStringArrays && enableAdaptivePush: // HSAPUSHADAPT
                if (Heap.PushManagedStringAdaptive(registers[0], registers[2]) is { } arrayAdaptiveFault)
                {
                    Fail(arrayAdaptiveFault);
                    return;
                }
                break;
            case 3672 when enableStringArrays: // HSACOPY (owning result)
                if (Heap.CopyManagedStringArray(registers[0],
                    out var arrayCopy) is { } arrayCopyFault)
                {
                    Fail(arrayCopyFault);
                    return;
                }
                registers[0] = arrayCopy;
                break;
            case 3673 when enableStringArrays: // HSASLICE (owning result)
                if (Heap.SliceManagedStringArray(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                    TernaryVmInteger.ToInt64(registers[3]),
                    out var arraySlice) is { } arraySliceFault)
                {
                    Fail(arraySliceFault);
                    return;
                }
                registers[0] = arraySlice;
                break;
            case 3674 when enableStringArrays: // HSACAT (owning result)
                if (Heap.ConcatManagedStringArrays(registers[0], registers[2],
                    out var arrayConcat) is { } arrayConcatFault)
                {
                    Fail(arrayConcatFault);
                    return;
                }
                registers[0] = arrayConcat;
                break;
            case 3675 when enableStringArrays: // HSADEEPCOPY (owning result)
                if (Heap.DeepCopyManagedStringArray(registers[0],
                    out var deepArrayCopy) is { } deepArrayCopyFault)
                {
                    Fail(deepArrayCopyFault);
                    return;
                }
                registers[0] = deepArrayCopy;
                break;
            case 3676 when enableStringArrayBulkMutation: // HSAPUSHMANY
                long bulkPolicy = TernaryVmInteger.ToInt64(registers[3]);
                // Adaptive is an independent capability, even when this
                // particular invocation would fit without relocation.
                if (bulkPolicy == -1 && !enableAdaptivePush)
                {
                    Fail(TernaryVmTrap.InvalidSystemCall);
                    return;
                }
                if (Heap.PushManyManagedStrings(registers[0], registers[2], bulkPolicy) is { } bulkPushFault)
                {
                    Fail(bulkPushFault);
                    return;
                }
                break;
            case 3677 when enableStringArrayBulkMutation: // HSAPOPMANY (owning suffix)
                if (Heap.PopManyManagedStrings(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                    out var bulkSuffix) is { } bulkPopFault)
                {
                    Fail(bulkPopFault);
                    return;
                }
                registers[3] = bulkSuffix;
                break;
            case 3680 when enableStringArrayIdentities: // HIANEW
            {
                long signedTagIdentity = TernaryVmInteger.ToInt64(registers[3]);
                long absoluteTag = Math.Abs(signedTagIdentity);
                if (absoluteTag == ExpandedVmMemoryProfile.StringArrayTag)
                {
                    if (Heap.CreateArrayIdentity(TernaryVmInteger.ToInt64(registers[0]),
                        TernaryVmInteger.ToInt64(registers[2]), signedTagIdentity < 0, out var newStringArrayIdentity) is { } arrayCreateFaultIdentity)
                    {
                        Fail(arrayCreateFaultIdentity);
                        return;
                    }
                    registers[0] = newStringArrayIdentity;
                    break;
                }
                if (enableComplexArrayIdentities && ProtectedComplexElementCodec.IsAbsoluteTag(absoluteTag))
                {
                    if (Heap.CreateComplexArrayIdentity(TernaryVmInteger.ToInt64(registers[0]),
                        TernaryVmInteger.ToInt64(registers[2]), absoluteTag, signedTagIdentity < 0,
                        out var newComplexArrayIdentity) is { } complexCreateFault)
                    {
                        Fail(complexCreateFault);
                        return;
                    }
                    registers[0] = newComplexArrayIdentity;
                    break;
                }
                if (!IsPrimitiveIdentityTag(absoluteTag))
                {
                    Fail(TernaryVmTrap.BufferTypeMismatch);
                    return;
                }
                if (Heap.CreatePrimitiveArrayIdentity(TernaryVmInteger.ToInt64(registers[0]),
                    TernaryVmInteger.ToInt64(registers[2]), absoluteTag, signedTagIdentity < 0,
                    out var newPrimitiveArrayIdentity) is { } primitiveCreateFault)
                {
                    Fail(primitiveCreateFault);
                    return;
                }
                registers[0] = newPrimitiveArrayIdentity;
                break;
            }
            case 3681 when enableStringArrayIdentities: // HIAINFO
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                int identityLength, identityCapacity;
                TernaryVmTrap? infoFault = kind == IdentityKind.Complex
                    ? Heap.ComplexArrayIdentitySize(registers[0], TernaryVmInteger.ToInt64(registers[4]),
                        out identityLength, out identityCapacity)
                    : kind == IdentityKind.Primitive
                    ? Heap.PrimitiveArrayIdentitySize(registers[0], TernaryVmInteger.ToInt64(registers[4]),
                        out identityLength, out identityCapacity)
                    : Heap.ArrayIdentitySize(registers[0], out identityLength, out identityCapacity);
                if (infoFault is { } arrayInfoFaultIdentity)
                {
                    Fail(arrayInfoFaultIdentity);
                    return;
                }
                registers[2] = TernaryVmInteger.FromInt64(identityLength);
                registers[3] = TernaryVmInteger.FromInt64(identityCapacity);
                break;
            }
            case 3682 when enableStringArrayIdentities: // HIALOAD (owning result)
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber loadedIdentity;
                TritNumber imaginary = registers[6];
                TernaryVmTrap? loadFault = kind == IdentityKind.Complex
                    ? Heap.LoadComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]), out loadedIdentity, out imaginary)
                    : kind == IdentityKind.Primitive
                    ? Heap.LoadPrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]), out loadedIdentity)
                    : Heap.LoadArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]), out loadedIdentity);
                if (loadFault is { } arrayLoadFaultIdentity)
                {
                    Fail(arrayLoadFaultIdentity);
                    return;
                }
                registers[3] = loadedIdentity;
                if (kind == IdentityKind.Complex) registers[6] = imaginary;
                break;
            }
            case 3683 when enableStringArrayIdentities: // HIASTORE (retain, then replace)
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TernaryVmTrap? storeFault = kind == IdentityKind.Complex
                    ? Heap.StoreComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]), registers[3], registers[6])
                    : kind == IdentityKind.Primitive
                    ? Heap.StorePrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]), registers[3])
                    : Heap.StoreArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]), registers[3]);
                if (storeFault is { } arrayStoreFaultIdentity)
                {
                    Fail(arrayStoreFaultIdentity);
                    return;
                }
                break;
            }
            case 3684 when enableStringArrayIdentities: // HIAAPPEND (spare capacity only)
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TernaryVmTrap? appendFault = kind == IdentityKind.Complex
                    ? Heap.AppendComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), registers[2], registers[6])
                    : kind == IdentityKind.Primitive
                    ? Heap.AppendPrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), registers[2])
                    : Heap.AppendArrayIdentity(registers[0], registers[2]);
                if (appendFault is { } arrayAppendFaultIdentity)
                {
                    Fail(arrayAppendFaultIdentity);
                    return;
                }
                break;
            }
            case 3685 when enableStringArrayIdentities: // HIAPOP (transfer removed owner)
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber poppedIdentity;
                TritNumber imaginary = registers[6];
                TernaryVmTrap? popFault = kind == IdentityKind.Complex
                    ? Heap.PopComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out poppedIdentity, out imaginary)
                    : kind == IdentityKind.Primitive
                    ? Heap.PopPrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out poppedIdentity)
                    : Heap.PopArrayIdentity(registers[0], out poppedIdentity);
                if (popFault is { } arrayPopFaultIdentity)
                {
                    Fail(arrayPopFaultIdentity);
                    return;
                }
                registers[3] = poppedIdentity;
                if (kind == IdentityKind.Complex) registers[6] = imaginary;
                break;
            }
            case 3686 when enableStringArrayIdentities: // HIARESERVE
            {
                if (Heap.ClassifyArrayIdentity(registers[0], out var kind) is { } identityKindFault)
                {
                    if (GrowthMetrics is { } invalidManagedGrowthIdentity)
                    {
                        invalidManagedGrowthIdentity.Requests++;
                        invalidManagedGrowthIdentity.Failures++;
                    }
                    Fail(identityKindFault);
                    return;
                }
                if (kind == IdentityKind.String && GrowthMetrics is { } managedGrowthIdentity) managedGrowthIdentity.Requests++;
                TernaryVmTrap? reserveFault = kind == IdentityKind.Complex
                    ? Heap.ReserveComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]))
                    : kind == IdentityKind.Primitive
                    ? Heap.ReservePrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]))
                    : Heap.ReserveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]));
                if (reserveFault is { } arrayReserveFaultIdentity)
                {
                    if (kind == IdentityKind.String && GrowthMetrics is { } failedManagedGrowthIdentity)
                        failedManagedGrowthIdentity.Failures++;
                    Fail(arrayReserveFaultIdentity);
                    return;
                }
                break;
            }
            case 3687 when enableStringArrayIdentities && enableAdaptivePush: // HIAPUSHADAPT
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TernaryVmTrap? identityAdaptiveFault = kind == IdentityKind.Complex
                    ? Heap.PushAdaptiveComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), registers[2], registers[6])
                    : kind == IdentityKind.Primitive
                    ? Heap.PushAdaptivePrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), registers[2])
                    : Heap.PushArrayIdentity(registers[0], registers[2]);
                if (identityAdaptiveFault is { } arrayAdaptiveFaultIdentity)
                {
                    Fail(arrayAdaptiveFaultIdentity);
                    return;
                }
                break;
            }
            case 3688 when enableStringArrayIdentities: // HIACOPY (owning result)
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber copiedIdentity;
                TernaryVmTrap? primitiveCopyFault = kind == IdentityKind.Complex
                    ? Heap.CopyComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out copiedIdentity)
                    : kind == IdentityKind.Primitive
                    ? Heap.CopyPrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out copiedIdentity)
                    : Heap.CopyArrayIdentity(registers[0], false, out copiedIdentity);
                if (primitiveCopyFault is { } arrayCopyFaultIdentity)
                {
                    Fail(arrayCopyFaultIdentity);
                    return;
                }
                registers[0] = copiedIdentity;
                break;
            }
            case 3689 when enableStringArrayIdentities: // HIADEEPCOPY (owning result)
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber copiedIdentity;
                TernaryVmTrap? deepCopyFault = kind == IdentityKind.Complex
                    ? Heap.CopyComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out copiedIdentity)
                    : kind == IdentityKind.Primitive
                    ? Heap.CopyPrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out copiedIdentity)
                    : Heap.CopyArrayIdentity(registers[0], true, out copiedIdentity);
                if (deepCopyFault is { } deepArrayCopyFaultIdentity)
                {
                    Fail(deepArrayCopyFaultIdentity);
                    return;
                }
                registers[0] = copiedIdentity;
                break;
            }
            case 3691 when enableStringArrayIdentities && enableStringArrayBulkMutation: // HIAPUSHMANY
            {
                long bulkPolicyIdentity = TernaryVmInteger.ToInt64(registers[3]);
                // Adaptive is an independent capability, even when this
                // particular invocation would fit without relocation.
                if (bulkPolicyIdentity == -1 && !enableAdaptivePush)
                {
                    Fail(TernaryVmTrap.InvalidSystemCall);
                    return;
                }
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TernaryVmTrap? primitiveBulkPushFault = kind == IdentityKind.Complex
                    ? Heap.PushManyComplexArrayIdentity(registers[0], registers[2],
                        TernaryVmInteger.ToInt64(registers[4]), bulkPolicyIdentity)
                    : kind == IdentityKind.Primitive
                    ? Heap.PushManyPrimitiveArrayIdentity(registers[0], registers[2],
                        TernaryVmInteger.ToInt64(registers[4]), bulkPolicyIdentity)
                    : Heap.PushManyArrayIdentity(registers[0], registers[2], bulkPolicyIdentity);
                if (primitiveBulkPushFault is { } bulkPushFaultIdentity)
                {
                    Fail(bulkPushFaultIdentity);
                    return;
                }
                break;
            }
            case 3692 when enableStringArrayIdentities && enableStringArrayBulkMutation: // HIAPOPMANY (owning suffix)
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber primitiveBulkSuffix;
                TernaryVmTrap? bulkPopIdentityFault = kind == IdentityKind.Complex
                    ? Heap.PopManyComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]), out primitiveBulkSuffix)
                    : kind == IdentityKind.Primitive
                    ? Heap.PopManyPrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[4]), out primitiveBulkSuffix)
                    : Heap.PopManyArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]), out primitiveBulkSuffix);
                if (bulkPopIdentityFault is { } bulkPopFaultIdentity)
                {
                    Fail(bulkPopFaultIdentity);
                    return;
                }
                registers[3] = primitiveBulkSuffix;
                break;
            }
            case 3690 when enableStringArrayIdentities: // HIASNAPSHOT
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber snapshot;
                TernaryVmTrap? snapshotIdentityFault = kind == IdentityKind.Complex
                    ? Heap.SnapshotComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out snapshot)
                    : kind == IdentityKind.Primitive
                    ? Heap.SnapshotPrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[4]), out snapshot)
                    : Heap.SnapshotArrayIdentity(registers[0], out snapshot);
                if (snapshotIdentityFault is { } snapshotFault)
                {
                    Fail(snapshotFault);
                    return;
                }
                registers[0] = snapshot;
                break;
            }
            case 3693 when enableStringArrayIdentities: // HIASLICE
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber slice;
                TernaryVmTrap? sliceIdentityFault = kind == IdentityKind.Complex
                    ? Heap.SliceComplexArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[3]), TernaryVmInteger.ToInt64(registers[4]), out slice)
                    : kind == IdentityKind.Primitive
                    ? Heap.SlicePrimitiveArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[3]), TernaryVmInteger.ToInt64(registers[4]), out slice)
                    : Heap.SliceArrayIdentity(registers[0], TernaryVmInteger.ToInt64(registers[2]),
                        TernaryVmInteger.ToInt64(registers[3]), out slice);
                if (sliceIdentityFault is { } identitySliceFault)
                {
                    Fail(identitySliceFault);
                    return;
                }
                registers[0] = slice;
                break;
            }
            case 3694 when enableStringArrayIdentities: // HIACAT
            {
                if (!TryIdentityKind(registers[0], out var kind)) return;
                TritNumber concatenated;
                TernaryVmTrap? concatIdentityFault = kind == IdentityKind.Complex
                    ? Heap.ConcatComplexArrayIdentities(registers[0], registers[2],
                        TernaryVmInteger.ToInt64(registers[4]), out concatenated)
                    : kind == IdentityKind.Primitive
                    ? Heap.ConcatPrimitiveArrayIdentities(registers[0], registers[2],
                        TernaryVmInteger.ToInt64(registers[4]), out concatenated)
                    : Heap.ConcatArrayIdentities(registers[0], registers[2], out concatenated);
                if (concatIdentityFault is { } identityConcatFault)
                {
                    Fail(identityConcatFault);
                    return;
                }
                registers[0] = concatenated;
                break;
            }
            case load:
            case store:
                if (!Heap.TryGetLiveHandle(registers[0], out var block, out int length))
                {
                    Fail(TernaryVmTrap.MemoryBounds);
                    return;
                }
                if (enableStringOwnership && Heap.IsManagedObject(block))
                {
                    Fail(TernaryVmTrap.BufferTypeMismatch);
                    return;
                }
                // Compare all 27 trits before converting to a host index.
                long offset = TernaryVmInteger.ToInt64(registers[2]);
                if (offset < 0 || offset >= length)
                {
                    Fail(TernaryVmTrap.IndexOutOfBounds);
                    return;
                }
                if (selector == load)
                    registers[3] = Heap.Read(block, (int)offset);
                else if (!Heap.TryWrite(block, (int)offset, registers[3]))
                {
                    Fail(TernaryVmTrap.MemoryLimitExceeded);
                    return;
                }
                break;
            default:
                Fail(TernaryVmTrap.InvalidSystemCall);
                return;
        }

        registers[1] = TernaryVmInteger.FromInt64(0);
        ProgramCounter++;
    }

    // HSTRNEW: r0 scalar count, r2 code-unit count, r3 active
    // SP-relative packed-word start. Read-only streaming source, no guest
    // execution or stack mutation between validation and heap publication.
    /// <summary>
    /// Construct a protected string from packed UTF-9T words on the active guest stack;
    /// validate full counts and span before reading or publishing.
    /// </summary>
    /// <param name="reference">Receives encoded string handle on success or initial zero on early rejection.</param>
    /// <returns>Null on success, otherwise an encoding, stack bounds or heap-service trap.</returns>
    private TernaryVmTrap? CreateStackString(out TritNumber reference)
    {
        reference = TernaryVmInteger.FromInt64(0);
        long scalars = TernaryVmInteger.ToInt64(registers[0]);
        long units = TernaryVmInteger.ToInt64(registers[2]);
        long offset = TernaryVmInteger.ToInt64(registers[3]);
        // Full signed register values, before narrowing or reading memory.
        if (scalars < 0 || units < scalars || units > int.MaxValue || units > 2L * scalars)
            return TernaryVmTrap.InvalidEncoding;

        long payloadWords = (units + 2) / 3;
        long activeWords = Layout.StackBase - StackPointer;
        // The zero-length span may be one-past the active stack; nonempty
        // spans must lie wholly within it. Subtraction avoids span overflow.
        if (offset < 0 || offset > activeWords || payloadWords > activeWords - offset)
            return TernaryVmTrap.StackBounds;

        int start = StackPointer + (int)offset;
        return Heap.CreateStringFromStagedWords((int)scalars, (int)units, (int)payloadWords,
            i => TernaryVmInteger.ToInt64(memory.Read(start + i)), out reference);
    }

    /// <summary>
    /// Validate a stack-pointer transition against the reserved stack range and adjust mapped
    /// stack pages accordingly.
    /// </summary>
    /// <param name="adjustment">Signed adjustment in words; negative grows the stack, positive releases pages and clears popped words in a retained resident page.</param>
    private void AdjustStack(long adjustment)
    {
        // Validate the entire signed 24-trit adjustment before touching any mapping.
        long proposed = checked(StackPointer + adjustment);
        if (proposed < Layout.StackLimit || proposed > Layout.StackBase)
        {
            AccessFault = new ExpandedVmAccessFault(TernaryVmOpcode.AdjustStack, proposed, ExpandedVmAccessFailure.StackBounds);
            Fail(TernaryVmTrap.StackBounds);
            return;
        }

        int next = (int)proposed;
        int oldPage = StackPointer / Page * Page;
        int newPage = next / Page * Page;
        // StackBase is page-aligned, so an empty stack maps no pages.
        for (int address = newPage; address < oldPage; address += Page)
            memory.Map(address);
        for (int address = oldPage; address < newPage; address += Page)
            memory.Unmap(address);

        // Clear only the popped prefix of a retained resident page. A nonresident
        // page already reads as zero, even when no free frames remain.
        if (next > StackPointer && next != newPage &&
            memory.Lookup(newPage).State == ExpandedVmPageState.Resident)
        {
            var zero = TernaryVmInteger.FromInt64(0);
            for (int i = Math.Max(StackPointer, newPage); i < next; i++)
                memory.Write(i, zero);
        }
        StackPointer = next;
        ProgramCounter++;
    }

    /// <summary>
    /// Perform a checked expanded-memory load or store using the image/stack layout and
    /// demand-zero memory, returning an access-specific fault if denied.
    /// </summary>
    /// <param name="space">Demand-zero memory containing the installed image and active stack.</param>
    /// <param name="layout">Checked image, heap, guard and stack layout.</param>
    /// <param name="sp">Current stack pointer in logical words.</param>
    /// <param name="registers">Mutable GPR array used for address bases and load/store data.</param>
    /// <param name="op">Decoded LD, ST, LDSP or STSP operation.</param>
    /// <returns>Null on completed transfer; otherwise an access-specific fault without the denied transfer.</returns>
    /// <exception cref="ArgumentException">Opcode is not a supported word transfer.</exception>
    internal static ExpandedVmAccessFault? Transfer(ExpandedVmMemory space, ExpandedVmLayout layout,
        int sp, TritNumber[] registers, TernaryVmInstruction op)
    {
        bool relative = op.Opcode is TernaryVmOpcode.LoadStack or TernaryVmOpcode.StoreStack;
        if (!relative && op.Opcode is not (TernaryVmOpcode.Load or TernaryVmOpcode.Store))
            throw new ArgumentException("Expected a word transfer.", nameof(op));

        long basis = relative ? sp : TernaryVmInteger.ToInt64(registers[op.SourceA]);
        long address = checked(basis + op.Immediate);
        if (relative && (address < sp || address >= layout.StackBase))
            return new ExpandedVmAccessFault(op.Opcode, address, ExpandedVmAccessFailure.StackBounds);
        bool store = op.Opcode is TernaryVmOpcode.Store or TernaryVmOpcode.StoreStack;
        ExpandedVmAccessFailure? denied = address switch
        {
            < 0 or >= ExpandedVmMemoryProfile.LogicalWords => ExpandedVmAccessFailure.OutsideAddressSpace,
            _ when address < layout.ImageEnd => store ? ExpandedVmAccessFailure.ReadOnlyImage : null,
            _ when address < layout.HeapStart => ExpandedVmAccessFailure.ImagePadding,
            _ when address < layout.GuardStart => ExpandedVmAccessFailure.ProtectedHeap,
            _ when address < layout.StackLimit => ExpandedVmAccessFailure.GuardPage,
            _ when address >= layout.StackBase => ExpandedVmAccessFailure.Unassigned,
            _ when address < sp => ExpandedVmAccessFailure.InactiveStack,
            _ => null
        };
        if (denied is { } reason) return new ExpandedVmAccessFault(op.Opcode, address, reason);
        if (space.Lookup(address).State == ExpandedVmPageState.Unmapped)
            return new ExpandedVmAccessFault(op.Opcode, address, ExpandedVmAccessFailure.Unmapped);

        // ST encodes its payload register in the destination field, as in v4.
        if (!store) registers[op.Destination] = space.Read(address);
        else if (!space.TryWrite(address, registers[op.Destination]))
            return new ExpandedVmAccessFault(op.Opcode, address, ExpandedVmAccessFailure.FrameExhaustion);
        return null;
    }

    /// <summary>
    /// Trap the expanded machine at the current instruction without advancing PC.
    /// </summary>
    /// <param name="trap">Terminal VM trap reason to record at the current PC.</param>
    private void Fail(TernaryVmTrap trap)
    {
        Trap = trap;
        State = TernaryVmState.Trapped;
    }
}
