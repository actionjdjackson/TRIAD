using System.Globalization;
using Triad.Text;
using System.Text;

namespace Triad.TernaryVm;

/// <summary>
/// Executes the fixed-size legacy VM architecture, including optional managed allocation,
/// typed monitor services and execution profiling.
/// </summary>
public sealed class TernaryVmMachine
{
    public const int RegisterCount = 9;
    public const int RamWordCount = 4096;

    private readonly TritNumber[] registers = new TritNumber[RegisterCount];
    private readonly LegacyVmMemory memory;
    private readonly TextReader input;
    private readonly TextWriter output;
    private ITernaryHeapAllocator? managedHeap;
    private int heapCeiling;
    private bool compactHeapMode;
    // Allocation identity, not a guess based on the first words of a text
    // object. Only compound string buffers have nested owners.
    private readonly HashSet<HeapHandle> stringBuffers = new();
    private readonly long compactGenerationLimit;

    /// <summary>
    /// Whether managed heap initialization selects the packed metadata allocator instead of the
    /// host-record allocator.
    /// </summary>
    public bool UsePackedAllocator { get; }
    /// <summary>
    /// Reserved protected metadata words if a packed heap exists, otherwise null; this storage
    /// is separate from guest RAM.
    /// </summary>
    public int? ReservedMetadataWords => (managedHeap as PackedTernaryHeapAllocator)?.ReservedMetadataWords;
    /// <summary>
    /// Current active protected metadata words if a packed heap exists, otherwise null.
    /// </summary>
    public int? ActiveMetadataWords => (managedHeap as PackedTernaryHeapAllocator)?.ActiveMetadataWords;
    /// <summary>
    /// Detached packed allocator logical ALU work report, or null if the heap is not packed,
    /// not initialized or profiling is disabled.
    /// </summary>
    public PackedHeapAluProfile? MetadataAluProfile => (managedHeap as PackedTernaryHeapAllocator)?.AluProfile;
    /// <summary>
    /// Detached packed allocator algorithm and per-operation traffic report, or null without a
    /// profiled packed heap.
    /// </summary>
    public PackedHeapAlgorithmProfile? MetadataAlgorithmProfile => (managedHeap as PackedTernaryHeapAllocator)?.AlgorithmProfile;
    /// <summary>
    /// Detached packed allocator protected word traffic and occupancy report, or null without a
    /// profiled packed heap.
    /// </summary>
    public PackedHeapMemoryProfile? MetadataProfile => (managedHeap as PackedTernaryHeapAllocator)?.MemoryProfile;
    /// <summary>
    /// Current heap diagnostics, or null before initialization; packed allocator host
    /// inspection suppresses workload accounting.
    /// </summary>
    public HeapDiagnostics? ManagedHeapDiagnostics => managedHeap is PackedTernaryHeapAllocator packed
        ? packed.Inspect(packed.Diagnostics) : managedHeap?.Diagnostics();
    /// <summary>
    /// Detached address-ordered heap partition, empty before initialization; host reporting
    /// does not charge packed metadata profiling.
    /// </summary>
    public IReadOnlyList<HeapBlockSnapshot> ManagedHeapBlocks => managedHeap is PackedTernaryHeapAllocator packed
        ? packed.Inspect(packed.Snapshot) : managedHeap?.Snapshot() ?? Array.Empty<HeapBlockSnapshot>();
    private readonly TernaryVmProfileCounters? profile;
    /// <summary>
    /// Detached guest execution profile, or null if execution profiling is disabled.
    /// </summary>
    public TernaryVmProfile? Profile => profile?.Snapshot(machineSteps);
    /// <summary>
    /// Image format version controlling instruction decoding and availability of monitor
    /// services.
    /// </summary>
    public int ImageVersion { get; }
    private int programCounter;
    private long machineSteps;
    private long? exitCode;
    private TernaryVmTrap? trap;
    private TernaryVmState state = TernaryVmState.Ready;
    private AluMetrics aluMetrics;
    private TernaryFloatAluMetrics floatMetrics;

    /// <summary>
    /// Initialize the registers, unified image-backed RAM, I/O streams and optional allocator
    /// and execution profiling settings.
    /// </summary>
    /// <param name="image">Loaded legacy executable image, including its words, entry point and version.</param>
    /// <param name="input">Host input stream, defaulting to Console.In when null.</param>
    /// <param name="output">Host output stream, defaulting to Console.Out when null.</param>
    /// <param name="compactGenerationLimit">Positive maximum number of compact-mode allocation generations allowed, at most the compact codec limit.</param>
    /// <param name="enableProfiling">Enable guest execution counters and packed metadata counters when that allocator is selected.</param>
    /// <param name="usePackedAllocator">Select the separately modeled packed allocator when a managed heap is initialized.</param>
    /// <exception cref="ArgumentOutOfRangeException">Compact generation limit is outside the supported positive range.</exception>
    /// <exception cref="ArgumentNullException">Image is null.</exception>
    /// <exception cref="NotSupportedException">Image version 5 or 6 requires the expanded execution engine.</exception>
    /// <remarks>The expanded engine is separate from this legacy machine; the constructor does not admit expanded images.</remarks>
    public TernaryVmMachine(TernaryVmImage image, TextReader? input = null, TextWriter? output = null,
        long compactGenerationLimit = CompactHeapReference.MaximumGeneration, bool enableProfiling = false, bool usePackedAllocator = false)
    {
        if (compactGenerationLimit < 1 || compactGenerationLimit > CompactHeapReference.MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(compactGenerationLimit));
        this.compactGenerationLimit = compactGenerationLimit;
        UsePackedAllocator = usePackedAllocator;
        profile = enableProfiling ? new TernaryVmProfileCounters() : null;
        ArgumentNullException.ThrowIfNull(image);
        if (image.Version is 5 or 6)
            throw new NotSupportedException($"TRIADVM {image.Version} requires the expanded memory execution engine, which is not yet enabled.");
        this.input = input ?? Console.In;
        this.output = output ?? Console.Out;
        ImageVersion = image.Version;
        programCounter = image.EntryPoint;

        TritNumber zero = TritNumber.Parse(new string('0', TernaryVmInteger.WordWidth));
        Array.Fill(registers, zero);
        memory = new LegacyVmMemory(image, zero, profile);
    }

    /// <summary>
    /// Capture the current machine state, optionally including a copy of RAM.
    /// </summary>
    /// <param name="includeMemory">Include a detached copy of all legacy RAM when true; otherwise omit memory.</param>
    /// <returns>Snapshot of status, PC, SP, step count, trap or exit code, copied registers and optional RAM, with image version.</returns>
    public TernaryVmSnapshot Snapshot(bool includeMemory = false)
    {
        var registerSnapshot = Array.AsReadOnly((TritNumber[])registers.Clone());
        IReadOnlyList<TritNumber> memorySnapshot = includeMemory
            ? memory.Snapshot()
            : Array.Empty<TritNumber>();
        return new TernaryVmSnapshot(
            state,
            programCounter,
            memory.StackPointer,
            machineSteps,
            trap,
            exitCode,
            registerSnapshot,
            memorySnapshot) { ImageVersion = ImageVersion };
    }

    /// <summary>
    /// Fetch, decode and execute one instruction when the machine is not terminal, recording
    /// faults and execution work.
    /// </summary>
    /// <returns>Snapshot after one instruction attempt, or the unchanged terminal state if already halted, exited or trapped; failed fetches and decode faults consume a step.</returns>
    /// <exception cref="OverflowException">Cumulative step counter cannot be incremented.</exception>
    public TernaryVmSnapshot Step()
    {
        if (IsTerminal(state))
            return Snapshot();

        state = TernaryVmState.Running;
        machineSteps = checked(machineSteps + 1);
        if (!memory.TryFetch(programCounter, out var word))
        {
            SetTrap(TernaryVmTrap.InvalidProgramCounter);
            return Snapshot();
        }

        TernaryVmInstruction instruction;
        try
        {
            instruction = TernaryVmInstructionCodec.Decode(word, ImageVersion);
        }
        catch (TernaryVmDecodeException exception)
        {
            if (profile is not null) profile.DecodeFaults++;
            SetTrap(exception.Trap);
            return Snapshot();
        }

        profile?.Dispatch(instruction);
        Execute(instruction);
        return Snapshot();
    }

    /// <summary>
    /// Execute instructions within the supplied budget and return the resulting stop reason
    /// and snapshot.
    /// </summary>
    /// <param name="maxInstructions">Positive maximum new instruction attempts for this invocation, not a cumulative lifetime cap.</param>
    /// <returns>Stop reason, steps for this invocation, final snapshot and cumulative integer and float ALU metrics; budget exhaustion does not set a terminal trap.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Instruction budget is less than one.</exception>
    /// <exception cref="OverflowException">Cumulative checked execution accounting exceeds its host range.</exception>
    public TernaryVmRunResult Run(long maxInstructions)
    {
        if (maxInstructions < 1)
            throw new ArgumentOutOfRangeException(nameof(maxInstructions), "Instruction limit must be positive.");

        long startSteps = machineSteps;
        while (!IsTerminal(state) && machineSteps - startSteps < maxInstructions)
            Step();

        long executed = machineSteps - startSteps;
        TernaryVmStopReason reason = state switch
        {
            TernaryVmState.Halted => TernaryVmStopReason.Halted,
            TernaryVmState.Exited => TernaryVmStopReason.Exited,
            TernaryVmState.Trapped => TernaryVmStopReason.Trapped,
            _ => TernaryVmStopReason.VmInstructionLimit
        };
        return new TernaryVmRunResult(reason, executed, Snapshot(), aluMetrics) { FloatMetrics = floatMetrics };
    }

    /// <summary>
    /// Dispatch the decoded instruction to the applicable register, ALU, memory, branch or
    /// monitor operation.
    /// </summary>
    /// <param name="instruction">Decoded instruction with operands validated for the selected image version; dispatch mutates machine state or records the architectural trap.</param>
    private void Execute(TernaryVmInstruction instruction)
    {
        int nextProgramCounter = programCounter + 1;
        switch (instruction.Opcode)
        {
            case TernaryVmOpcode.Field:
                ExecuteField(instruction, nextProgramCounter);
                return;
            case TernaryVmOpcode.Float:
                ExecuteFloat(instruction);
                return;
            case TernaryVmOpcode.Halt:
                state = TernaryVmState.Halted;
                return;
            case TernaryVmOpcode.LoadImmediate:
                registers[instruction.Destination] = TernaryVmInteger.FromInt64(instruction.Immediate);
                programCounter = nextProgramCounter;
                return;
            case TernaryVmOpcode.Move:
                registers[instruction.Destination] = registers[instruction.SourceA];
                programCounter = nextProgramCounter;
                return;
            case TernaryVmOpcode.Add:
                ExecuteAlu(AluOperation.Add, instruction.Destination, instruction.SourceA, instruction.SourceB);
                return;
            case TernaryVmOpcode.AddImmediate:
                ExecuteAluWithImmediate(AluOperation.Add, instruction.Destination, instruction.SourceA, instruction.Immediate);
                return;
            case TernaryVmOpcode.Subtract:
                ExecuteAlu(AluOperation.Subtract, instruction.Destination, instruction.SourceA, instruction.SourceB);
                return;
            case TernaryVmOpcode.Negate:
                ExecuteNegate(instruction.Destination, instruction.SourceA);
                return;
            case TernaryVmOpcode.Multiply:
                ExecuteAlu(AluOperation.Multiply, instruction.Destination, instruction.SourceA, instruction.SourceB);
                return;
            case TernaryVmOpcode.Divide:
                ExecuteAlu(AluOperation.Divide, instruction.Destination, instruction.SourceA, instruction.SourceB);
                return;
            case TernaryVmOpcode.Remainder:
                ExecuteAlu(AluOperation.Remainder, instruction.Destination, instruction.SourceA, instruction.SourceB);
                return;
            case TernaryVmOpcode.MultiplyByThree:
                ExecuteAluWithImmediate(AluOperation.Multiply, instruction.Destination, instruction.SourceA, 3);
                return;
            case TernaryVmOpcode.Compare:
                ExecuteCompare(instruction.Destination, instruction.SourceA, instruction.SourceB);
                return;
            case TernaryVmOpcode.Branch:
                Branch(instruction.Immediate);
                return;
            case TernaryVmOpcode.BranchZero:
                BranchIf(instruction.SourceA, instruction.Immediate, value => value == 0);
                return;
            case TernaryVmOpcode.BranchNegative:
                BranchIf(instruction.SourceA, instruction.Immediate, value => value < 0);
                return;
            case TernaryVmOpcode.BranchPositive:
                BranchIf(instruction.SourceA, instruction.Immediate, value => value > 0);
                return;
            case TernaryVmOpcode.Load:
                Load(instruction.Destination, instruction.SourceA, instruction.Immediate, nextProgramCounter);
                return;
            case TernaryVmOpcode.Store:
                Store(instruction.Destination, instruction.SourceA, instruction.Immediate, nextProgramCounter);
                return;
            case TernaryVmOpcode.CheckWidth:
                CheckWidth(instruction.Destination, instruction.Immediate, nextProgramCounter);
                return;
            case TernaryVmOpcode.AdjustStack:
                AdjustStack(instruction.Immediate, nextProgramCounter);
                return;
            case TernaryVmOpcode.LoadStack:
                LoadStack(instruction.Destination, instruction.Immediate, nextProgramCounter);
                return;
            case TernaryVmOpcode.StoreStack:
                StoreStack(instruction.Destination, instruction.Immediate, nextProgramCounter);
                return;
            case TernaryVmOpcode.SystemCall:
                SystemCall(instruction.Immediate, nextProgramCounter);
                return;
            case TernaryVmOpcode.Trap:
                SetTrap(instruction.Immediate switch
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
            default:
                SetTrap(TernaryVmTrap.InvalidOpcode);
                return;
        }
    }

    /// <summary>
    /// Execute a trit-field instruction and advance the PC only on success.
    /// </summary>
    /// <param name="instruction">Decoded extract or insert instruction; both original register operands are captured before writing.</param>
    /// <param name="nextProgramCounter">Sequential successor word address to commit after successful field routing.</param>
    /// <exception cref="InvalidOperationException">An unexpected field function bypassed decoder validation.</exception>
    private void ExecuteField(TernaryVmInstruction instruction, int nextProgramCounter)
    {
        // Both operands are captured before any destination update, even rd == rs.
        var source = registers[instruction.SourceA];
        var destination = registers[instruction.Destination];
        TritNumber result;
        try
        {
            result = instruction.FieldFunction switch
            {
                TernaryVmFieldFunction.Extract => TritFieldAlu.Extract(source, instruction.FieldStart, instruction.FieldWidth),
                TernaryVmFieldFunction.Insert => TritFieldAlu.Insert(destination, source, instruction.FieldStart, instruction.FieldWidth),
                _ => throw new InvalidOperationException("Decoder admitted an unknown field function.")
            };
        }
        catch (ArgumentException)
        {
            // Validated instruction bounds leave only checked insertion overflow.
            SetTrap(TernaryVmTrap.ArithmeticOverflow);
            return;
        }
        if (profile is not null)
        {
            if (instruction.FieldFunction == TernaryVmFieldFunction.Extract)
                profile.GuestExtractTrits += instruction.FieldWidth;
            else profile.GuestInsertTrits += instruction.FieldWidth;
        }
        registers[instruction.Destination] = result;
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Dispatch the float-family instruction to its execution helper and translate its return
    /// status into machine state.
    /// </summary>
    /// <param name="instruction">Decoded float-family opcode and register fields; helper updates cumulative float metrics and returns any architectural fault.</param>
    private void ExecuteFloat(TernaryVmInstruction instruction)
    {
        if (TernaryVmFloatExecution.Execute(instruction, registers, ref floatMetrics) is { } fault)
            SetTrap(fault);
        else programCounter++;
    }

    /// <summary>
    /// Run a two-register integer ALU operation and publish the result or arithmetic trap.
    /// </summary>
    /// <param name="operation">Integer binary ALU operation selected by dispatch.</param>
    /// <param name="destination">Destination register index, updated only for an integer result.</param>
    /// <param name="sourceA">First source register index.</param>
    /// <param name="sourceB">Second source register index.</param>
    /// <exception cref="InvalidOperationException">ALU returns an outcome kind other than integer or trap.</exception>
    private void ExecuteAlu(AluOperation operation, int destination, int sourceA, int sourceB)
    {
        AluOutcome outcome = BalancedTernaryAlu.Run(operation, registers[sourceA], registers[sourceB]);
        aluMetrics = AddMetrics(aluMetrics, outcome.Metrics);
        if (outcome is IntegerOutcome result)
        {
            registers[destination] = result.Value;
            programCounter++;
        }
        else if (outcome is TrapOutcome failure)
        {
            SetTrap(MapTrap(failure.Trap));
        }
        else
        {
            throw new InvalidOperationException($"Unexpected ALU outcome for {operation}.");
        }
    }

    /// <summary>
    /// Run an integer ALU operation with an encoded immediate operand.
    /// </summary>
    /// <param name="operation">Integer binary ALU operation selected by dispatch.</param>
    /// <param name="destination">Destination register index for the integer result.</param>
    /// <param name="sourceA">Left operand register index.</param>
    /// <param name="immediate">Signed immediate encoded as the right 27-trit operand.</param>
    /// <exception cref="InvalidOperationException">ALU returns an outcome kind other than integer or trap.</exception>
    private void ExecuteAluWithImmediate(AluOperation operation, int destination, int sourceA, long immediate)
    {
        TritNumber right = TernaryVmInteger.FromInt64(immediate);
        AluOutcome outcome = BalancedTernaryAlu.Run(operation, registers[sourceA], right);
        aluMetrics = AddMetrics(aluMetrics, outcome.Metrics);
        if (outcome is IntegerOutcome result)
        {
            registers[destination] = result.Value;
            programCounter++;
        }
        else if (outcome is TrapOutcome failure)
        {
            SetTrap(MapTrap(failure.Trap));
        }
        else
        {
            throw new InvalidOperationException($"Unexpected ALU outcome for {operation}.");
        }
    }

    /// <summary>
    /// Negate a register through the integer ALU and account for its work.
    /// </summary>
    /// <param name="destination">Destination register index.</param>
    /// <param name="source">Register containing the operand to negate.</param>
    /// <exception cref="InvalidOperationException">ALU returns an unexpected non-integer outcome.</exception>
    private void ExecuteNegate(int destination, int source)
    {
        AluOutcome outcome = BalancedTernaryAlu.Run(AluOperation.Negate, registers[source]);
        aluMetrics = AddMetrics(aluMetrics, outcome.Metrics);
        if (outcome is IntegerOutcome result)
        {
            registers[destination] = result.Value;
            programCounter++;
        }
        else
        {
            throw new InvalidOperationException("The ALU returned an unexpected outcome for negation.");
        }
    }

    /// <summary>
    /// Compare two register values and write the balanced three-way result.
    /// </summary>
    /// <param name="destination">Destination register index for minus one, zero or plus one.</param>
    /// <param name="sourceA">Left signed operand register index.</param>
    /// <param name="sourceB">Right signed operand register index.</param>
    /// <exception cref="InvalidOperationException">ALU returns an unexpected non-trit outcome.</exception>
    private void ExecuteCompare(int destination, int sourceA, int sourceB)
    {
        AluOutcome outcome = BalancedTernaryAlu.Run(AluOperation.Compare, registers[sourceA], registers[sourceB]);
        aluMetrics = AddMetrics(aluMetrics, outcome.Metrics);
        if (outcome is TritOutcome result)
        {
            registers[destination] = TernaryVmInteger.FromInt64(result.Value);
            programCounter++;
        }
        else
        {
            throw new InvalidOperationException("The ALU returned an unexpected outcome for comparison.");
        }
    }

    /// <summary>
    /// Resolve a checked PC-relative branch target and transfer control.
    /// </summary>
    /// <param name="offset">Signed word displacement relative to the instruction following the branch; invalid code targets trap.</param>
    private void Branch(long offset)
    {
        if (profile is not null) profile.BranchTaken++;
        if (TryGetBranchTarget(offset, out int target))
            programCounter = target;
    }

    /// <summary>
    /// Test the signed register value and take or skip the relative branch.
    /// </summary>
    /// <param name="register">Register whose signed value is tested.</param>
    /// <param name="offset">Signed branch displacement from the following instruction in words.</param>
    /// <param name="predicate">Predicate deciding whether to branch; false advances to the next instruction without target validation.</param>
    private void BranchIf(int register, long offset, Func<long, bool> predicate)
    {
        if (!predicate(TernaryVmInteger.ToInt64(registers[register])))
        {
            if (profile is not null) profile.BranchNotTaken++;
            programCounter++;
            return;
        }
        Branch(offset);
    }

    /// <summary>
    /// Load a raw word through checked guest address translation and advance the PC on
    /// success.
    /// </summary>
    /// <param name="destination">Register index receiving the loaded raw word.</param>
    /// <param name="baseRegister">Register holding the numeric base word address.</param>
    /// <param name="offset">Signed word displacement added to the base.</param>
    /// <param name="nextProgramCounter">Sequential successor PC committed only if the memory query succeeds; otherwise MemoryBounds traps.</param>
    private void Load(int destination, int baseRegister, long offset, int nextProgramCounter)
    {
        long address = checked(TernaryVmInteger.ToInt64(registers[baseRegister]) + offset);
        if (!memory.TryLoad(address, managedHeap, out var value))
        {
            SetTrap(TernaryVmTrap.MemoryBounds);
            return;
        }
        registers[destination] = value;
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Store a raw register word through checked guest memory access and advance on success.
    /// </summary>
    /// <param name="source">Register index supplying the raw word.</param>
    /// <param name="baseRegister">Register holding the numeric base word address.</param>
    /// <param name="offset">Signed word displacement added to the base.</param>
    /// <param name="nextProgramCounter">Sequential successor PC committed only on a permitted store; otherwise MemoryBounds traps.</param>
    private void Store(int source, int baseRegister, long offset, int nextProgramCounter)
    {
        long address = checked(TernaryVmInteger.ToInt64(registers[baseRegister]) + offset);
        if (!memory.TryStore(address, managedHeap, registers[source]))
        {
            SetTrap(TernaryVmTrap.MemoryBounds);
            return;
        }
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Validate that a signed register value fits the requested balanced-ternary integer
    /// width.
    /// </summary>
    /// <param name="register">Register index whose signed value must fit.</param>
    /// <param name="width">Requested signed width, one through 27 trits; other widths trap as InvalidEncoding.</param>
    /// <param name="nextProgramCounter">Sequential successor PC committed only on success; out-of-range values trap as ArithmeticOverflow.</param>
    private void CheckWidth(int register, long width, int nextProgramCounter)
    {
        if (width is < 1 or > TernaryVmInteger.WordWidth)
        {
            SetTrap(TernaryVmTrap.InvalidEncoding);
            return;
        }

        long value = TernaryVmInteger.ToInt64(registers[register]);
        if (value is < 0)
        {
            if (value < -TernaryVmInteger.MaximumForWidth((int)width))
            {
                SetTrap(TernaryVmTrap.ArithmeticOverflow);
                return;
            }
        }
        else if (value > TernaryVmInteger.MaximumForWidth((int)width))
        {
            SetTrap(TernaryVmTrap.ArithmeticOverflow);
            return;
        }
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Move the stack pointer within its permitted bounds, without overlapping the reserved
    /// heap.
    /// </summary>
    /// <param name="adjustment">Signed word adjustment to SP, negative for downward stack growth.</param>
    /// <param name="nextProgramCounter">Sequential successor PC committed if the resulting SP respects the image or managed heap ceiling; otherwise StackBounds traps.</param>
    private void AdjustStack(long adjustment, int nextProgramCounter)
    {
        if (!memory.TryAdjustStack(adjustment, managedHeap is null ? memory.ImageEnd : heapCeiling))
        {
            SetTrap(TernaryVmTrap.StackBounds);
            return;
        }
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Load a checked word from the active stack using an SP-relative offset.
    /// </summary>
    /// <param name="destination">Destination register index.</param>
    /// <param name="offset">Word displacement from the current stack pointer within the active stack.</param>
    /// <param name="nextProgramCounter">Sequential successor PC committed after a permitted load; otherwise StackBounds traps.</param>
    private void LoadStack(int destination, long offset, int nextProgramCounter)
    {
        if (!memory.TryLoadStack(offset, out var value))
        {
            SetTrap(TernaryVmTrap.StackBounds);
            return;
        }
        registers[destination] = value;
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Store a word in a checked active stack slot.
    /// </summary>
    /// <param name="source">Source register index containing the raw word.</param>
    /// <param name="offset">Word displacement from the current stack pointer within the active stack.</param>
    /// <param name="nextProgramCounter">Sequential successor PC committed after a permitted store; otherwise StackBounds traps.</param>
    private void StoreStack(int source, long offset, int nextProgramCounter)
    {
        if (!memory.TryStoreStack(offset, registers[source]))
        {
            SetTrap(TernaryVmTrap.StackBounds);
            return;
        }
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Dispatch a versioned monitor service using the existing guest system-call register
    /// convention.
    /// </summary>
    /// <param name="serviceId">Encoded numeric monitor service, with unsupported or version-gated IDs trapping as InvalidSystemCall.</param>
    /// <param name="nextProgramCounter">Sequential successor PC supplied to services; exit also records r0 as the exit code.</param>
    private void SystemCall(long serviceId, int nextProgramCounter)
    {
        if (profile is not null) TernaryVmProfileCounters.Count(profile.SystemCalls, serviceId);
        switch (serviceId)
        {
            case 1:
                ReadInteger(nextProgramCounter);
                return;
            case 2:
                WriteInteger(nextProgramCounter);
                return;
            case 3:
                exitCode = TernaryVmInteger.ToInt64(registers[0]);
                programCounter = nextProgramCounter;
                state = TernaryVmState.Exited;
                return;
            case 4 when ImageVersion >= 2:
                WriteFloat(nextProgramCounter);
                return;
            case 5 when ImageVersion >= 2:
                WriteBoolean(nextProgramCounter);
                return;
            case 6 when ImageVersion >= 2:
                WriteBuffer(nextProgramCounter);
                return;
            case 7 when ImageVersion >= 2:
                WriteUtf9T(nextProgramCounter);
                return;
            case 8 when ImageVersion >= 2:
                TraverseUtf9T(false, nextProgramCounter);
                return;
            case 9 when ImageVersion >= 2:
                TraverseUtf9T(true, nextProgramCounter);
                return;
            case 10 when ImageVersion >= 2:
                long scalar = TernaryVmInteger.ToInt64(registers[0]);
                if (scalar < 0 || scalar > UnicodeScalar.Maximum || !UnicodeScalar.IsValid((int)scalar))
                { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
                WriteLine(char.ConvertFromUtf32((int)scalar), nextProgramCounter);
                return;
            case 11 when ImageVersion >= 2:
                BinaryUtf9T(false, nextProgramCounter);
                return;
            case 12 when ImageVersion >= 2:
                BinaryUtf9T(true, nextProgramCounter);
                return;
            case 13 when ImageVersion >= 2:
                ExtendedSystemCall(nextProgramCounter);
                return;
            default:
                SetTrap(TernaryVmTrap.InvalidSystemCall);
                return;
        }
    }

    /// <summary>
    /// Read and validate a signed decimal integer from the configured input and return its
    /// status.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC for a completed read attempt. r1 receives zero on success (r0 holds the value), one on EOF or two for invalid or out-of-range input; I/O failure traps.</param>
    private void ReadInteger(int nextProgramCounter)
    {
        string? line;
        try
        {
            line = input.ReadLine();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            SetTrap(TernaryVmTrap.MonitorIoError);
            return;
        }

        if (line is null)
        {
            registers[1] = TernaryVmInteger.FromInt64(1);
            programCounter = nextProgramCounter;
            return;
        }

        if (!TryParseSignedDecimal(line, out long value) ||
            value < -TernaryVmInteger.MaximumForWidth(TernaryVmInteger.WordWidth) ||
            value > TernaryVmInteger.MaximumForWidth(TernaryVmInteger.WordWidth))
        {
            registers[1] = TernaryVmInteger.FromInt64(2);
            programCounter = nextProgramCounter;
            return;
        }

        registers[0] = TernaryVmInteger.FromInt64(value);
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Parse strict signed decimal input into a host integer without culture-dependent
    /// syntax.
    /// </summary>
    /// <param name="value">Input text consisting of ASCII decimal digits with an optional leading plus or minus and no whitespace.</param>
    /// <param name="result">Receives the signed Int64 value on success, or zero on rejection.</param>
    /// <returns>True when syntax and host range both succeed; does not yet enforce the guest's 27-trit bound.</returns>
    private static bool TryParseSignedDecimal(string value, out long result)
    {
        result = 0;
        if (value.Length == 0)
            return false;

        int firstDigit = value[0] is '+' or '-' ? 1 : 0;
        if (firstDigit == value.Length)
            return false;
        for (int i = firstDigit; i < value.Length; i++)
            if (value[i] is < '0' or > '9')
                return false;

        return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
    }

    // r0 = immutable text descriptor address; r3 = exclusive allocated heap end.
    // r0 = descriptor; r2 = scalar index (SYS 9); r3 = heap end.
    // Successful traversal returns a count or Unicode scalar in r0, status in r1.
    /// <summary>
    /// Invoke the allocator's first-fit request and count one guest allocation call when
    /// profiling; payload initialization is performed separately.
    /// </summary>
    /// <param name="heap">Active heap allocator.</param>
    /// <param name="words">Positive contiguous length in words.</param>
    /// <param name="handle">Receives a fresh handle on success or default on no fit.</param>
    /// <param name="pinned">True for a pinned block, false for a managed block.</param>
    /// <returns>True when allocation succeeds; false when no fitting free extent exists.</returns>
    private bool HeapAllocate(ITernaryHeapAllocator heap, int words, out HeapHandle handle, bool pinned)
    {
        if (profile is not null) profile.AllocatorAllocateCalls++;
        return heap.TryAllocate(words, out handle, pinned);
    }

    /// <summary>
    /// Query validated heap allocation size and account for the associated guest allocator
    /// call.
    /// </summary>
    /// <param name="heap">Allocator holding the allocation metadata.</param>
    /// <param name="handle">Exact live base and generation pair.</param>
    /// <returns>Extent size in words; stale handles are rejected by the allocator.</returns>
    /// <exception cref="InvalidOperationException">Handle has no live match.</exception>
    private int HeapSize(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        if (profile is not null) profile.AllocatorSizeCalls++;
        return heap.GetSize(handle);
    }

    /// <summary>
    /// Retain a live heap handle while accounting for the allocator call.
    /// </summary>
    /// <param name="heap">Allocator whose reference count is affected.</param>
    /// <param name="handle">Live identity to retain; pinned allocations remain unchanged.</param>
    /// <exception cref="InvalidOperationException">Unknown or stale handle.</exception>
    /// <exception cref="OverflowException">Managed count cannot be incremented.</exception>
    private void HeapRetain(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        if (profile is not null) profile.AllocatorRetainCalls++;
        heap.Retain(handle);
    }

    /// <summary>
    /// Validate owned string-buffer children before releasing the parent, then release child
    /// edges on final reclamation.
    /// </summary>
    /// <param name="heap">Active allocator supplying parent and child liveness.</param>
    /// <param name="handle">Live identity whose ownership is being released.</param>
    /// <returns>True when the parent allocation is finally reclaimed, false for pinned or still-owned blocks; the caller must clear the parent payload.</returns>
    /// <exception cref="InvalidOperationException">A required allocation identity is stale or unknown.</exception>
    /// <exception cref="ArgumentException">A marked string-buffer descriptor or child reference is malformed.</exception>
    /// <exception cref="OverflowException">Reclamation accounting cannot be increased.</exception>
    private bool HeapRelease(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        if (profile is not null) profile.AllocatorReleaseCalls++;
        // Validate all nested handles before releasing the parent. Payloads
        // are the authoritative reference words; this set only marks kind.
        HeapHandle[]? children = stringBuffers.Contains(handle) ? StringBufferChildren(heap, handle) : null;
        if (!heap.Release(handle)) return false;
        if (children is not null)
        {
            stringBuffers.Remove(handle);
            foreach (var child in children) DropOwnedHandle(heap, child);
        }
        return true;
    }

    /// <summary>
    /// Obtain heap diagnostic counters as guest-visible allocator work.
    /// </summary>
    /// <param name="heap">Active allocator to query.</param>
    /// <returns>Current heap geometry and cumulative allocation statistics, charged as a guest operation.</returns>
    private HeapDiagnostics HeapDiagnosticsForGuest(ITernaryHeapAllocator heap)
    {
        if (profile is not null) profile.AllocatorDiagnosticsCalls++;
        return heap.Diagnostics();
    }

    /// <summary>
    /// Obtain detached heap metadata records and account for the guest snapshot operation.
    /// </summary>
    /// <param name="heap">Active allocator to inspect.</param>
    /// <returns>Detached address-ordered block records, charged as guest work rather than host inspection.</returns>
    private IReadOnlyList<HeapBlockSnapshot> HeapSnapshotForGuest(ITernaryHeapAllocator heap)
    {
        if (profile is not null) profile.AllocatorSnapshotCalls++;
        return heap.Snapshot();
    }

    /// <summary>
    /// Validate allocator invariants and count the guest-requested diagnostic call.
    /// </summary>
    /// <param name="heap">Active allocator whose partition and lifetime accounting are checked.</param>
    private void HeapValidate(ITernaryHeapAllocator heap)
    {
        if (profile is not null) profile.AllocatorValidateCalls++;
        heap.ValidateInvariants();
    }

    /// <summary>
    /// Validate a UTF-9T descriptor and payload, then count scalars or return a checked
    /// scalar index.
    /// </summary>
    /// <param name="indexing">True to return the Unicode scalar at r2, false to return the validated scalar count; r0 supplies the descriptor base and r3 the heap end.</param>
    /// <param name="nextProgramCounter">Sequential successor PC on success, with result in r0 and status zero in r1; invalid span, malformed encoding or invalid index traps.</param>
    private void TraverseUtf9T(bool indexing, int nextProgramCounter)
    {
        long address = TernaryVmInteger.ToInt64(registers[0]);
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!ValidHeapSpan(address, end, 3))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        int start = (int)address;
        long scalars = TernaryVmInteger.ToInt64(memory.MonitorRead(start));
        long encoding = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 1));
        long units = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 2));
        if (encoding != Utf9TEncoding.Id || scalars < 0 || units < 0 || scalars > units || units > 2 * scalars)
        { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        long words = (units + 2) / 3;
        if (words > end - address - 3 || !ValidHeapSpan(address, end, 3 + words))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        var payload = memory.TextPayload(start + 3, (int)words);
        int value;
        try
        {
            if (indexing)
            {
                long index = TernaryVmInteger.ToInt64(registers[2]);
                // An out-of-word-range host index must not narrow silently.
                if (index < int.MinValue || index > int.MaxValue)
                {
                    Utf9TTritTraversal.ValidateAndCount(payload, (int)scalars, (int)units, memory.CountTextRead);
                    SetTrap(TernaryVmTrap.IndexOutOfBounds); return;
                }
                value = Utf9TTritTraversal.GetScalar(payload, (int)scalars, (int)units, (int)index, memory.CountTextRead);
            }
            else value = Utf9TTritTraversal.ValidateAndCount(payload, (int)scalars, (int)units, memory.CountTextRead);
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        catch (ArgumentOutOfRangeException) { SetTrap(TernaryVmTrap.IndexOutOfBounds); return; }
        registers[0] = TernaryVmInteger.FromInt64(value);
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Validate a string header, encoding tag and complete heap span before returning its
    /// geometry.
    /// </summary>
    /// <param name="address">Numeric string descriptor word address.</param>
    /// <param name="end">Exclusive claimed heap end.</param>
    /// <param name="start">Receives descriptor base after the initial span check; initially zero.</param>
    /// <param name="scalars">Receives declared scalar count on success.</param>
    /// <param name="units">Receives declared UTF-9T code-unit count on success.</param>
    /// <param name="words">Receives packed payload length in words, excluding the three-word header.</param>
    /// <returns>True if header geometry and span are valid; false records MemoryBounds or InvalidEncoding. Payload digits still require validation.</returns>
    private bool TryTextSpan(long address, long end, out int start, out int scalars, out int units, out int words)
    {
        start = scalars = units = words = 0;
        if (!ValidHeapSpan(address, end, 3))
        { SetTrap(TernaryVmTrap.MemoryBounds); return false; }
        start = (int)address;
        long s = TernaryVmInteger.ToInt64(memory.MonitorRead(start));
        long encoding = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 1));
        long u = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 2));
        if (encoding != Utf9TEncoding.Id || s < 0 || u < 0 || s > u || u > 2 * s)
        { SetTrap(TernaryVmTrap.InvalidEncoding); return false; }
        long w = (u + 2) / 3;
        if (w > end - address - 3 || !ValidHeapSpan(address, end, 3 + w))
        { SetTrap(TernaryVmTrap.MemoryBounds); return false; }
        scalars = (int)s; units = (int)u; words = (int)w;
        return true;
    }

    // r0/r2 = operand pointers; r3 = exclusive heap end. Concat returns
    // a fresh descriptor in r0 and advances r3 only on successful completion.
    /// <summary>
    /// Compare two raw-address UTF-9T operands or allocate a fresh concatenated string after
    /// validating both payloads.
    /// </summary>
    /// <param name="concatenate">True to concatenate; false for scalar-order comparison. Operand bases are r0 and r2, with r3 supplying the heap end.</param>
    /// <param name="nextProgramCounter">Sequential successor PC after success; comparison returns minus one, zero or plus one in r0, concatenation returns a new descriptor and updated heap boundary or generation as applicable.</param>
    private void BinaryUtf9T(bool concatenate, int nextProgramCounter)
    {
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!TryTextSpan(TernaryVmInteger.ToInt64(registers[0]), end, out int a, out int ac, out int au, out int aw) ||
            !TryTextSpan(TernaryVmInteger.ToInt64(registers[2]), end, out int b, out int bc, out int bu, out int bw)) return;
        var left = memory.TextPayload(a + 3, aw);
        var right = memory.TextPayload(b + 3, bw);
        try
        {
            if (!concatenate)
            {
                int comparison = Utf9TTritTraversal.Compare(left, ac, au, right, bc, bu, memory.CountTextRead);
                registers[0] = TernaryVmInteger.FromInt64(comparison);
            }
            else
            {
                // Validate even when allocation would fail. No RAM mutation until
                // both inputs and the complete destination span have been checked.
                Utf9TTritTraversal.ValidateAndCount(left, ac, au, memory.CountTextRead);
                Utf9TTritTraversal.ValidateAndCount(right, bc, bu, memory.CountTextRead);
                int totalUnits = au + bu;
                int size = 3 + (totalUnits + 2) / 3;
                if (managedHeap is null && size > memory.StackPointer - end)
                { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                var packed = Utf9TTritTraversal.Concat(left, ac, au, right, bc, bu, memory.CountTextRead);
                AllocateText(end, ac + bc, totalUnits, packed, nextProgramCounter);
                return;
            }
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Encode a generation-bearing heap handle using the compact reference format.
    /// </summary>
    /// <param name="handle">Canonical compact-address and generation pair, including null; no liveness check is performed here.</param>
    /// <returns>Packed 27-trit word with separate centered address and generation fields.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Address or generation exceeds the compact representation's bounds.</exception>
    private TritNumber PackHandle(HeapHandle handle)
    {
        if (profile is not null) profile.HandlePacks++;
        var packed = CompactHeapReference.PackFields(handle);
        if (profile is not null) profile.HandlePackTrits += CompactHeapReference.WordTrits;
        return packed;
    }

    /// <summary>
    /// Decode a compact reference word into its address and generation.
    /// </summary>
    /// <param name="word">Encoded compact reference word.</param>
    /// <returns>Range-checked address and generation, including canonical null; caller must validate actual allocation liveness.</returns>
    /// <exception cref="FormatException">Encoded fields form an invalid or reserved reference.</exception>
    /// <exception cref="ArgumentException">Word shape is not the required 27 trits.</exception>
    private HeapHandle UnpackHandle(TritNumber word)
    {
        if (profile is not null) profile.HandleUnpacks++;
        var handle = CompactHeapReference.UnpackFields(word);
        if (profile is not null) profile.HandleUnpackTrits += CompactHeapReference.WordTrits;
        return handle;
    }

    // Extended selector = family * 729 + operation (unsigned six-trit operation).
    // Family 1: slice=1, display format=2, exact format=3.
    /// <summary>
    /// Dispatch SYS 13 using the selector in r5 and the image's supported text, typed entry,
    /// managed heap and compact buffer service conventions.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC passed to the selected service, which publishes results/status or a trap.</param>
    private void ExtendedSystemCall(int nextProgramCounter)
    {
        long selector=TernaryVmInteger.ToInt64(registers[5]);
        if (profile is not null) TernaryVmProfileCounters.Count(profile.ExtendedSelectors, selector);
        if (selector == TernaryVmTypedEntry.WriteRangeSelector && ImageVersion >= 4)
        { WriteFloat(nextProgramCounter, 1); return; }
        if (selector == TernaryVmTypedEntry.ReadSelector)
        { ReadTypedEntry(nextProgramCounter); return; }
        if (selector is >= 2196 and <= 2203 && selector != 2202)
        { CompactHeapCall((int)selector, nextProgramCounter); return; }
        if (selector is >= 2188 and <= 2195 || selector == 2202)
        { ManagedHeapCall((int)selector, nextProgramCounter); return; }
        if (selector is >= 733 and <= 740)
        { CompactTextCall((int)selector, nextProgramCounter); return; }
        if (selector is >= 1459 and <= 1464)
        { CompactBufferCall((int)selector, nextProgramCounter); return; }
        ExtendedTextCall(selector, nextProgramCounter);
    }

    /// <summary>
    /// Dispatch typed input parsing and return the corresponding guest value, allocation or
    /// input status.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC for a completed typed input attempt. r2 initially specifies the type, r3 supplies heap geometry for aggregate results, r1 receives parse or allocation-limit status, and r0 receives a value or allocation base on success. Managed aggregate results return generation in r2.</param>
    private void ReadTypedEntry(int nextProgramCounter)
    {
        long tag = TernaryVmInteger.ToInt64(registers[2]);
        if (ImageVersion < 4 && (tag == TernaryVmFloatCodec.RangeTag || tag == TernaryVmTypedEntry.ArrayTagBase + TernaryVmFloatCodec.RangeTag))
        { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        bool array = TernaryVmTypedEntry.IsArrayTag(tag);
        if (!array && !TernaryVmTypedEntry.IsSupportedTag(tag))
        { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        // Bound the line before allocating an arbitrary-sized string. On limit
        // failure the generated prologue exits; the remainder is not consumed.
        bool text = tag is TernaryVmTypedEntry.CharTag or TernaryVmTypedEntry.StringTag;
        int maxChars = array ? TernaryVmTypedEntry.MaxArrayTokenChars :
            text ? TernaryVmTypedEntry.MaxTextTokenChars : TernaryVmTypedEntry.MaxNumericTokenChars;
        string? line;
        try
        {
            var token = new StringBuilder();
            int c;
            while ((c = input.Read()) != -1 && c != '\n' && c != '\r')
            {
                if (token.Length == maxChars)
                {
                    registers[1] = TernaryVmInteger.FromInt64(3);
                    programCounter = nextProgramCounter;
                    return;
                }
                token.Append((char)c);
            }
            if (c == '\r' && input.Peek() == '\n') input.Read();
            line = c == -1 && token.Length == 0 ? null : token.ToString();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        { SetTrap(TernaryVmTrap.MonitorIoError); return; }
        if (array)
        {
            long elementTag = tag - TernaryVmTypedEntry.ArrayTagBase;
            if (elementTag == TernaryVmTypedEntry.StringTag)
            {
                if (!compactHeapMode || managedHeap is null)
                { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
                int stringStatus = TernaryVmTypedEntry.ParseStringArray(line, out var strings);
                if (stringStatus != 0)
                {
                    registers[1] = TernaryVmInteger.FromInt64(stringStatus);
                    programCounter = nextProgramCounter;
                    return;
                }
                if (TernaryVmInteger.ToInt64(registers[3]) != heapCeiling)
                { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                AllocateEntryStrings(strings!, nextProgramCounter);
                return;
            }
            int arrayStatus = TernaryVmTypedEntry.ParseArray(elementTag, line, out var words);
            if (arrayStatus != 0)
            {
                registers[1] = TernaryVmInteger.FromInt64(arrayStatus);
                programCounter = nextProgramCounter;
                return;
            }
            long end = TernaryVmInteger.ToInt64(registers[3]);
            if (end < memory.ImageEnd || end > memory.StackPointer || (managedHeap is not null && end != heapCeiling))
            { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            AllocateEntryBuffer(end, elementTag, words!, nextProgramCounter);
            return;
        }
        if (text)
        {
            int textStatus = TernaryVmTypedEntry.ParseText(tag, line, out var encoded, out var scalar);
            if (textStatus == 0 && tag == TernaryVmTypedEntry.StringTag)
            {
                long end = TernaryVmInteger.ToInt64(registers[3]);
                if (end < memory.ImageEnd || end > memory.StackPointer || (managedHeap is not null && end != heapCeiling))
                { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                var packed = encoded!;
                // The UTF-9T codec is bounded by the wire length. Reject an
                // impossible payload before constructing per-word VM objects.
                if (packed.Words.Length > RamWordCount - 3)
                { TypedEntryLimit(nextProgramCounter); return; }
                var payload = new TritNumber[packed.Words.Length];
                for (int i = 0; i < payload.Length; i++) payload[i] = TernaryVmInteger.FromInt64(packed.Words[i]);
                AllocateText(end, packed.ScalarCount, packed.CodeUnitCount, payload, nextProgramCounter, entryInput: true);
                return;
            }
            if (textStatus == 0) registers[0] = scalar!;
            registers[1] = TernaryVmInteger.FromInt64(textStatus);
            programCounter = nextProgramCounter;
            return;
        }
        int status = TernaryVmTypedEntry.Parse(tag, line, out var word);
        if (status == 0) registers[0] = word!;
        registers[1] = TernaryVmInteger.FromInt64(status);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Dispatch extended text and typed-output services under the legacy monitor ABI.
    /// </summary>
    /// <param name="selector">730 for substring slice, 731 for display formatting or 732 for exact formatting; other selectors trap.</param>
    /// <param name="nextProgramCounter">Sequential successor PC for a newly allocated UTF-9T result. r0 supplies the source pointer or scalar, r2 the slice start or scalar tag, r4 the slice count, and r3 the heap end.</param>
    private void ExtendedTextCall(long selector, int nextProgramCounter)
    {
        if(selector is not (730 or 731 or 732)) { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        long end=TernaryVmInteger.ToInt64(registers[3]);
        if(end<memory.ImageEnd||end>memory.StackPointer||(managedHeap is not null && end!=heapCeiling)) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        try
        {
            if(selector==730)
            {
                if(!TryTextSpan(TernaryVmInteger.ToInt64(registers[0]),end,out int address,out int scalars,out int units,out int words))return;
                long start=TernaryVmInteger.ToInt64(registers[2]),count=TernaryVmInteger.ToInt64(registers[4]);
                var packed=Utf9TTritTraversal.Slice(memory.TextPayload(address+3,words),scalars,units,start,count,out int resultUnits,memory.CountTextRead);
                AllocateText(end,(int)count,resultUnits,packed,nextProgramCounter);
                return;
            }
            long tag=TernaryVmInteger.ToInt64(registers[2]);
            long value=TernaryVmInteger.ToInt64(registers[0]);
            string text;
            if(IsFloatTag(tag)) text=TernaryVmFloatCodec.FormatText(registers[0],selector==732,TernaryVmFloatCodec.IdForTag(tag));
            else if(tag==3)
            {
                if(value<0||value>UnicodeScalar.Maximum||!UnicodeScalar.IsValid((int)value)) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
                text=char.ConvertFromUtf32((int)value);
            }
            else if(tag==1)
            {
                if(value is not (0 or 1)) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
                text=value==1?"true":"false";
            }
            else if(tag==2||tag is >=101 and <=127||tag==140)
            {
                int width=tag==2?1:tag==140?27:(int)tag-100;
                long max=TernaryVmInteger.MaximumForWidth(width);
                if(value < -max||value>max) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
                text=value.ToString(CultureInfo.InvariantCulture);
            }
            else { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
            var encoded=Utf9TEncoding.Instance.Encode(text);
            var payload=new TritNumber[encoded.Words.Length];
            for(int i=0;i<payload.Length;i++)payload[i]=TernaryVmInteger.FromInt64(encoded.Words[i]);
            AllocateText(end,encoded.ScalarCount,encoded.CodeUnitCount,payload,nextProgramCounter);
        }
        catch(TernaryVmDecodeException e) { SetTrap(e.Trap); }
        catch(FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); }
        catch(ArgumentOutOfRangeException) { SetTrap(TernaryVmTrap.IndexOutOfBounds); }
    }

    // Compact text operations share the original UTF-9T algorithms. Validate
    // all input identities before any output or allocation, and expose a packed
    // result only after the underlying operation completes successfully.
    /// <summary>
    /// Resolve compact text handles to live numeric bases, invoke legacy UTF-9T services, and
    /// repack newly allocated text results. Requires compact heap mode; argument registers can
    /// be rewritten during translation.
    /// </summary>
    /// <param name="selector">Compact text selector 733 through 740 for print, count, index, compare, concatenate, slice or one of the two formatting modes.</param>
    /// <param name="nextProgramCounter">Sequential successor PC on success, with the service result in r0 as applicable and r1 zero; invalid handles or unsupported heap mode trap.</param>
    private void CompactTextCall(int selector, int nextProgramCounter)
    {
        if (!compactHeapMode || managedHeap is not { } heap)
        { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        // Translate a compact string reference into its live numeric heap address.
        long Address(TritNumber word)
        {
            var handle = UnpackHandle(word);
            if (handle == default) throw new ArgumentException("Null text handle.");
            _ = HeapSize(heap, handle);
            return handle.Address;
        }
        try
        {
            if (selector is not (739 or 740))
            {
                long left = Address(registers[0]);
                if (selector is 736 or 737)
                {
                    long right = Address(registers[2]);
                    registers[2] = TernaryVmInteger.FromInt64(right);
                }
                registers[0] = TernaryVmInteger.FromInt64(left);
            }
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        catch (ArgumentException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        catch (InvalidOperationException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
        switch (selector)
        {
            case 733: WriteUtf9T(nextProgramCounter); break;
            case 734: TraverseUtf9T(false, nextProgramCounter); break;
            case 735: TraverseUtf9T(true, nextProgramCounter); break;
            case 736: BinaryUtf9T(false, nextProgramCounter); break;
            case 737: BinaryUtf9T(true, nextProgramCounter); break;
            case 738: ExtendedTextCall(730, nextProgramCounter); break;
            case 739: ExtendedTextCall(731, nextProgramCounter); break;
            case 740: ExtendedTextCall(732, nextProgramCounter); break;
        }
        if (state == TernaryVmState.Running)
        {
            if (selector is >= 737 and <= 740)
                registers[0] = PackHandle(new HeapHandle(
                    (int)TernaryVmInteger.ToInt64(registers[0]), TernaryVmInteger.ToInt64(registers[2])));
            registers[1] = TernaryVmInteger.FromInt64(0);
        }
    }

    // r0 = handle (or allocation length), r2 = element tag, r4 = index,
    // r1 = store value. All descriptor checks precede heap mutation or output.
    /// <summary>
    /// Check whether the type tag denotes a float encoding admitted by this image version.
    /// </summary>
    /// <param name="tag">Candidate scalar/buffer element tag.</param>
    /// <returns>True for the precision format or for the range format when image version is at least four.</returns>
    private bool IsFloatTag(long tag) => tag == TernaryVmFloatCodec.PrecisionTag || ImageVersion >= 4 && tag == TernaryVmFloatCodec.RangeTag;

    /// <summary>
    /// Dispatch compact primitive and string-buffer operations after validating their handles
    /// and type information.
    /// </summary>
    /// <param name="selector">Compact buffer selector 1459 through 1464 for allocation, copy, length, load, store or print. r0 is length or handle, r2 element tag, r4 index and r1 store word.</param>
    /// <param name="nextProgramCounter">Sequential successor PC after the service completes; results are returned in r0 where applicable, r1 is cleared and r3 reports the heap ceiling.</param>
    private void CompactBufferCall(int selector, int nextProgramCounter)
    {
        if (!compactHeapMode || managedHeap is not { } heap)
        { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        long tag = TernaryVmInteger.ToInt64(registers[2]);
        if (tag == TernaryVmTypedEntry.StringTag)
        { CompactStringBufferCall(selector, nextProgramCounter); return; }
        if (!(tag is 1 or 2 or TernaryVmTypedEntry.CharTag || IsFloatTag(tag) || tag is >= 101 and <= 127))
        { SetTrap(TernaryVmTrap.BufferTypeMismatch); return; }
        int start = 0, length;
        if (selector == 1459)
        {
            long count = TernaryVmInteger.ToInt64(registers[0]);
            if (count < 0) { SetTrap(TernaryVmTrap.InvalidAllocationSize); return; }
            if (count > RamWordCount - 2) { SetTrap(TernaryVmTrap.MemoryLimitExceeded); return; }
            length = (int)count;
        }
        else
        {
            try
            {
                var handle = UnpackHandle(registers[0]);
                if (handle == default) throw new ArgumentException("Null buffer handle.");
                if (stringBuffers.Contains(handle))
                { SetTrap(TernaryVmTrap.BufferTypeMismatch); return; }
                int size = HeapSize(heap, handle);
                start = handle.Address;
                if (size < 2) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                long count = TernaryVmInteger.ToInt64(memory.MonitorRead(start));
                if (count < 0 || count != size - 2)
                { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                if (TernaryVmInteger.ToInt64(memory.MonitorRead(start + 1)) != tag)
                { SetTrap(TernaryVmTrap.BufferTypeMismatch); return; }
                length = (int)count;
            }
            catch (FormatException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            catch (ArgumentException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            catch (InvalidOperationException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        }
        if (selector is 1459 or 1460)
        {
            // Compute canonical F27 zero before allocating. Raw integer zero
            // is not a valid float zero (the exponent must be the selected Emin).
            var initial = IsFloatTag(tag)
                ? TernaryVmFloatCodec.ZeroForTag(tag)
                : TernaryVmInteger.FromInt64(0);
            if (!TryManagedAllocate(length + 2, false, out var result)) return;
            memory.MonitorWrite(result.Address, TernaryVmInteger.FromInt64(length));
            memory.MonitorWrite(result.Address + 1, TernaryVmInteger.FromInt64(tag));
            if (selector == 1460)
            {
                memory.CopyPayload(start + 2, result.Address + 2, length);
            }
            else if (IsFloatTag(tag))
                memory.InitializeWords(result.Address + 2, length, initial);
            registers[0] = PackHandle(result);
        }
        else if (selector == 1461) registers[0] = TernaryVmInteger.FromInt64(length);
        else if (selector is 1462 or 1463)
        {
            long index = TernaryVmInteger.ToInt64(registers[4]);
            if (index < 0 || index >= length)
            { SetTrap(TernaryVmTrap.IndexOutOfBounds); return; }
            int cell = start + 2 + (int)index;
            if (selector == 1462) registers[0] = memory.MonitorRead(cell);
            else
            {
                if (tag == TernaryVmTypedEntry.CharTag && !ValidScalar(TernaryVmInteger.ToInt64(registers[1])))
                { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
                memory.MonitorWrite(cell, registers[1]);
            }
        }
        else if (selector == 1464)
        {
            registers[0] = TernaryVmInteger.FromInt64(start);
            registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
            WriteBuffer(nextProgramCounter);
            if (state != TernaryVmState.Running) return;
        }
        registers[1] = TernaryVmInteger.FromInt64(0);
        registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
        programCounter = nextProgramCounter;
    }

    // String buffers use the same two-word descriptor, with one packed
    // address/generation handle per cell. Each cell owns one immutable text
    // reference. The allocation kind set is VM runtime metadata only.
    /// <summary>
    /// Validate a registered string-buffer identity and its exact two-word descriptor geometry
    /// before accessing children.
    /// </summary>
    /// <param name="heap">Active compact heap allocator.</param>
    /// <param name="handle">Candidate parent identity, which must be marked as a string buffer.</param>
    /// <returns>Number of child reference words following the header.</returns>
    /// <exception cref="ArgumentException">Identity is not marked as a string buffer or its header is inconsistent.</exception>
    /// <exception cref="InvalidOperationException">Parent identity is not live.</exception>
    private int StringBufferLength(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        if (!stringBuffers.Contains(handle)) throw new ArgumentException("Not a live string buffer.");
        int size = HeapSize(heap, handle);
        if (size < 2 || TernaryVmInteger.ToInt64(memory.MonitorRead(handle.Address)) != size - 2 ||
            TernaryVmInteger.ToInt64(memory.MonitorRead(handle.Address + 1)) != TernaryVmTypedEntry.StringTag)
            throw new ArgumentException("Invalid string buffer descriptor.");
        return size - 2;
    }

    /// <summary>
    /// Decode a child reference and validate its live string extent, kind and encoded header.
    /// </summary>
    /// <param name="heap">Active allocator used to validate the decoded child identity.</param>
    /// <param name="word">Packed reference stored in a string-buffer cell; must be non-null and not another string-buffer parent.</param>
    /// <returns>Live handle with a consistent string header and exact extent size; this check does not decode all UTF-9T payload digits.</returns>
    /// <exception cref="ArgumentException">Reference word shape or string geometry is invalid.</exception>
    /// <exception cref="FormatException">Compact handle encoding is invalid.</exception>
    /// <exception cref="InvalidOperationException">Decoded identity has no live allocation.</exception>
    private HeapHandle StringChild(ITernaryHeapAllocator heap, TritNumber word)
    {
        var handle = UnpackHandle(word);
        if (handle == default || stringBuffers.Contains(handle)) throw new ArgumentException("Invalid string element handle.");
        int size = HeapSize(heap, handle);
        if (size < 3 || TernaryVmInteger.ToInt64(memory.MonitorRead(handle.Address + 1)) != Utf9TEncoding.Id)
            throw new ArgumentException("Invalid string element descriptor.");
        long units = TernaryVmInteger.ToInt64(memory.MonitorRead(handle.Address + 2));
        long scalars = TernaryVmInteger.ToInt64(memory.MonitorRead(handle.Address));
        if (scalars < 0 || units < scalars || units > 2 * scalars || units > 3L * (size - 3) || (units + 2) / 3 != size - 3)
            throw new ArgumentException("Invalid string element bounds.");
        return handle;
    }

    /// <summary>
    /// Collect and validate the owned child handles from every live string-buffer slot.
    /// </summary>
    /// <param name="heap">Active allocator used for parent and child liveness checks.</param>
    /// <param name="handle">Live string-buffer parent identity.</param>
    /// <returns>Array of validated child identities in cell order, including duplicates; no new references are retained.</returns>
    private HeapHandle[] StringBufferChildren(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        int length = StringBufferLength(heap, handle);
        var result = new HeapHandle[length];
        for (int i = 0; i < length; i++) result[i] = StringChild(heap, memory.MonitorRead(handle.Address + 2 + i));
        return result;
    }

    /// <summary>
    /// Decode the packed UTF-9T payload of a string element into host text.
    /// </summary>
    /// <param name="heap">Active allocator used to query the live extent length.</param>
    /// <param name="handle">Previously validated string child handle.</param>
    /// <returns>Host Unicode string decoded from the entire UTF-9T payload.</returns>
    /// <exception cref="FormatException">Packed UTF-9T data is invalid.</exception>
    private string DecodeArrayString(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        int size = HeapSize(heap, handle);
        int start = handle.Address;
        int scalars = checked((int)TernaryVmInteger.ToInt64(memory.MonitorRead(start)));
        int units = checked((int)TernaryVmInteger.ToInt64(memory.MonitorRead(start + 2)));
        var payload = new long[size - 3];
        for (int i = 0; i < payload.Length; i++) payload[i] = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 3 + i));
        return Utf9TEncoding.Instance.Decode(new PackedTernaryText(Utf9TEncoding.Id, scalars, units, payload));
    }

    /// <summary>
    /// Release an owned handle and clear its payload when the extent is finally reclaimed.
    /// </summary>
    /// <param name="heap">Active allocator whose reference count is released.</param>
    /// <param name="handle">One owned live allocation identity; after final release clears its payload words to zero.</param>
    private void DropOwnedHandle(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        int size = HeapSize(heap, handle);
        if (HeapRelease(heap, handle)) memory.ReclaimWords(handle.Address, size, TernaryVmInteger.FromInt64(0));
    }

    /// <summary>
    /// Allocate and initialize a managed string object from an already encoded UTF-9T value.
    /// </summary>
    /// <param name="text">Already encoded UTF-9T text, including scalar count, unit count and packed words.</param>
    /// <param name="entryNextPc">Successor PC for a typed-entry allocation-limit status, or null to trap on allocation failure.</param>
    /// <param name="handle">Receives one new managed owner on success.</param>
    /// <returns>True when header and payload are installed; false for a rejected allocation, with guest status or trap already recorded.</returns>
    private bool TryNewStringObject(PackedTernaryText text, int? entryNextPc, out HeapHandle handle)
    {
        if (!TryManagedAllocate(3 + text.Words.Length, false, out handle, entryNextPc)) return false;
        memory.MonitorWrite(handle.Address, TernaryVmInteger.FromInt64(text.ScalarCount));
        memory.MonitorWrite(handle.Address + 1, TernaryVmInteger.FromInt64(Utf9TEncoding.Id));
        memory.MonitorWrite(handle.Address + 2, TernaryVmInteger.FromInt64(text.CodeUnitCount));
        for (int i = 0; i < text.Words.Length; i++)
            memory.MonitorWrite(handle.Address + 3 + i, TernaryVmInteger.FromInt64(text.Words[i]));
        return true;
    }

    // Build a complete object before exposing it. In particular, exhaustion
    // halfway through string input must not leave any orphaned children.
    /// <summary>
    /// Stage a managed string-buffer parent with one owned reference per cell, rolling back
    /// staged parent and child ownership on incomplete construction.
    /// </summary>
    /// <param name="length">Nonnegative number of cells; supplied arrays must contain at least this many elements.</param>
    /// <param name="strings">Optional pre-encoded text per cell, used to allocate independent text objects when copy is null.</param>
    /// <param name="copy">Optional validated existing child identities to retain and install; takes precedence over strings. Both null means allocate empty text for every cell.</param>
    /// <param name="entryNextPc">Successor PC for typed-entry limit status, or null to trap if allocation fails.</param>
    /// <param name="parent">Receives the complete registered parent identity on success, or default on failure.</param>
    /// <returns>True when the parent is registered and all child edges installed; false when an allocation fails. Staged ownership is dropped on unsuccessful exit, not historical allocation counters.</returns>
    private bool TryNewStringBuffer(int length, PackedTernaryText[]? strings, HeapHandle[]? copy,
        int? entryNextPc, out HeapHandle parent)
    {
        parent = default;
        var heap = managedHeap!;
        if (!TryManagedAllocate(length + 2, false, out var buffer, entryNextPc)) return false;
        var installed = new List<HeapHandle>(length);
        bool success = false;
        try
        {
            memory.MonitorWrite(buffer.Address, TernaryVmInteger.FromInt64(length));
            memory.MonitorWrite(buffer.Address + 1, TernaryVmInteger.FromInt64(TernaryVmTypedEntry.StringTag));
            var empty = strings is null && copy is null ? Utf9TEncoding.Instance.Encode("") : null;
            for (int i = 0; i < length; i++)
            {
                HeapHandle child;
                if (copy is not null)
                {
                    child = copy[i];
                    HeapRetain(heap, child);
                }
                else if (!TryNewStringObject(strings is null ? empty! : strings[i], entryNextPc, out child))
                    return false;
                installed.Add(child);
                memory.MonitorWrite(buffer.Address + 2 + i, PackHandle(child));
            }
            stringBuffers.Add(buffer);
            parent = buffer;
            success = true;
            return true;
        }
        finally
        {
            if (!success)
            {
                foreach (var child in installed) DropOwnedHandle(heap, child);
                DropOwnedHandle(heap, buffer);
            }
        }
    }

    /// <summary>
    /// Allocate a complete typed-input string array, reclaiming staged children if
    /// construction fails.
    /// </summary>
    /// <param name="strings">Prevalidated encoded strings, one per input element.</param>
    /// <param name="nextProgramCounter">Sequential successor PC on success or allocation-limit status; r0 and r2 return the parent base and generation on success, r3 the heap ceiling, r1 the status.</param>
    private void AllocateEntryStrings(PackedTernaryText[] strings, int nextProgramCounter)
    {
        if (!TryNewStringBuffer(strings.Length, strings, null, nextProgramCounter, out var parent)) return;
        registers[0] = TernaryVmInteger.FromInt64(parent.Address);
        registers[2] = TernaryVmInteger.FromInt64(parent.Generation);
        registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Dispatch compact string-buffer operations, validating and updating ownership edges.
    /// </summary>
    /// <param name="selector">Compact buffer selector 1459 through 1464 in string mode. r0 supplies count or parent handle, r4 index and r1 incoming child for store. Loads borrow the child, copies retain children, and stores retain before dropping the old edge.</param>
    /// <param name="nextProgramCounter">Sequential successor PC after successful service; r0 holds any returned handle or length, r1 zero and r3 the heap ceiling. Validation faults map to guest traps.</param>
    private void CompactStringBufferCall(int selector, int nextProgramCounter)
    {
        var heap = managedHeap!;
        try
        {
            if (selector == 1459)
            {
                long count = TernaryVmInteger.ToInt64(registers[0]);
                if (count < 0) { SetTrap(TernaryVmTrap.InvalidAllocationSize); return; }
                if (count > RamWordCount - 2) { SetTrap(TernaryVmTrap.MemoryLimitExceeded); return; }
                if (!TryNewStringBuffer((int)count, null, null, null, out var created)) return;
                registers[0] = PackHandle(created);
            }
            else
            {
                var parent = UnpackHandle(registers[0]);
                int length = StringBufferLength(heap, parent);
                if (selector == 1460)
                {
                    var children = StringBufferChildren(heap, parent);
                    if (!TryNewStringBuffer(length, null, children, null, out var copied)) return;
                    registers[0] = PackHandle(copied);
                    if (profile is not null) profile.CopyPayloadWords += length;
                }
                else if (selector == 1461) registers[0] = TernaryVmInteger.FromInt64(length);
                else if (selector is 1462 or 1463)
                {
                    long index = TernaryVmInteger.ToInt64(registers[4]);
                    if (index < 0 || index >= length) { SetTrap(TernaryVmTrap.IndexOutOfBounds); return; }
                    int cell = parent.Address + 2 + (int)index;
                    var oldWord = memory.MonitorRead(cell);
                    var old = StringChild(heap, oldWord);
                    if (selector == 1462) registers[0] = oldWord; // borrowed; compiler retains before dropping the buffer
                    else
                    {
                        var incoming = StringChild(heap, registers[1]);
                        // Retain first, including when both identities are equal.
                        HeapRetain(heap, incoming);
                        memory.MonitorWrite(cell, registers[1]);
                        DropOwnedHandle(heap, old);
                    }
                }
                else if (selector == 1464)
                {
                    var children = StringBufferChildren(heap, parent);
                    var text = new StringBuilder("[");
                    for (int i = 0; i < children.Length; i++)
                    {
                        if (i != 0) text.Append(", ");
                        text.Append(QuoteText(DecodeArrayString(heap, children[i]), false));
                    }
                    text.Append(']');
                    WriteLine(text.ToString(), nextProgramCounter);
                    if (state != TernaryVmState.Running) return;
                }
            }
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        catch (ArgumentException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        catch (InvalidOperationException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        catch (OverflowException) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
        registers[1] = TernaryVmInteger.FromInt64(0);
        registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Check whether an integer represents a valid Unicode scalar.
    /// </summary>
    /// <param name="value">Candidate integer code point, checked before narrowing to Int32.</param>
    /// <returns>True for a Unicode scalar from zero through U+10FFFF excluding surrogates.</returns>
    private static bool ValidScalar(long value) => value >= 0 && value <= 0x10FFFF && Rune.IsValid((int)value);

    // Same literal spelling as TIR's TextLiterals.Quote, without taking a
    // dependency from VM.Core on TIR.Core.
    /// <summary>
    /// Format a host string using the corresponding TRIAD quoted literal spelling, escaping
    /// delimiters, backslashes and control characters.
    /// </summary>
    /// <param name="value">Host text whose runes are to be quoted.</param>
    /// <param name="character">True for single-quote character delimiters, false for double-quote string delimiters; does not enforce character length.</param>
    /// <returns>Delimited and escaped textual representation.</returns>
    private static string QuoteText(string value, bool character)
    {
        char quote = character ? '\'' : '"';
        var text = new StringBuilder().Append(quote);
        foreach (var rune in value.EnumerateRunes())
        {
            int c = rune.Value;
            if (c == quote || c == '\\') text.Append('\\').Append((char)c);
            else if (c == '\n') text.Append("\\n");
            else if (c == '\r') text.Append("\\r");
            else if (c == '\t') text.Append("\\t");
            else if (c == 0) text.Append("\\0");
            else if (c < 32 || c == 127) text.Append("\\u{").Append(c.ToString("X", CultureInfo.InvariantCulture)).Append('}');
            else text.Append(rune.ToString());
        }
        return text.Append(quote).ToString();
    }

    /// <summary>
    /// Return typed-input allocation-limit status and advance the program counter without
    /// trapping.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC for returning r1 equal to three, without setting a trap or publishing an allocation.</param>
    private void TypedEntryLimit(int nextProgramCounter)
    {
        registers[1] = TernaryVmInteger.FromInt64(3);
        programCounter = nextProgramCounter;
    }

    // Same [length, element tag, payload...] layout used by guest-created
    // buffers. Validate every element before entering this allocation path.
    /// <summary>
    /// Install a parsed primitive input array as a two-word length/type header and contiguous
    /// payload; publish the result only after reservation succeeds.
    /// </summary>
    /// <param name="end">Current unmanaged heap end or validated managed heap ceiling.</param>
    /// <param name="elementTag">Element type tag for the array header.</param>
    /// <param name="words">Prevalidated element words; one per cell.</param>
    /// <param name="nextProgramCounter">Sequential successor PC for success or input allocation-limit status. Success publishes r0 base, r1 zero, r3 boundary and r2 generation if managed.</param>
    private void AllocateEntryBuffer(long end, long elementTag, TritNumber[] words, int nextProgramCounter)
    {
        int size = checked(words.Length + 2);
        int dest;
        if (managedHeap is not null)
        {
            if (!TryManagedAllocate(size, false, out var handle, nextProgramCounter)) return;
            dest = handle.Address;
            registers[2] = TernaryVmInteger.FromInt64(handle.Generation);
        }
        else
        {
            if (!memory.TryReserveLegacy(end, size, out dest)) { TypedEntryLimit(nextProgramCounter); return; }
        }
        memory.MonitorWrite(dest, TernaryVmInteger.FromInt64(words.Length));
        memory.MonitorWrite(dest + 1, TernaryVmInteger.FromInt64(elementTag));
        memory.WritePayload(dest + 2, words);
        registers[0] = TernaryVmInteger.FromInt64(dest);
        registers[3] = TernaryVmInteger.FromInt64(managedHeap is null ? end + size : heapCeiling);
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Allocate and write a complete packed string descriptor and return its address,
    /// generation when managed, and status.
    /// </summary>
    /// <param name="end">Current unmanaged bump pointer or exclusive managed heap ceiling.</param>
    /// <param name="scalars">Validated Unicode scalar count for header word zero.</param>
    /// <param name="units">Validated UTF-9T code-unit count for header word two.</param>
    /// <param name="payload">Packed UTF-9T words following the header.</param>
    /// <param name="nextProgramCounter">Sequential successor PC for successful allocation or typed-input limit status.</param>
    /// <param name="entryInput">True for typed input, returning limit status instead of allocation failure trap; other invalid spans still trap.</param>
    private void AllocateText(long end,int scalars,int units,TritNumber[] payload,int nextProgramCounter, bool entryInput = false)
    {
        int size=3+payload.Length;
        int dest;
        if (managedHeap is not null)
        {
            if (end != heapCeiling) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            if (!TryManagedAllocate(size, false, out var handle, entryInput ? nextProgramCounter : null)) return;
            dest = handle.Address;
            registers[2] = TernaryVmInteger.FromInt64(handle.Generation);
        }
        else
        {
            if (!memory.TryReserveLegacy(end, size, out dest))
            {
                if (entryInput) TypedEntryLimit(nextProgramCounter);
                else SetTrap(TernaryVmTrap.MemoryBounds);
                return;
            }
        }
        memory.MonitorWrite(dest, TernaryVmInteger.FromInt64(scalars));
        memory.MonitorWrite(dest+1, TernaryVmInteger.FromInt64(Utf9TEncoding.Id));
        memory.MonitorWrite(dest+2, TernaryVmInteger.FromInt64(units));
        memory.WritePayload(dest + 3, payload);
        registers[0]=TernaryVmInteger.FromInt64(dest);
        registers[3]=TernaryVmInteger.FromInt64(managedHeap is null ? end+size : heapCeiling);
        registers[1]=TernaryVmInteger.FromInt64(0);
        programCounter=nextProgramCounter;
    }

    /// <summary>
    /// Check a complete heap span under the current legacy or managed memory rules.
    /// </summary>
    /// <param name="address">Candidate numeric base word address.</param>
    /// <param name="end">Claimed exclusive heap end; must match the ceiling in managed mode.</param>
    /// <param name="words">Requested nonnegative length including descriptor words.</param>
    /// <returns>True if the span fits above the loaded image and below the heap end, with an exact live base and sufficient extent in managed mode.</returns>
    private bool ValidHeapSpan(long address, long end, long words) =>
        memory.ValidHeapSpan(address, end, words, managedHeap, heapCeiling);

    /// <summary>
    /// Enforce generation and capacity limits, allocate a managed extent and initialize its
    /// payload to zero.
    /// </summary>
    /// <param name="words">Positive payload extent length in legacy guest words, including headers if applicable.</param>
    /// <param name="pinned">Whether to allocate a pinned extent rather than one with a managed owner.</param>
    /// <param name="handle">Receives the new live identity if successful, otherwise default.</param>
    /// <param name="entryNextPc">Optional successor PC for returning typed-input limit status rather than trapping on generation or allocation failure.</param>
    /// <returns>True after allocating and zeroing the payload; false if the monitor's generation cap or space check fails, with appropriate guest state already set.</returns>
    private bool TryManagedAllocate(int words, bool pinned, out HeapHandle handle, int? entryNextPc = null)
    {
        handle = default;
        var heap = managedHeap!;
        if (compactHeapMode && HeapDiagnosticsForGuest(heap).Allocations >= compactGenerationLimit)
        {
            if (entryNextPc is int pc) TypedEntryLimit(pc);
            else SetTrap(TernaryVmTrap.HeapGenerationExhausted);
            return false;
        }
        if (HeapDiagnosticsForGuest(heap).Allocations >= TernaryVmInteger.MaximumForWidth(TernaryVmInteger.WordWidth) ||
            !HeapAllocate(heap, words, out handle, pinned))
        {
            if (entryNextPc is int pc) TypedEntryLimit(pc);
            else SetTrap(TernaryVmTrap.MemoryLimitExceeded);
            return false;
        }
        memory.InitializeWords(handle.Address, words, TernaryVmInteger.FromInt64(0));
        return true;
    }

    // Opt-in managed mode; establish a fixed heap ceiling after reserving the stack.
    // r0/r2 carry address/generation, r3 the exclusive heap ceiling, r1 status.
    /// <summary>
    /// Dispatch paired-reference heap initialization, allocation, retain/release, diagnostics,
    /// validation and stack-slot ownership replacement. Initialize the managed region only
    /// once, before legacy heap writes.
    /// </summary>
    /// <param name="selector">Legacy heap selector 2188 through 2195 or compact-mode initialization selector 2202, using paired address/generation arguments and selector-specific mode or offset registers.</param>
    /// <param name="nextProgramCounter">Sequential successor PC when complete, with status in r1 and any operation-specific outputs; reference and bounds failures trap.</param>
    private void ManagedHeapCall(int selector, int nextProgramCounter)
    {
        long value = TernaryVmInteger.ToInt64(registers[0]);
        if (selector is 2194 or 2202)
        {
            if (managedHeap is not null || memory.LegacyHeapWritten)
            { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
            if (value < memory.ImageEnd || value > memory.StackPointer)
            { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            compactHeapMode = selector == 2202;
            heapCeiling = (int)value;
            if (profile is not null) profile.AllocatorInitCalls++;
            managedHeap = UsePackedAllocator
                ? new PackedTernaryHeapAllocator(memory.ImageEnd, heapCeiling, enableProfiling: profile is not null)
                : new TernaryHeapAllocator(memory.ImageEnd, heapCeiling);
            registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
        }
        else if (managedHeap is not { } heap)
        { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        else if (selector is 2188 or 2191)
        {
            if (value <= 0) { SetTrap(TernaryVmTrap.InvalidAllocationSize); return; }
            if (value > RamWordCount) { SetTrap(TernaryVmTrap.MemoryLimitExceeded); return; }
            if (!TryManagedAllocate((int)value, selector == 2191, out var handle)) return;
            registers[0] = TernaryVmInteger.FromInt64(handle.Address);
            registers[2] = TernaryVmInteger.FromInt64(handle.Generation);
            registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
        }
        else if (selector is 2189 or 2190)
        {
            if (value < memory.ImageEnd || value >= heapCeiling)
            { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            var handle = new HeapHandle((int)value, TernaryVmInteger.ToInt64(registers[2]));
            try
            {
                if (selector == 2189) HeapRetain(heap, handle);
                else
                {
                    int size = HeapSize(heap, handle);
                    if (HeapRelease(heap, handle)) memory.ReclaimWords(handle.Address, size, TernaryVmInteger.FromInt64(0));
                }
            }
            catch (InvalidOperationException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            catch (OverflowException) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
        }
        else if (selector == 2192)
        {
            var d = HeapDiagnosticsForGuest(heap);
            long metric = value switch
            {
                0 => d.CapacityWords, 1 => d.LiveWords, 2 => d.PinnedWords,
                3 => d.FreeWords, 4 => d.LargestFreeBlock, 5 => d.LiveBlocks,
                6 => d.FreeBlocks, 7 => d.PeakLiveWords, 8 => d.Allocations,
                9 => d.Reclamations, 10 => d.ReclaimedWords, 11 => d.FailedAllocations,
                _ => -1
            };
            if (metric < 0) { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
            if (metric > TernaryVmInteger.MaximumForWidth(TernaryVmInteger.WordWidth))
            { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
            registers[0] = TernaryVmInteger.FromInt64(metric);
        }
        else if (selector == 2193) HeapValidate(heap);
        else if (selector == 2195)
        {
            // r4 is a stack-relative pair offset, r0/r2 the incoming handle,
            // r1 = 0 transfer an existing owner, 1 retain a borrowed reference.
            // Null is exactly (0,0). Check both handles before changing ownership.
            long offset = TernaryVmInteger.ToInt64(registers[4]);
            long generation = TernaryVmInteger.ToInt64(registers[2]);
            long mode = TernaryVmInteger.ToInt64(registers[1]);
            if (mode is not (0 or 1)) { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
            if (!memory.TryStackSpan(offset, 2, out int slot))
            { SetTrap(TernaryVmTrap.StackBounds); return; }
            long oldAddress = TernaryVmInteger.ToInt64(memory.MonitorRead(slot));
            long oldGeneration = TernaryVmInteger.ToInt64(memory.MonitorRead(slot + 1));
            if (!ValidHandle(value, generation) || !ValidHandle(oldAddress, oldGeneration))
            { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            // Check the null-handle convention or validate a non-null address and generation
            // combination.
            bool ValidHandle(long address, long gen) => address == 0 ? gen == 0 :
                address >= memory.ImageEnd && address < heapCeiling && gen > 0;
            var incoming = new HeapHandle((int)value, generation);
            var outgoing = new HeapHandle((int)oldAddress, oldGeneration);
            try
            {
                if (value != 0) _ = HeapSize(heap, incoming);
                int oldSize = oldAddress == 0 ? 0 : HeapSize(heap, outgoing);
                if (mode == 1 && value != 0) HeapRetain(heap, incoming);
                if (oldAddress != 0 && HeapRelease(heap, outgoing))
                    memory.ReclaimWords(outgoing.Address, oldSize, TernaryVmInteger.FromInt64(0));
                memory.MonitorWrite(slot, registers[0]); memory.MonitorWrite(slot + 1, registers[2]);
            }
            catch (InvalidOperationException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            catch (OverflowException) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
        }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    // Compact services are opt-in through 2202. Legacy services remain usable
    // in compact mode, but all allocation paths share the bounded counter.
    /// <summary>
    /// Dispatch compact one-word handle lifetime services, paired/compact reference bridges and
    /// owner replacement in a stack slot. Validate live non-null identities before ordinary
    /// ownership changes.
    /// </summary>
    /// <param name="selector">Compact lifetime selector 2196 through 2201 or paired-to-compact bridge 2203. r0 contains size or handle, r2 generation for bridge, r4 stack offset and r1 replacement mode when applicable.</param>
    /// <param name="nextProgramCounter">Sequential successor PC on success; r1 is cleared and result registers follow the selected service. Invalid mode, slot or identity and arithmetic errors trap.</param>
    private void CompactHeapCall(int selector, int nextProgramCounter)
    {
        if (!compactHeapMode || managedHeap is not { } heap)
        { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        var zero = TernaryVmInteger.FromInt64(0);
        try
        {
            if (selector is 2196 or 2200)
            {
                long words = TernaryVmInteger.ToInt64(registers[0]);
                if (words <= 0) { SetTrap(TernaryVmTrap.InvalidAllocationSize); return; }
                if (words > RamWordCount) { SetTrap(TernaryVmTrap.MemoryLimitExceeded); return; }
                if (!TryManagedAllocate((int)words, selector == 2200, out var allocated)) return;
                registers[0] = PackHandle(allocated);
                registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
            }
            else if (selector == 2203)
            {
                // Bridge from the existing raw address/generation ABI.
                long address = TernaryVmInteger.ToInt64(registers[0]);
                if (address < 0 || address >= RamWordCount)
                { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                var handle = new HeapHandle((int)address, TernaryVmInteger.ToInt64(registers[2]));
                var packed = PackHandle(handle);
                if (handle != default) _ = HeapSize(heap, handle);
                registers[0] = packed;
            }
            else
            {
                var incoming = UnpackHandle(registers[0]);
                int incomingSize = incoming == default ? 0 : HeapSize(heap, incoming);
                if (selector == 2199)
                {
                    long mode = TernaryVmInteger.ToInt64(registers[1]);
                    if (mode is not (0 or 1)) { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
                    if (!memory.TryStackSpan(TernaryVmInteger.ToInt64(registers[4]), 1, out int slot))
                    { SetTrap(TernaryVmTrap.StackBounds); return; }
                    var outgoing = UnpackHandle(memory.MonitorRead(slot));
                    int outgoingSize = outgoing == default ? 0 : HeapSize(heap, outgoing);
                    // A transfer of the same identity requires a separate owner.
                    // Reject the provably invalid single-owner case before mutation.
                    if (mode == 0 && incoming != default && incoming == outgoing &&
                        HeapSnapshotForGuest(heap).Any(b => b.Address == incoming.Address &&
                            b.State == HeapBlockState.Managed && b.References == 1))
                    { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                    if (mode == 1 && incoming != default) HeapRetain(heap, incoming);
                    if (outgoing != default && HeapRelease(heap, outgoing))
                        memory.ReclaimWords(outgoing.Address, outgoingSize, zero);
                    memory.MonitorWrite(slot, registers[0]);
                }
                else if (selector == 2197)
                {
                    if (incoming != default) HeapRetain(heap, incoming);
                }
                else if (selector == 2198)
                {
                    if (incoming != default && HeapRelease(heap, incoming))
                        memory.ReclaimWords(incoming.Address, incomingSize, zero);
                }
                else if (selector == 2201)
                {
                    registers[0] = TernaryVmInteger.FromInt64(incoming.Address);
                    registers[2] = TernaryVmInteger.FromInt64(incoming.Generation);
                }
                else { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
            }
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        catch (ArgumentException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        catch (InvalidOperationException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        catch (OverflowException) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
        registers[1] = zero;
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Validate and decode an entire UTF-9T heap string before writing host output.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC after printing one decoded text line from r0 descriptor and r3 heap end; invalid geometry, encoding or I/O faults trap.</param>
    private void WriteUtf9T(int nextProgramCounter)
    {
        long address = TernaryVmInteger.ToInt64(registers[0]);
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!ValidHeapSpan(address, end, 3))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        int start = (int)address;
        long scalars = TernaryVmInteger.ToInt64(memory.MonitorRead(start));
        long encoding = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 1));
        long units = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 2));
        if (encoding != Utf9TEncoding.Id || scalars < 0 || units < 0 || scalars > units || units > 2 * scalars)
        { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        long words = (units + 2) / 3;
        if (words > end - address - 3 || !ValidHeapSpan(address, end, 3 + words))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        var payload = new long[(int)words];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = TernaryVmInteger.ToInt64(memory.MonitorRead(start + 3 + i));
        string decoded;
        try
        {
            var packed = new PackedTernaryText((int)encoding, (int)scalars, (int)units, payload);
            decoded = Utf9TEncoding.Instance.Decode(packed);
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        WriteLine(decoded, nextProgramCounter);
    }

    /// <summary>
    /// Print a canonical Boolean register value or trap on an invalid encoding.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC on successful print of r0 as true or false; any other Boolean encoding traps, and success clears r1.</param>
    private void WriteBoolean(int nextProgramCounter)
    {
        long value = TernaryVmInteger.ToInt64(registers[0]);
        if (value is not (0 or 1)) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        WriteLine(value == 1 ? "true" : "false", nextProgramCounter);
    }

    // r0 = descriptor address, r2 = expected element tag, r3 = exclusive heap end.
    // Validate the complete span and all cells before emitting any text.
    /// <summary>
    /// Format a raw primitive buffer descriptor as one bracketed line, validating its complete
    /// span, type and every element before writing output.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC on successful output; r0 supplies descriptor base, r2 expected type and r3 heap end, with r1 cleared on success. Invalid element encodings and I/O failures trap.</param>
    private void WriteBuffer(int nextProgramCounter)
    {
        long address = TernaryVmInteger.ToInt64(registers[0]);
        long tag = TernaryVmInteger.ToInt64(registers[2]);
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!ValidHeapSpan(address, end, 2))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        int start = (int)address;
        long length = TernaryVmInteger.ToInt64(memory.MonitorRead(start));
        if (length < 0 || length > end - address - 2 || !ValidHeapSpan(address, end, 2 + length))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        if (TernaryVmInteger.ToInt64(memory.MonitorRead(start + 1)) != tag ||
            !(tag is 1 or 2 or TernaryVmTypedEntry.CharTag || IsFloatTag(tag) || tag is >= 101 and <= 127))
        { SetTrap(TernaryVmTrap.BufferTypeMismatch); return; }
        var text = new StringBuilder("[");
        try
        {
            for (int i = 0; i < length; i++)
            {
                if (i != 0) text.Append(", ");
                var word = memory.MonitorRead(start + 2 + i);
                if (IsFloatTag(tag)) { text.Append(TernaryVmFloatCodec.FormatText(word, false, TernaryVmFloatCodec.IdForTag(tag))); continue; }
                long value = TernaryVmInteger.ToInt64(word);
                if (tag == TernaryVmTypedEntry.CharTag)
                {
                    if (!ValidScalar(value)) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
                    text.Append(QuoteText(char.ConvertFromUtf32((int)value), true));
                }
                else if (tag == 1)
                {
                    if (value is not (0 or 1)) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
                    text.Append(value == 1 ? "true" : "false");
                }
                else
                {
                    long max = TernaryVmInteger.MaximumForWidth(tag == 2 ? 1 : (int)tag - 100);
                    if (value < -max || value > max) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
                    text.Append(value.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
        catch (TernaryVmDecodeException exception) { SetTrap(exception.Trap); return; }
        text.Append(']');
        WriteLine(text.ToString(), nextProgramCounter);
    }

    /// <summary>
    /// Write one line to the configured host output and update the guest service status and
    /// PC.
    /// </summary>
    /// <param name="value">Complete host text to write with the stream's line terminator.</param>
    /// <param name="nextProgramCounter">Sequential successor PC committed with r1 zero after output returns; I/O or disposed-stream failure traps.</param>
    private void WriteLine(string value, int nextProgramCounter)
    {
        try { output.WriteLine(value); }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        { SetTrap(TernaryVmTrap.MonitorIoError); return; }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Decode and print the selected scalar float format, reporting invalid encodings.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC after printing the float in r0 and clearing status; encoding and I/O faults trap.</param>
    /// <param name="formatId">Float codec format ID, zero for precision or one for range.</param>
    private void WriteFloat(int nextProgramCounter, int formatId = 0)
    {
        try { output.WriteLine(TernaryVmFloatCodec.FormatText(registers[0], false, formatId)); }
        catch (TernaryVmDecodeException exception) { SetTrap(exception.Trap); return; }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        { SetTrap(TernaryVmTrap.MonitorIoError); return; }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Render the signed integer result register in decimal and write one output line.
    /// </summary>
    /// <param name="nextProgramCounter">Sequential successor PC after writing r0 as a signed invariant-culture decimal line and clearing r1; I/O failure traps.</param>
    private void WriteInteger(int nextProgramCounter)
    {
        try
        {
            output.WriteLine(TernaryVmInteger.ToInt64(registers[0]).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            SetTrap(TernaryVmTrap.MonitorIoError);
            return;
        }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    /// <summary>
    /// Compute the PC-relative target and reject a target outside the loaded image.
    /// </summary>
    /// <param name="offset">Signed displacement in words from the instruction following the current PC.</param>
    /// <param name="target">Receives the valid code word address or zero when rejected.</param>
    /// <returns>True if the calculated target is inside code; false sets InvalidProgramCounter.</returns>
    private bool TryGetBranchTarget(long offset, out int target)
    {
        long calculated = checked((long)programCounter + 1 + offset);
        if (!memory.IsCode(calculated))
        {
            target = 0;
            SetTrap(TernaryVmTrap.InvalidProgramCounter);
            return false;
        }
        target = (int)calculated;
        return true;
    }

    /// <summary>
    /// Record the architectural trap and transition execution to the trapped state.
    /// </summary>
    /// <param name="value">Architectural fault to record; the current PC is not advanced by this helper.</param>
    private void SetTrap(TernaryVmTrap value)
    {
        trap = value;
        state = TernaryVmState.Trapped;
    }

    /// <summary>
    /// Check whether a machine state prevents further instruction execution.
    /// </summary>
    /// <param name="value">Candidate VM state.</param>
    /// <returns>True for Halted, Exited or Trapped; false for Ready or Running.</returns>
    private static bool IsTerminal(TernaryVmState value) =>
        value is TernaryVmState.Halted or TernaryVmState.Exited or TernaryVmState.Trapped;

    /// <summary>
    /// Translate an integer ALU trap into the corresponding architectural VM trap.
    /// </summary>
    /// <param name="value">Integer ALU fault kind, overflow or division by zero.</param>
    /// <returns>Corresponding architectural VM trap.</returns>
    /// <exception cref="ArgumentOutOfRangeException">ALU trap kind is not supported by the integer dispatch.</exception>
    private static TernaryVmTrap MapTrap(AluTrap value) => value switch
    {
        AluTrap.Overflow => TernaryVmTrap.ArithmeticOverflow,
        AluTrap.DivideByZero => TernaryVmTrap.DivideByZero,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    /// <summary>
    /// Combine integer ALU work measurements into the cumulative machine metrics.
    /// </summary>
    /// <param name="left">Previously accumulated integer ALU logical-work counters.</param>
    /// <param name="right">Additional operation's logical-work counters.</param>
    /// <returns>Componentwise checked sum of the six counters.</returns>
    /// <exception cref="OverflowException">A cumulative counter cannot be represented as Int64.</exception>
    private static AluMetrics AddMetrics(AluMetrics left, AluMetrics right) => new(
        checked(left.FullAdderSteps + right.FullAdderSteps),
        checked(left.SingleTritProducts + right.SingleTritProducts),
        checked(left.ComparisonDigitChecks + right.ComparisonDigitChecks),
        checked(left.SignDigitChecks + right.SignDigitChecks),
        checked(left.DigitwiseNegations + right.DigitwiseNegations),
        checked(left.DivisionSubtractions + right.DivisionSubtractions));
}
