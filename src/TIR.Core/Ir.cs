using System.Numerics;

namespace Triad.Tir;

// Public records deliberately allow raw/malformed IR construction. Validation is
// the trust boundary, including for values that bypass the Create helper.
public sealed record TirType(string Kind, int Width)
{
    public static TirType Trit { get; } = new("trit", 1);
    public static TirType Ti(int width) => width is >= 1 and <= 256
        ? new("ti", width) : throw new ArgumentOutOfRangeException(nameof(width));
    public bool IsValid => Kind == "trit" ? Width == 1 : Kind == "ti" && Width is >= 1 and <= 256;
    public BigInteger MaxValue => IsValid
        ? (BigInteger.Pow(3, Width) - 1) / 2
        : throw new ArgumentException("Invalid TIR type.");
    public override string ToString() => Kind == "ti" ? $"ti<{Width}>" : Kind;
}

public readonly record struct TirValue(TirType Type, BigInteger Number)
{
    public static TirValue Create(TirType type, BigInteger number)
    {
        if (type is null || !type.IsValid) throw new ArgumentException("Invalid TIR type.", nameof(type));
        if (BigInteger.Abs(number) > type.MaxValue)
            throw new OverflowException($"Value {number} does not fit {type}.");
        return new(type, number);
    }
}

public sealed record BlockParameter(string Name, TirType Type);
public abstract record TirInstruction(string Dest);
public sealed record ConstOp(string Dest, TirValue Value) : TirInstruction(Dest);
public sealed record AddOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record SubOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record MulOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record DivOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record RemOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record NegOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
// Explicit, value-preserving numeric conversion; narrowing is checked at runtime.
public sealed record ConvertOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
// Exact comparison against an inclusive, nonnegative absolute tolerance band.
public sealed record CmpBandOp(string Dest, string Left, string Right, string Tolerance) : TirInstruction(Dest);
// Selects an already-computed value in negative/zero/positive order.
public sealed record Select3Op(string Dest, TirType ResultType, string Condition,
    string Negative, string Zero, string Positive) : TirInstruction(Dest);
public sealed record Cmp3Op(string Dest, string Left, string Right) : TirInstruction(Dest);

public sealed record BranchTarget(string Block, IReadOnlyList<string> Arguments)
{
    public BranchTarget(string block, params string[] arguments) : this(block, (IReadOnlyList<string>)arguments) { }
}
public abstract record TirTerminator;
public sealed record Branch(BranchTarget Target) : TirTerminator;
public sealed record Switch3(string Condition, BranchTarget Less, BranchTarget Equal, BranchTarget Greater) : TirTerminator;
public sealed record Return(string Value) : TirTerminator;
public sealed record TirBlock(IReadOnlyList<BlockParameter> Parameters,
    IReadOnlyList<TirInstruction> Instructions, TirTerminator Terminator);
public sealed record TirProgram(string Entry, TirType ReturnType, IReadOnlyDictionary<string, TirBlock> Blocks);

public sealed class TirValidationException(string code, string message) : Exception($"{code}: {message}")
{
    public string Code { get; } = code;
}

// Only the validator can produce this handle. Its copied graph is not exposed
// publicly, so changing the input lists after validation cannot alter execution.
public sealed class ValidatedProgram
{
    internal TirProgram Program { get; }
    internal ValidatedProgram(TirProgram program) => Program = program;
}
