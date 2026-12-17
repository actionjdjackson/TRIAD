using System.Globalization;
using Triad.Text;
using System.Text;

namespace Triad.TernaryVm;

public sealed class TernaryVmMachine
{
    public const int RegisterCount = 9;
    public const int RamWordCount = 4096;

    private readonly TritNumber[] registers = new TritNumber[RegisterCount];
    private readonly TritNumber[] memory = new TritNumber[RamWordCount];
    private readonly TextReader input;
    private readonly TextWriter output;
    private readonly int imageEnd;
    private ITernaryHeapAllocator? managedHeap;
    private int heapCeiling;
    private bool legacyHeapWritten;
    private bool compactHeapMode;
    // Allocation identity, not a guess based on the first words of a text
    // object. Only compound string buffers have nested owners.
    private readonly HashSet<HeapHandle> stringBuffers = new();
    private readonly long compactGenerationLimit;

    public bool UsePackedAllocator { get; }
    public int? ReservedMetadataWords => (managedHeap as PackedTernaryHeapAllocator)?.ReservedMetadataWords;
    public int? ActiveMetadataWords => (managedHeap as PackedTernaryHeapAllocator)?.ActiveMetadataWords;
    public PackedHeapAluProfile? MetadataAluProfile => (managedHeap as PackedTernaryHeapAllocator)?.AluProfile;
    public PackedHeapAlgorithmProfile? MetadataAlgorithmProfile => (managedHeap as PackedTernaryHeapAllocator)?.AlgorithmProfile;
    public PackedHeapMemoryProfile? MetadataProfile => (managedHeap as PackedTernaryHeapAllocator)?.MemoryProfile;
    public HeapDiagnostics? ManagedHeapDiagnostics => managedHeap is PackedTernaryHeapAllocator packed
        ? packed.Inspect(packed.Diagnostics) : managedHeap?.Diagnostics();
    public IReadOnlyList<HeapBlockSnapshot> ManagedHeapBlocks => managedHeap is PackedTernaryHeapAllocator packed
        ? packed.Inspect(packed.Snapshot) : managedHeap?.Snapshot() ?? Array.Empty<HeapBlockSnapshot>();
    private readonly TernaryVmProfileCounters? profile;
    private readonly Action? countTextRead;
    public TernaryVmProfile? Profile => profile?.Snapshot(machineSteps);
    public int ImageVersion { get; }
    private int programCounter;
    private int stackPointer = RamWordCount;
    private long machineSteps;
    private long? exitCode;
    private TernaryVmTrap? trap;
    private TernaryVmState state = TernaryVmState.Ready;
    private AluMetrics aluMetrics;
    private TernaryFloatAluMetrics floatMetrics;

    public TernaryVmMachine(TernaryVmImage image, TextReader? input = null, TextWriter? output = null,
        long compactGenerationLimit = CompactHeapReference.MaximumGeneration, bool enableProfiling = false, bool usePackedAllocator = false)
    {
        if (compactGenerationLimit < 1 || compactGenerationLimit > CompactHeapReference.MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(compactGenerationLimit));
        this.compactGenerationLimit = compactGenerationLimit;
        UsePackedAllocator = usePackedAllocator;
        profile = enableProfiling ? new TernaryVmProfileCounters() : null;
        if (profile is { } counters) countTextRead = () => counters.MonitorReadWords++;
        ArgumentNullException.ThrowIfNull(image);
        this.input = input ?? Console.In;
        this.output = output ?? Console.Out;
        imageEnd = image.Words.Count;
        ImageVersion = image.Version;
        programCounter = image.EntryPoint;

        TritNumber zero = TritNumber.Parse(new string('0', TernaryVmInteger.WordWidth));
        Array.Fill(registers, zero);
        Array.Fill(memory, zero);
        for (int i = 0; i < image.Words.Count; i++)
            memory[i] = image.Words[i];
    }

    public TernaryVmSnapshot Snapshot(bool includeMemory = false)
    {
        var registerSnapshot = Array.AsReadOnly((TritNumber[])registers.Clone());
        IReadOnlyList<TritNumber> memorySnapshot = includeMemory
            ? Array.AsReadOnly((TritNumber[])memory.Clone())
            : Array.Empty<TritNumber>();
        return new TernaryVmSnapshot(
            state,
            programCounter,
            stackPointer,
            machineSteps,
            trap,
            exitCode,
            registerSnapshot,
            memorySnapshot) { ImageVersion = ImageVersion };
    }

    public TernaryVmSnapshot Step()
    {
        if (IsTerminal(state))
            return Snapshot();

        state = TernaryVmState.Running;
        machineSteps = checked(machineSteps + 1);
        if (programCounter < 0 || programCounter >= imageEnd)
        {
            if (profile is not null) profile.FetchFaults++;
            SetTrap(TernaryVmTrap.InvalidProgramCounter);
            return Snapshot();
        }

        TernaryVmInstruction instruction;
        try
        {
            if (profile is not null) profile.FetchWords++;
            instruction = TernaryVmInstructionCodec.Decode(memory[programCounter], ImageVersion);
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

    private void ExecuteFloat(TernaryVmInstruction instruction)
    {
        // Capture and validate inputs before any destination update (including aliases).
        TritNumber result;
        try
        {
            var function = instruction.FloatFunction;
            int formatId = instruction.FloatFormatId;
            if (function == TernaryVmFloatFunction.FromInteger)
            {
                var converted = BalancedTernaryFloatAlu.FromInteger(registers[instruction.SourceA],
                    TernaryVmFloatCodec.GetFormat(formatId), (TernaryFloatTieMode)instruction.Mode);
                AddFloatMetrics(converted.Metrics);
                result = TernaryVmFloatCodec.Encode(converted.Value, formatId);
            }
            else
            {
                var left = TernaryVmFloatCodec.Decode(registers[instruction.SourceA],
                    function == TernaryVmFloatFunction.ConvertFormat ? 1 - formatId : formatId);
                if (function == TernaryVmFloatFunction.Check) { programCounter++; return; }
                if (function is TernaryVmFloatFunction.Add or TernaryVmFloatFunction.Subtract or
                    TernaryVmFloatFunction.Multiply or TernaryVmFloatFunction.Divide or TernaryVmFloatFunction.Compare)
                {
                    var right = TernaryVmFloatCodec.Decode(registers[instruction.SourceB], formatId);
                    if (function == TernaryVmFloatFunction.Compare)
                    {
                        var comparison = BalancedTernaryFloatAlu.Compare(left, right);
                        AddFloatMetrics(comparison.Metrics);
                        int? c = comparison.Comparison;
                        bool yes = instruction.Mode switch
                        {
                            0 => c == 0, 1 => c != 0, 2 => c < 0, 3 => c <= 0,
                            4 => c > 0, 5 => c >= 0, 6 => c.HasValue, 7 => !c.HasValue,
                            _ => throw new InvalidOperationException()
                        };
                        result = TernaryVmInteger.FromInt64(yes ? 1 : 0);
                    }
                    else
                    {
                        var outcome = BalancedTernaryFloatAlu.Run(
                            (TernaryFloatAluOperation)((int)function - 1), left, right,
                            (TernaryFloatTieMode)instruction.Mode);
                        AddFloatMetrics(outcome.Metrics);
                        result = TernaryVmFloatCodec.Encode(outcome.Value, formatId);
                    }
                }
                else if (function == TernaryVmFloatFunction.Negate)
                {
                    var outcome = BalancedTernaryFloatAlu.Negate(left);
                    AddFloatMetrics(outcome.Metrics);
                    result = TernaryVmFloatCodec.Encode(outcome.Value, formatId);
                }
                else if (function == TernaryVmFloatFunction.ConvertFormat)
                {
                    var outcome = BalancedTernaryFloatAlu.ConvertFormat(left, TernaryVmFloatCodec.GetFormat(formatId), (TernaryFloatTieMode)instruction.Mode);
                    AddFloatMetrics(outcome.Metrics);
                    result = TernaryVmFloatCodec.Encode(outcome.Value, formatId);
                }
                else if (function == TernaryVmFloatFunction.ToInteger)
                {
                    if (left.Kind != TernaryFloatAluKind.Finite)
                    { SetTrap(TernaryVmTrap.InvalidFloatConversion); return; }
                    var converted = BalancedTernaryFloatAlu.ToInteger(left, 27);
                    AddFloatMetrics(converted.Metrics);
                    if (converted.Value is null) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
                    result = converted.Value;
                }
                else if (function == TernaryVmFloatFunction.Classify)
                {
                    bool normal = false;
                    if (left.Kind == TernaryFloatAluKind.Finite && !left.IsZero)
                    {
                        var magnitude = left.Sign < 0 ? BalancedTernaryFloatAlu.Negate(left) :
                            new TernaryFloatAluOutcome(left, default);
                        AddFloatMetrics(magnitude.Metrics);
                        var minimum = TernaryFloatValue.Finite(left.Format, left.Format.MinimumNormalSignificand, left.Exponent);
                        var compared = BalancedTernaryFloatAlu.Compare(magnitude.Value, minimum);
                        AddFloatMetrics(compared.Metrics);
                        normal = compared.Comparison >= 0;
                    }
                    bool yes = instruction.Mode switch
                    {
                        0 => left.Kind == TernaryFloatAluKind.NaN,
                        1 => left.Kind is TernaryFloatAluKind.PositiveInfinity or TernaryFloatAluKind.NegativeInfinity,
                        2 => left.Kind == TernaryFloatAluKind.Finite,
                        3 => left.IsZero, 4 => normal,
                        5 => left.Kind == TernaryFloatAluKind.Finite && !left.IsZero && !normal,
                        _ => throw new InvalidOperationException()
                    };
                    result = TernaryVmInteger.FromInt64(yes ? 1 : 0);
                }
                else throw new InvalidOperationException("Unvalidated float instruction.");
            }
        }
        catch (TernaryVmDecodeException exception) { SetTrap(exception.Trap); return; }
        registers[instruction.Destination] = result;
        programCounter++;
    }

    private void AddFloatMetrics(TernaryFloatAluMetrics m) => floatMetrics = new(
        checked(floatMetrics.FullAdderSteps + m.FullAdderSteps),
        checked(floatMetrics.TritProducts + m.TritProducts),
        checked(floatMetrics.CompareDigitChecks + m.CompareDigitChecks),
        checked(floatMetrics.DigitwiseNegations + m.DigitwiseNegations),
        checked(floatMetrics.DivisionSubtractions + m.DivisionSubtractions),
        checked(floatMetrics.TritShiftPositions + m.TritShiftPositions),
        checked(floatMetrics.ExponentOperations + m.ExponentOperations));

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

    private void Branch(long offset)
    {
        if (profile is not null) profile.BranchTaken++;
        if (TryGetBranchTarget(offset, out int target))
            programCounter = target;
    }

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

    private void Load(int destination, int baseRegister, long offset, int nextProgramCounter)
    {
        if (!TryGetAddress(baseRegister, offset, out int address))
        {
            SetTrap(TernaryVmTrap.MemoryBounds);
            return;
        }
        registers[destination] = memory[address];
        if (profile is not null) profile.GuestReadWords++;
        programCounter = nextProgramCounter;
    }

    private void Store(int source, int baseRegister, long offset, int nextProgramCounter)
    {
        if (!TryGetAddress(baseRegister, offset, out int address))
        {
            SetTrap(TernaryVmTrap.MemoryBounds);
            return;
        }
        if (managedHeap is not null && address < imageEnd)
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        if (managedHeap is null && address >= imageEnd && address < stackPointer)
            legacyHeapWritten = true;
        memory[address] = registers[source];
        if (profile is not null) profile.GuestWriteWords++;
        programCounter = nextProgramCounter;
    }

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

    private void AdjustStack(long adjustment, int nextProgramCounter)
    {
        long adjusted = stackPointer + adjustment;
        if (adjusted < (managedHeap is null ? imageEnd : heapCeiling) || adjusted > RamWordCount)
        {
            SetTrap(TernaryVmTrap.StackBounds);
            return;
        }
        stackPointer = (int)adjusted;
        programCounter = nextProgramCounter;
    }

    private void LoadStack(int destination, long offset, int nextProgramCounter)
    {
        if (!TryGetStackAddress(offset, out int address))
        {
            SetTrap(TernaryVmTrap.StackBounds);
            return;
        }
        registers[destination] = memory[address];
        if (profile is not null) profile.StackReadWords++;
        programCounter = nextProgramCounter;
    }

    private void StoreStack(int source, long offset, int nextProgramCounter)
    {
        if (!TryGetStackAddress(offset, out int address))
        {
            SetTrap(TernaryVmTrap.StackBounds);
            return;
        }
        memory[address] = registers[source];
        if (profile is not null) profile.StackWriteWords++;
        programCounter = nextProgramCounter;
    }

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
    private TritNumber MonitorRead(int address)
    {
        var word = memory[address];
        if (profile is not null) profile.MonitorReadWords++;
        return word;
    }

    private void MonitorWrite(int address, TritNumber word)
    {
        memory[address] = word;
        if (profile is not null) profile.MonitorWriteWords++;
    }

    private void InitializeWords(int address, int words, TritNumber value)
    {
        Array.Fill(memory, value, address, words);
        if (profile is not null)
        {
            profile.MonitorWriteWords += words;
            profile.InitializationWords += words;
        }
    }

    private void ReclaimWords(int address, int words, TritNumber zero)
    {
        Array.Fill(memory, zero, address, words);
        if (profile is not null)
        {
            profile.MonitorWriteWords += words;
            profile.ReclamationWords += words;
        }
    }

    private bool HeapAllocate(ITernaryHeapAllocator heap, int words, out HeapHandle handle, bool pinned)
    {
        if (profile is not null) profile.AllocatorAllocateCalls++;
        return heap.TryAllocate(words, out handle, pinned);
    }

    private int HeapSize(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        if (profile is not null) profile.AllocatorSizeCalls++;
        return heap.GetSize(handle);
    }

    private void HeapRetain(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        if (profile is not null) profile.AllocatorRetainCalls++;
        heap.Retain(handle);
    }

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

    private HeapDiagnostics HeapDiagnosticsForGuest(ITernaryHeapAllocator heap)
    {
        if (profile is not null) profile.AllocatorDiagnosticsCalls++;
        return heap.Diagnostics();
    }

    private IReadOnlyList<HeapBlockSnapshot> HeapSnapshotForGuest(ITernaryHeapAllocator heap)
    {
        if (profile is not null) profile.AllocatorSnapshotCalls++;
        return heap.Snapshot();
    }

    private void HeapValidate(ITernaryHeapAllocator heap)
    {
        if (profile is not null) profile.AllocatorValidateCalls++;
        heap.ValidateInvariants();
    }

    private void TraverseUtf9T(bool indexing, int nextProgramCounter)
    {
        long address = TernaryVmInteger.ToInt64(registers[0]);
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!ValidHeapSpan(address, end, 3))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        int start = (int)address;
        long scalars = TernaryVmInteger.ToInt64(MonitorRead(start));
        long encoding = TernaryVmInteger.ToInt64(MonitorRead(start + 1));
        long units = TernaryVmInteger.ToInt64(MonitorRead(start + 2));
        if (encoding != Utf9TEncoding.Id || scalars < 0 || units < 0 || scalars > units || units > 2 * scalars)
        { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        long words = (units + 2) / 3;
        if (words > end - address - 3 || !ValidHeapSpan(address, end, 3 + words))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        var payload = memory.AsSpan(start + 3, (int)words);
        int value;
        try
        {
            if (indexing)
            {
                long index = TernaryVmInteger.ToInt64(registers[2]);
                // An out-of-word-range host index must not narrow silently.
                if (index < int.MinValue || index > int.MaxValue)
                {
                    Utf9TTritTraversal.ValidateAndCount(payload, (int)scalars, (int)units, countTextRead);
                    SetTrap(TernaryVmTrap.IndexOutOfBounds); return;
                }
                value = Utf9TTritTraversal.GetScalar(payload, (int)scalars, (int)units, (int)index, countTextRead);
            }
            else value = Utf9TTritTraversal.ValidateAndCount(payload, (int)scalars, (int)units, countTextRead);
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        catch (ArgumentOutOfRangeException) { SetTrap(TernaryVmTrap.IndexOutOfBounds); return; }
        registers[0] = TernaryVmInteger.FromInt64(value);
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    private bool TryTextSpan(long address, long end, out int start, out int scalars, out int units, out int words)
    {
        start = scalars = units = words = 0;
        if (!ValidHeapSpan(address, end, 3))
        { SetTrap(TernaryVmTrap.MemoryBounds); return false; }
        start = (int)address;
        long s = TernaryVmInteger.ToInt64(MonitorRead(start));
        long encoding = TernaryVmInteger.ToInt64(MonitorRead(start + 1));
        long u = TernaryVmInteger.ToInt64(MonitorRead(start + 2));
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
    private void BinaryUtf9T(bool concatenate, int nextProgramCounter)
    {
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!TryTextSpan(TernaryVmInteger.ToInt64(registers[0]), end, out int a, out int ac, out int au, out int aw) ||
            !TryTextSpan(TernaryVmInteger.ToInt64(registers[2]), end, out int b, out int bc, out int bu, out int bw)) return;
        var left = memory.AsSpan(a + 3, aw);
        var right = memory.AsSpan(b + 3, bw);
        try
        {
            if (!concatenate)
            {
                int comparison = Utf9TTritTraversal.Compare(left, ac, au, right, bc, bu, countTextRead);
                registers[0] = TernaryVmInteger.FromInt64(comparison);
            }
            else
            {
                // Validate even when allocation would fail. No RAM mutation until
                // both inputs and the complete destination span have been checked.
                Utf9TTritTraversal.ValidateAndCount(left, ac, au, countTextRead);
                Utf9TTritTraversal.ValidateAndCount(right, bc, bu, countTextRead);
                int totalUnits = au + bu;
                int size = 3 + (totalUnits + 2) / 3;
                if (managedHeap is null && size > stackPointer - end)
                { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                var packed = Utf9TTritTraversal.Concat(left, ac, au, right, bc, bu, countTextRead);
                AllocateText(end, ac + bc, totalUnits, packed, nextProgramCounter);
                return;
            }
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    private TritNumber PackHandle(HeapHandle handle)
    {
        if (profile is not null) profile.HandlePacks++;
        var packed = CompactHeapReference.PackFields(handle);
        if (profile is not null) profile.HandlePackTrits += CompactHeapReference.WordTrits;
        return packed;
    }

    private HeapHandle UnpackHandle(TritNumber word)
    {
        if (profile is not null) profile.HandleUnpacks++;
        var handle = CompactHeapReference.UnpackFields(word);
        if (profile is not null) profile.HandleUnpackTrits += CompactHeapReference.WordTrits;
        return handle;
    }

    // Extended selector = family * 729 + operation (unsigned six-trit operation).
    // Family 1: slice=1, display format=2, exact format=3.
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
            if (end < imageEnd || end > stackPointer || (managedHeap is not null && end != heapCeiling))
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
                if (end < imageEnd || end > stackPointer || (managedHeap is not null && end != heapCeiling))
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

    private void ExtendedTextCall(long selector, int nextProgramCounter)
    {
        if(selector is not (730 or 731 or 732)) { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
        long end=TernaryVmInteger.ToInt64(registers[3]);
        if(end<imageEnd||end>stackPointer||(managedHeap is not null && end!=heapCeiling)) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        try
        {
            if(selector==730)
            {
                if(!TryTextSpan(TernaryVmInteger.ToInt64(registers[0]),end,out int address,out int scalars,out int units,out int words))return;
                long start=TernaryVmInteger.ToInt64(registers[2]),count=TernaryVmInteger.ToInt64(registers[4]);
                var packed=Utf9TTritTraversal.Slice(memory.AsSpan(address+3,words),scalars,units,start,count,out int resultUnits,countTextRead);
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
    private void CompactTextCall(int selector, int nextProgramCounter)
    {
        if (!compactHeapMode || managedHeap is not { } heap)
        { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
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
    private bool IsFloatTag(long tag) => tag == TernaryVmFloatCodec.PrecisionTag || ImageVersion >= 4 && tag == TernaryVmFloatCodec.RangeTag;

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
                long count = TernaryVmInteger.ToInt64(MonitorRead(start));
                if (count < 0 || count != size - 2)
                { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                if (TernaryVmInteger.ToInt64(MonitorRead(start + 1)) != tag)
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
            MonitorWrite(result.Address, TernaryVmInteger.FromInt64(length));
            MonitorWrite(result.Address + 1, TernaryVmInteger.FromInt64(tag));
            if (selector == 1460)
            {
                Array.Copy(memory, start + 2, memory, result.Address + 2, length);
                if (profile is not null)
                {
                    profile.MonitorReadWords += length;
                    profile.MonitorWriteWords += length;
                    profile.CopyPayloadWords += length;
                }
            }
            else if (IsFloatTag(tag))
                InitializeWords(result.Address + 2, length, initial);
            registers[0] = PackHandle(result);
        }
        else if (selector == 1461) registers[0] = TernaryVmInteger.FromInt64(length);
        else if (selector is 1462 or 1463)
        {
            long index = TernaryVmInteger.ToInt64(registers[4]);
            if (index < 0 || index >= length)
            { SetTrap(TernaryVmTrap.IndexOutOfBounds); return; }
            int cell = start + 2 + (int)index;
            if (selector == 1462) registers[0] = MonitorRead(cell);
            else
            {
                if (tag == TernaryVmTypedEntry.CharTag && !ValidScalar(TernaryVmInteger.ToInt64(registers[1])))
                { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
                MonitorWrite(cell, registers[1]);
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
    private int StringBufferLength(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        if (!stringBuffers.Contains(handle)) throw new ArgumentException("Not a live string buffer.");
        int size = HeapSize(heap, handle);
        if (size < 2 || TernaryVmInteger.ToInt64(MonitorRead(handle.Address)) != size - 2 ||
            TernaryVmInteger.ToInt64(MonitorRead(handle.Address + 1)) != TernaryVmTypedEntry.StringTag)
            throw new ArgumentException("Invalid string buffer descriptor.");
        return size - 2;
    }

    private HeapHandle StringChild(ITernaryHeapAllocator heap, TritNumber word)
    {
        var handle = UnpackHandle(word);
        if (handle == default || stringBuffers.Contains(handle)) throw new ArgumentException("Invalid string element handle.");
        int size = HeapSize(heap, handle);
        if (size < 3 || TernaryVmInteger.ToInt64(MonitorRead(handle.Address + 1)) != Utf9TEncoding.Id)
            throw new ArgumentException("Invalid string element descriptor.");
        long units = TernaryVmInteger.ToInt64(MonitorRead(handle.Address + 2));
        long scalars = TernaryVmInteger.ToInt64(MonitorRead(handle.Address));
        if (scalars < 0 || units < scalars || units > 2 * scalars || units > 3L * (size - 3) || (units + 2) / 3 != size - 3)
            throw new ArgumentException("Invalid string element bounds.");
        return handle;
    }

    private HeapHandle[] StringBufferChildren(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        int length = StringBufferLength(heap, handle);
        var result = new HeapHandle[length];
        for (int i = 0; i < length; i++) result[i] = StringChild(heap, MonitorRead(handle.Address + 2 + i));
        return result;
    }

    private string DecodeArrayString(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        int size = HeapSize(heap, handle);
        int start = handle.Address;
        int scalars = checked((int)TernaryVmInteger.ToInt64(MonitorRead(start)));
        int units = checked((int)TernaryVmInteger.ToInt64(MonitorRead(start + 2)));
        var payload = new long[size - 3];
        for (int i = 0; i < payload.Length; i++) payload[i] = TernaryVmInteger.ToInt64(MonitorRead(start + 3 + i));
        return Utf9TEncoding.Instance.Decode(new PackedTernaryText(Utf9TEncoding.Id, scalars, units, payload));
    }

    private void DropOwnedHandle(ITernaryHeapAllocator heap, HeapHandle handle)
    {
        int size = HeapSize(heap, handle);
        if (HeapRelease(heap, handle)) ReclaimWords(handle.Address, size, TernaryVmInteger.FromInt64(0));
    }

    private bool TryNewStringObject(PackedTernaryText text, int? entryNextPc, out HeapHandle handle)
    {
        if (!TryManagedAllocate(3 + text.Words.Length, false, out handle, entryNextPc)) return false;
        MonitorWrite(handle.Address, TernaryVmInteger.FromInt64(text.ScalarCount));
        MonitorWrite(handle.Address + 1, TernaryVmInteger.FromInt64(Utf9TEncoding.Id));
        MonitorWrite(handle.Address + 2, TernaryVmInteger.FromInt64(text.CodeUnitCount));
        for (int i = 0; i < text.Words.Length; i++)
            MonitorWrite(handle.Address + 3 + i, TernaryVmInteger.FromInt64(text.Words[i]));
        return true;
    }

    // Build a complete object before exposing it. In particular, exhaustion
    // halfway through string input must not leave any orphaned children.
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
            MonitorWrite(buffer.Address, TernaryVmInteger.FromInt64(length));
            MonitorWrite(buffer.Address + 1, TernaryVmInteger.FromInt64(TernaryVmTypedEntry.StringTag));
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
                MonitorWrite(buffer.Address + 2 + i, PackHandle(child));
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

    private void AllocateEntryStrings(PackedTernaryText[] strings, int nextProgramCounter)
    {
        if (!TryNewStringBuffer(strings.Length, strings, null, nextProgramCounter, out var parent)) return;
        registers[0] = TernaryVmInteger.FromInt64(parent.Address);
        registers[2] = TernaryVmInteger.FromInt64(parent.Generation);
        registers[3] = TernaryVmInteger.FromInt64(heapCeiling);
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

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
                    var oldWord = MonitorRead(cell);
                    var old = StringChild(heap, oldWord);
                    if (selector == 1462) registers[0] = oldWord; // borrowed; compiler retains before dropping the buffer
                    else
                    {
                        var incoming = StringChild(heap, registers[1]);
                        // Retain first, including when both identities are equal.
                        HeapRetain(heap, incoming);
                        MonitorWrite(cell, registers[1]);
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

    private static bool ValidScalar(long value) => value >= 0 && value <= 0x10FFFF && Rune.IsValid((int)value);

    // Same literal spelling as TIR's TextLiterals.Quote, without taking a
    // dependency from VM.Core on TIR.Core.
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

    private void TypedEntryLimit(int nextProgramCounter)
    {
        registers[1] = TernaryVmInteger.FromInt64(3);
        programCounter = nextProgramCounter;
    }

    // Same [length, element tag, payload...] layout used by guest-created
    // buffers. Validate every element before entering this allocation path.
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
            if (size > stackPointer - end) { TypedEntryLimit(nextProgramCounter); return; }
            dest = (int)end;
            legacyHeapWritten = true;
        }
        MonitorWrite(dest, TernaryVmInteger.FromInt64(words.Length));
        MonitorWrite(dest + 1, TernaryVmInteger.FromInt64(elementTag));
        words.AsSpan().CopyTo(memory.AsSpan(dest + 2));
        if (profile is not null) profile.MonitorWriteWords += words.Length;
        registers[0] = TernaryVmInteger.FromInt64(dest);
        registers[3] = TernaryVmInteger.FromInt64(managedHeap is null ? end + size : heapCeiling);
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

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
            if(size>stackPointer-end)
            {
                if (entryInput) TypedEntryLimit(nextProgramCounter);
                else SetTrap(TernaryVmTrap.MemoryBounds);
                return;
            }
            dest=(int)end;
            legacyHeapWritten = true;
        }
        MonitorWrite(dest, TernaryVmInteger.FromInt64(scalars));
        MonitorWrite(dest+1, TernaryVmInteger.FromInt64(Utf9TEncoding.Id));
        MonitorWrite(dest+2, TernaryVmInteger.FromInt64(units));
        payload.AsSpan().CopyTo(memory.AsSpan(dest+3));
        if (profile is not null) profile.MonitorWriteWords += payload.Length;
        registers[0]=TernaryVmInteger.FromInt64(dest);
        registers[3]=TernaryVmInteger.FromInt64(managedHeap is null ? end+size : heapCeiling);
        registers[1]=TernaryVmInteger.FromInt64(0);
        programCounter=nextProgramCounter;
    }

    private bool ValidHeapSpan(long address, long end, long words)
    {
        if (end < imageEnd || end > stackPointer || address < imageEnd || words < 0 || address > end - words)
            return false;
        if (managedHeap is null) return true;
        return end == heapCeiling && managedHeap.ContainsLiveSpan(address, words);
    }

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
        InitializeWords(handle.Address, words, TernaryVmInteger.FromInt64(0));
        return true;
    }

    // Opt-in managed mode; establish a fixed heap ceiling after reserving the stack.
    // r0/r2 carry address/generation, r3 the exclusive heap ceiling, r1 status.
    private void ManagedHeapCall(int selector, int nextProgramCounter)
    {
        long value = TernaryVmInteger.ToInt64(registers[0]);
        if (selector is 2194 or 2202)
        {
            if (managedHeap is not null || legacyHeapWritten)
            { SetTrap(TernaryVmTrap.InvalidSystemCall); return; }
            if (value < imageEnd || value > stackPointer)
            { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            compactHeapMode = selector == 2202;
            heapCeiling = (int)value;
            if (profile is not null) profile.AllocatorInitCalls++;
            managedHeap = UsePackedAllocator
                ? new PackedTernaryHeapAllocator(imageEnd, heapCeiling, enableProfiling: profile is not null)
                : new TernaryHeapAllocator(imageEnd, heapCeiling);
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
            if (value < imageEnd || value >= heapCeiling)
            { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            var handle = new HeapHandle((int)value, TernaryVmInteger.ToInt64(registers[2]));
            try
            {
                if (selector == 2189) HeapRetain(heap, handle);
                else
                {
                    int size = HeapSize(heap, handle);
                    if (HeapRelease(heap, handle)) ReclaimWords(handle.Address, size, TernaryVmInteger.FromInt64(0));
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
            if (!TryGetStackAddress(offset, out int slot) || slot >= RamWordCount - 1)
            { SetTrap(TernaryVmTrap.StackBounds); return; }
            long oldAddress = TernaryVmInteger.ToInt64(MonitorRead(slot));
            long oldGeneration = TernaryVmInteger.ToInt64(MonitorRead(slot + 1));
            if (!ValidHandle(value, generation) || !ValidHandle(oldAddress, oldGeneration))
            { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            bool ValidHandle(long address, long gen) => address == 0 ? gen == 0 :
                address >= imageEnd && address < heapCeiling && gen > 0;
            var incoming = new HeapHandle((int)value, generation);
            var outgoing = new HeapHandle((int)oldAddress, oldGeneration);
            try
            {
                if (value != 0) _ = HeapSize(heap, incoming);
                int oldSize = oldAddress == 0 ? 0 : HeapSize(heap, outgoing);
                if (mode == 1 && value != 0) HeapRetain(heap, incoming);
                if (oldAddress != 0 && HeapRelease(heap, outgoing))
                    ReclaimWords(outgoing.Address, oldSize, TernaryVmInteger.FromInt64(0));
                MonitorWrite(slot, registers[0]); MonitorWrite(slot + 1, registers[2]);
            }
            catch (InvalidOperationException) { SetTrap(TernaryVmTrap.MemoryBounds); return; }
            catch (OverflowException) { SetTrap(TernaryVmTrap.ArithmeticOverflow); return; }
        }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    // Compact services are opt-in through 2202. Legacy services remain usable
    // in compact mode, but all allocation paths share the bounded counter.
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
                    if (!TryGetStackAddress(TernaryVmInteger.ToInt64(registers[4]), out int slot))
                    { SetTrap(TernaryVmTrap.StackBounds); return; }
                    var outgoing = UnpackHandle(MonitorRead(slot));
                    int outgoingSize = outgoing == default ? 0 : HeapSize(heap, outgoing);
                    // A transfer of the same identity requires a separate owner.
                    // Reject the provably invalid single-owner case before mutation.
                    if (mode == 0 && incoming != default && incoming == outgoing &&
                        HeapSnapshotForGuest(heap).Any(b => b.Address == incoming.Address &&
                            b.State == HeapBlockState.Managed && b.References == 1))
                    { SetTrap(TernaryVmTrap.MemoryBounds); return; }
                    if (mode == 1 && incoming != default) HeapRetain(heap, incoming);
                    if (outgoing != default && HeapRelease(heap, outgoing))
                        ReclaimWords(outgoing.Address, outgoingSize, zero);
                    MonitorWrite(slot, registers[0]);
                }
                else if (selector == 2197)
                {
                    if (incoming != default) HeapRetain(heap, incoming);
                }
                else if (selector == 2198)
                {
                    if (incoming != default && HeapRelease(heap, incoming))
                        ReclaimWords(incoming.Address, incomingSize, zero);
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

    private void WriteUtf9T(int nextProgramCounter)
    {
        long address = TernaryVmInteger.ToInt64(registers[0]);
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!ValidHeapSpan(address, end, 3))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        int start = (int)address;
        long scalars = TernaryVmInteger.ToInt64(MonitorRead(start));
        long encoding = TernaryVmInteger.ToInt64(MonitorRead(start + 1));
        long units = TernaryVmInteger.ToInt64(MonitorRead(start + 2));
        if (encoding != Utf9TEncoding.Id || scalars < 0 || units < 0 || scalars > units || units > 2 * scalars)
        { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        long words = (units + 2) / 3;
        if (words > end - address - 3 || !ValidHeapSpan(address, end, 3 + words))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        var payload = new long[(int)words];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = TernaryVmInteger.ToInt64(MonitorRead(start + 3 + i));
        string decoded;
        try
        {
            var packed = new PackedTernaryText((int)encoding, (int)scalars, (int)units, payload);
            decoded = Utf9TEncoding.Instance.Decode(packed);
        }
        catch (FormatException) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        WriteLine(decoded, nextProgramCounter);
    }

    private void WriteBoolean(int nextProgramCounter)
    {
        long value = TernaryVmInteger.ToInt64(registers[0]);
        if (value is not (0 or 1)) { SetTrap(TernaryVmTrap.InvalidEncoding); return; }
        WriteLine(value == 1 ? "true" : "false", nextProgramCounter);
    }

    // r0 = descriptor address, r2 = expected element tag, r3 = exclusive heap end.
    // Validate the complete span and all cells before emitting any text.
    private void WriteBuffer(int nextProgramCounter)
    {
        long address = TernaryVmInteger.ToInt64(registers[0]);
        long tag = TernaryVmInteger.ToInt64(registers[2]);
        long end = TernaryVmInteger.ToInt64(registers[3]);
        if (!ValidHeapSpan(address, end, 2))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        int start = (int)address;
        long length = TernaryVmInteger.ToInt64(MonitorRead(start));
        if (length < 0 || length > end - address - 2 || !ValidHeapSpan(address, end, 2 + length))
        { SetTrap(TernaryVmTrap.MemoryBounds); return; }
        if (TernaryVmInteger.ToInt64(MonitorRead(start + 1)) != tag ||
            !(tag is 1 or 2 or TernaryVmTypedEntry.CharTag || IsFloatTag(tag) || tag is >= 101 and <= 127))
        { SetTrap(TernaryVmTrap.BufferTypeMismatch); return; }
        var text = new StringBuilder("[");
        try
        {
            for (int i = 0; i < length; i++)
            {
                if (i != 0) text.Append(", ");
                var word = MonitorRead(start + 2 + i);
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

    private void WriteLine(string value, int nextProgramCounter)
    {
        try { output.WriteLine(value); }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        { SetTrap(TernaryVmTrap.MonitorIoError); return; }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

    private void WriteFloat(int nextProgramCounter, int formatId = 0)
    {
        try { output.WriteLine(TernaryVmFloatCodec.FormatText(registers[0], false, formatId)); }
        catch (TernaryVmDecodeException exception) { SetTrap(exception.Trap); return; }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        { SetTrap(TernaryVmTrap.MonitorIoError); return; }
        registers[1] = TernaryVmInteger.FromInt64(0);
        programCounter = nextProgramCounter;
    }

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

    private bool TryGetAddress(int baseRegister, long offset, out int address)
    {
        long calculated = checked(TernaryVmInteger.ToInt64(registers[baseRegister]) + offset);
        if (calculated < 0 || calculated >= RamWordCount)
        {
            address = 0;
            return false;
        }
        address = (int)calculated;
        return managedHeap is null || address < imageEnd || address >= stackPointer ||
            managedHeap.ContainsLiveWord(calculated);
    }

    private bool TryGetStackAddress(long offset, out int address)
    {
        long calculated = stackPointer + offset;
        if (calculated < stackPointer || calculated >= RamWordCount)
        {
            address = 0;
            return false;
        }
        address = (int)calculated;
        return true;
    }

    private bool TryGetBranchTarget(long offset, out int target)
    {
        long calculated = checked((long)programCounter + 1 + offset);
        if (calculated < 0 || calculated >= imageEnd)
        {
            target = 0;
            SetTrap(TernaryVmTrap.InvalidProgramCounter);
            return false;
        }
        target = (int)calculated;
        return true;
    }

    private void SetTrap(TernaryVmTrap value)
    {
        trap = value;
        state = TernaryVmState.Trapped;
    }

    private static bool IsTerminal(TernaryVmState value) =>
        value is TernaryVmState.Halted or TernaryVmState.Exited or TernaryVmState.Trapped;

    private static TernaryVmTrap MapTrap(AluTrap value) => value switch
    {
        AluTrap.Overflow => TernaryVmTrap.ArithmeticOverflow,
        AluTrap.DivideByZero => TernaryVmTrap.DivideByZero,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static AluMetrics AddMetrics(AluMetrics left, AluMetrics right) => new(
        checked(left.FullAdderSteps + right.FullAdderSteps),
        checked(left.SingleTritProducts + right.SingleTritProducts),
        checked(left.ComparisonDigitChecks + right.ComparisonDigitChecks),
        checked(left.SignDigitChecks + right.SignDigitChecks),
        checked(left.DigitwiseNegations + right.DigitwiseNegations),
        checked(left.DivisionSubtractions + right.DivisionSubtractions));
}
