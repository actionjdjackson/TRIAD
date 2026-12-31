namespace Triad.TernaryVm;

/// <summary>
/// Defines the legacy and expanded VM instruction opcode namespace.
/// </summary>
public enum TernaryVmOpcode
{
    Halt = 1,
    LoadImmediate = 2,
    Move = 3,
    Add = 4,
    AddImmediate = 5,
    Subtract = 6,
    Negate = 7,
    Multiply = 8,
    Divide = 9,
    Remainder = 10,
    MultiplyByThree = 11,
    Compare = 12,
    Field = 13,
    Branch = 14,
    BranchZero = 15,
    BranchNegative = 16,
    BranchPositive = 17,
    Load = 18,
    Store = 19,
    CheckWidth = 20,
    AdjustStack = 21,
    LoadStack = 22,
    StoreStack = 23,
    SystemCall = 24,
    Trap = 25,
    Float = 26
}

/// <summary>
/// Selects the ALU operation encoded by a trit-field instruction.
/// </summary>
public enum TernaryVmFieldFunction
{
    Extract = -1, Insert = 1
}

/// <summary>
/// Selects a floating-point or complex instruction operation.
/// </summary>
public enum TernaryVmFloatFunction
{
    Add = 1, Subtract = 2, Multiply = 3, Divide = 4, Negate = 5,
    Compare = 6, Classify = 7, FromInteger = 8, ToInteger = 9, Check = 10, ConvertFormat = 11,
    ComplexAdd = 14, ComplexSubtract = 15, ComplexMultiply = 16, ComplexDivide = 17,
    ComplexNegate = 18, ComplexConjugate = 19, ComplexAbsSquared = 20, ComplexCompare = 21
}

/// <summary>
/// Identifies architectural traps reported by the VM's decoders, execution and services.
/// </summary>
public enum TernaryVmTrap
{
    InvalidOpcode,
    InvalidEncoding,
    InvalidProgramCounter,
    ArithmeticOverflow,
    DivideByZero,
    MemoryBounds,
    StackBounds,
    InvalidSystemCall,
    MonitorIoError,
    TirInstructionLimit,
    ExplicitTrap,
    InvalidFloatEncoding,
    InvalidFloatConversion,
    InvalidAllocationSize,
    MemoryLimitExceeded,
    IndexOutOfBounds,
    BufferTypeMismatch,
    HeapGenerationExhausted
}

/// <summary>
/// Represents the current machine execution state.
/// </summary>
public enum TernaryVmState
{
    Ready,
    Running,
    Halted,
    Exited,
    Trapped
}

/// <summary>
/// Describes why a run loop stopped.
/// </summary>
public enum TernaryVmStopReason
{
    Halted,
    Exited,
    Trapped,
    VmInstructionLimit
}

/// <summary>
/// Carries the decoded operation, register operands, immediate and family-specific fields of
/// one VM instruction.
/// </summary>
public readonly record struct TernaryVmInstruction(
    TernaryVmOpcode Opcode,
    int Destination = 0,
    int SourceA = 0,
    int SourceB = 0,
    long Immediate = 0,
    TernaryVmFloatFunction FloatFunction = default,
    int Mode = 0,
    TernaryVmFieldFunction FieldFunction = default,
    int FieldStart = 0,
    int FieldWidth = 0,
    int FloatFormatId = 0);

/// <summary>
/// Reports a malformed encoding with the corresponding architectural trap.
/// </summary>
public sealed class TernaryVmDecodeException(TernaryVmTrap trap, string message) : Exception(message)
{
    public TernaryVmTrap Trap { get; } = trap;
}

/// <summary>
/// Captures machine state, PC, SP, register values and optional memory at an observation
/// boundary.
/// </summary>
public sealed record TernaryVmSnapshot(
    TernaryVmState State,
    int ProgramCounter,
    int StackPointer,
    long MachineSteps,
    TernaryVmTrap? Trap,
    long? ExitCode,
    IReadOnlyList<TritNumber> Registers,
    IReadOnlyList<TritNumber> Memory)
{
    public int ImageVersion { get; init; } = 1;
}

/// <summary>
/// Collects the run's stop reason, executed-step count, final snapshot and ALU work.
/// </summary>
public sealed record TernaryVmRunResult(
    TernaryVmStopReason StopReason,
    long StepsExecuted,
    TernaryVmSnapshot Snapshot,
    AluMetrics AluMetrics)
{
    public TernaryFloatAluMetrics FloatMetrics { get; init; }
    public TritNumber Result => Snapshot.Registers[0];
}
