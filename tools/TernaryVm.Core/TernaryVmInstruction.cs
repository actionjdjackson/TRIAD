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
/// <param name="Opcode">Decoded primary operation selector.</param>
/// <param name="Destination">Destination or opcode-specific register index, where used.</param>
/// <param name="SourceA">First source or opcode-specific register index, where used.</param>
/// <param name="SourceB">Second source register index for applicable binary operations.</param>
/// <param name="Immediate">Opcode-specific signed literal, offset, service number or trap value.</param>
/// <param name="FloatFunction">Scalar float or complex suboperation for FLOAT instructions.</param>
/// <param name="Mode">Operation-specific mode selector, such as comparison or rounding mode.</param>
/// <param name="FieldFunction">Field extraction or insertion selector.</param>
/// <param name="FieldStart">Least-significant-first field starting trit index.</param>
/// <param name="FieldWidth">Field size in trits.</param>
/// <param name="FloatFormatId">Encoded float-format selection for the FLOAT instruction.</param>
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
/// <param name="trap">Architectural trap classification for the encoding failure.</param>
/// <param name="message">Diagnostic describing the malformed word or field.</param>
public sealed class TernaryVmDecodeException(TernaryVmTrap trap, string message) : Exception(message)
{
    /// <summary>
    /// Architectural trap associated with this decode failure.
    /// </summary>
    public TernaryVmTrap Trap { get; } = trap;
}

/// <summary>
/// Captures machine state, PC, SP, register values and optional memory at an observation
/// boundary.
/// </summary>
/// <param name="State">Observed execution state.</param>
/// <param name="ProgramCounter">Observed instruction word address.</param>
/// <param name="StackPointer">Observed stack word address.</param>
/// <param name="MachineSteps">Cumulative machine step count.</param>
/// <param name="Trap">Architectural trap if present.</param>
/// <param name="ExitCode">Exit status when present.</param>
/// <param name="Registers">Captured general-purpose register values.</param>
/// <param name="Memory">Captured memory words, or an empty collection if memory was not requested.</param>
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
    /// <summary>
    /// Image version associated with the captured machine.
    /// </summary>
    public int ImageVersion { get; init; } = 1;
}

/// <summary>
/// Collects the run's stop reason, executed-step count, final snapshot and ALU work.
/// </summary>
/// <param name="StopReason">Reason the current run loop stopped.</param>
/// <param name="StepsExecuted">Steps executed by this run invocation.</param>
/// <param name="Snapshot">Final machine observation.</param>
/// <param name="AluMetrics">Integer ALU work counters collected for the run.</param>
public sealed record TernaryVmRunResult(
    TernaryVmStopReason StopReason,
    long StepsExecuted,
    TernaryVmSnapshot Snapshot,
    AluMetrics AluMetrics)
{
    /// <summary>
    /// Floating-point ALU work counters collected for the run.
    /// </summary>
    public TernaryFloatAluMetrics FloatMetrics { get; init; }
    /// <summary>
    /// Raw word in register zero of the final snapshot; interpretation depends on image result
    /// format.
    /// </summary>
    public TritNumber Result => Snapshot.Registers[0];
}
