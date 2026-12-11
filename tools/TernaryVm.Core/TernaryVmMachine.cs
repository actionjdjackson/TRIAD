using System.Globalization;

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
    private int programCounter;
    private int stackPointer = RamWordCount;
    private long machineSteps;
    private long? exitCode;
    private TernaryVmTrap? trap;
    private TernaryVmState state = TernaryVmState.Ready;
    private AluMetrics aluMetrics;

    public TernaryVmMachine(TernaryVmImage image, TextReader? input = null, TextWriter? output = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        this.input = input ?? Console.In;
        this.output = output ?? Console.Out;
        imageEnd = image.Words.Count;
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
            memorySnapshot);
    }

    public TernaryVmSnapshot Step()
    {
        if (IsTerminal(state))
            return Snapshot();

        state = TernaryVmState.Running;
        machineSteps = checked(machineSteps + 1);
        if (programCounter < 0 || programCounter >= imageEnd)
        {
            SetTrap(TernaryVmTrap.InvalidProgramCounter);
            return Snapshot();
        }

        TernaryVmInstruction instruction;
        try
        {
            instruction = TernaryVmInstructionCodec.Decode(memory[programCounter]);
        }
        catch (TernaryVmDecodeException exception)
        {
            SetTrap(exception.Trap);
            return Snapshot();
        }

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
        return new TernaryVmRunResult(reason, executed, Snapshot(), aluMetrics);
    }

    private void Execute(TernaryVmInstruction instruction)
    {
        int nextProgramCounter = programCounter + 1;
        switch (instruction.Opcode)
        {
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
                    _ => TernaryVmTrap.InvalidEncoding
                });
                return;
            default:
                SetTrap(TernaryVmTrap.InvalidOpcode);
                return;
        }
    }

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
        if (TryGetBranchTarget(offset, out int target))
            programCounter = target;
    }

    private void BranchIf(int register, long offset, Func<long, bool> predicate)
    {
        if (!predicate(TernaryVmInteger.ToInt64(registers[register])))
        {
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
        programCounter = nextProgramCounter;
    }

    private void Store(int source, int baseRegister, long offset, int nextProgramCounter)
    {
        if (!TryGetAddress(baseRegister, offset, out int address))
        {
            SetTrap(TernaryVmTrap.MemoryBounds);
            return;
        }
        memory[address] = registers[source];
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
        if (adjusted < imageEnd || adjusted > RamWordCount)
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
        programCounter = nextProgramCounter;
    }

    private void SystemCall(long serviceId, int nextProgramCounter)
    {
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
        return true;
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
