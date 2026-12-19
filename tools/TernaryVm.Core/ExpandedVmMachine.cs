namespace Triad.TernaryVm;

/// <summary>Bounds are word addresses. StackBase is exclusive. One guard page precedes StackLimit.</summary>
public sealed record ExpandedVmLayout
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const int End = ExpandedVmMemoryProfile.LogicalWords;
    public const int DefaultStackLimit = End - Page * Page;

    public int ImageEnd { get; }
    public int HeapStart { get; }
    public int GuardStart => StackLimit - Page;
    public int StackLimit { get; }
    public int StackBase { get; }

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

public enum ExpandedVmAccessFailure
{
    OutsideAddressSpace, ReadOnlyImage, ImagePadding, ProtectedHeap, GuardPage,
    InactiveStack, Unassigned, Unmapped, FrameExhaustion, StackBounds
}

public readonly record struct ExpandedVmAccessFault(
    TernaryVmOpcode Opcode, long Address, ExpandedVmAccessFailure Reason);

public sealed record ExpandedVmSnapshot(TernaryVmState State, int ProgramCounter, int StackPointer,
    long MachineSteps, TernaryVmTrap? Trap, TernaryVmOpcode? UnsupportedOpcode,
    IReadOnlyList<TritNumber> Registers, ExpandedVmLayout Layout, int ImageFrames,
    int StackFrames, int HeapFrames, int FreeFrames, int ReservedTableEntries)
{
    public ExpandedVmAccessFault? AccessFault { get; init; }
    public int StackPages { get; init; }
    public int HeapPages { get; init; }
}

/// <summary>Opt-in v5 fetch, control flow and raw word access. No CLI or legacy machine dispatch.</summary>
public sealed class ExpandedVmMachine
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private readonly ExpandedVmMemory memory = new();
    private readonly bool enableAdaptivePush;
    internal ExpandedVmHeap Heap { get; }
    private readonly TritNumber[] registers = new TritNumber[TernaryVmMachine.RegisterCount];
    public ExpandedVmGrowthMetrics? GrowthMetrics => Heap.GrowthMetrics;
    private TernaryFloatAluMetrics floatMetrics;
    public TernaryFloatAluMetrics FloatMetrics => floatMetrics;
    public ExpandedVmLayout Layout { get; }
    public int ProgramCounter { get; private set; }
    public int StackPointer { get; private set; }
    public long MachineSteps { get; private set; }
    public TernaryVmState State { get; private set; } = TernaryVmState.Ready;
    public TernaryVmTrap? Trap { get; private set; }
    public TernaryVmOpcode? UnsupportedOpcode { get; private set; }

    public ExpandedVmAccessFault? AccessFault { get; private set; }

    public ExpandedVmMachine(TernaryVmImage image,
        int stackLimit = ExpandedVmLayout.DefaultStackLimit,
        int stackBase = ExpandedVmMemoryProfile.LogicalWords, bool profileGrowth = false,
        bool enableAdaptivePush = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        this.enableAdaptivePush = enableAdaptivePush;
        if (image.Version != 5)
            throw new ArgumentException("Expected a TRIADVM 5 image.", nameof(image));

        Layout = new(image.Words.Count, stackLimit, stackBase);
        TernaryVmImageCodec.ValidateBranchTargets(image.Words, image.Version);
        // Each page consumes one frame even if its first word is zero.
        // Only the constructor may write the image. Fetch always uses the mapped copy.
        for (int i = 0; i < Layout.ImageEnd; i++)
        {
            if (i % Page == 0) memory.Map(i);
            memory.Write(i, image.Words[i]);
        }
        Heap = new(memory, Layout);
        if (profileGrowth)
        {
            Heap.GrowthMetrics = new();
            Heap.GrowthMetrics.Observe(0, memory.AllocatedFrames);
        }
        Array.Fill(registers, TernaryVmInteger.FromInt64(0));
        ProgramCounter = image.EntryPoint;
        StackPointer = Layout.StackBase;
    }

    public ExpandedVmSnapshot Snapshot() => new(State, ProgramCounter, StackPointer, MachineSteps,
        Trap, UnsupportedOpcode, Array.AsReadOnly((TritNumber[])registers.Clone()), Layout,
        Layout.HeapStart / Page, memory.ResidentPages - Layout.HeapStart / Page - Heap.ResidentPages,
        Heap.ResidentPages,
        memory.FreeFrames, memory.ReservedTableEntries)
        {
            AccessFault = this.AccessFault,
            StackPages = memory.MappedPages - Layout.HeapStart / Page - Heap.MappedPages,
            HeapPages = Heap.MappedPages
        };

    // Read-only inspection of installed words, including after a terminal fault.
    internal TritNumber InspectImageWord(int address) =>
        address >= 0 && address < Layout.ImageEnd ? memory.Read(address)
            : throw new ArgumentOutOfRangeException(nameof(address));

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

    private bool Terminal => State is TernaryVmState.Halted or TernaryVmState.Trapped;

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
            op = TernaryVmInstructionCodec.Decode(memory.Read(ProgramCounter), imageVersion: 4);
        }
        catch (TernaryVmDecodeException ex)
        {
            Fail(ex.Trap);
            return;
        }

        switch (op.Opcode)
        {
            case TernaryVmOpcode.Float:
                if (TernaryVmFloatExecution.Execute(op, registers, ref floatMetrics) is { } floatFault)
                    Fail(floatFault);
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
            case load:
            case store:
                if (!Heap.TryGetLiveHandle(registers[0], out var block, out int length))
                {
                    Fail(TernaryVmTrap.MemoryBounds);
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

    private void Fail(TernaryVmTrap trap)
    {
        Trap = trap;
        State = TernaryVmState.Trapped;
    }
}
