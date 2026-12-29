using System.Numerics;
using System.Globalization;
using Triad.Float;

namespace Triad.Tir;

// Public records deliberately allow raw/malformed IR construction. Validation is
// the trust boundary, including for values that bypass the Create helper.
public sealed record TirType(string Kind, int Width, TirType? ElementType = null, int ExponentWidth = 0)
{
    public static TirType Void { get; } = new("void",0);
    public static TirType Char { get; } = new("char",0);
    public static TirType String { get; } = new("string",0);
    public bool IsText => Kind is "char" or "string" && Width==0 && ExponentWidth==0 && ElementType is null;
    public static TirType Complex { get; } = new("complex", 0);
    public static TirType ComplexP { get; } = new("complexp", 0);
    public bool IsComplex => Kind is "complex" or "complexp" && Width == 0 &&
        ElementType is null && ExponentWidth == 0;
    public TirType Component => !IsComplex ? throw new InvalidOperationException("Expected complex type.")
        : Kind == "complex" ? Tf(18, 9) : Tf(21, 6);
    public bool IsValue => IsScalar || IsFloat || IsText || IsComplex;
    public static TirType Bool { get; } = new("bool", 1);
    public static TirType Trit { get; } = new("trit", 1);
    private static class IntegerDescriptors
    {
        internal static readonly TirType[] All = Build();
        private static TirType[] Build()
        {
            var result = new TirType[256];
            for (int i = 0; i < result.Length; i++)
                result[i] = new TirType("ti", i + 1);
            return result;
        }
    }
    public static TirType Ti(int width) => width is >= 1 and <= 256
        ? IntegerDescriptors.All[width - 1] : throw new ArgumentOutOfRangeException(nameof(width));
    public static TirType Buffer(TirType element) => element is not null && element.IsValue
        ? new("buf", 0, element) : throw new ArgumentException("Buffer elements must be non-buffer value types.", nameof(element));
    public static TirType Tf(int precision,int exponentWidth) => precision is >=2 and <=256 && exponentWidth is >=2 and <=9
        ? new("tf",precision,null,exponentWidth) : throw new ArgumentOutOfRangeException(nameof(precision),"TIR float formats require P=2..256 and E=2..9.");
    public bool IsFloat => Kind=="tf" && ElementType is null && Width is >=2 and <=256 && ExponentWidth is >=2 and <=9;
    public FloatFormat FloatFormat => IsFloat ? new(Width,ExponentWidth) : throw new InvalidOperationException("Not a float type.");
    public bool IsNumeric => ExponentWidth==0 && ElementType is null && (Kind == "trit" ? Width == 1 : Kind == "ti" && Width is >= 1 and <= 256);
    // Existing integer/bool-only APIs intentionally remain distinct from floats.
    public bool IsScalar => IsNumeric || (ExponentWidth==0 && ElementType is null && Kind == "bool" && Width == 1);
    public BigInteger MinValue => Kind == "bool" && IsScalar ? BigInteger.Zero : -MaxValue;
    public bool IsValid => IsValue || (ExponentWidth==0 && Kind == "buf" && Width == 0 && ElementType is { } element && element.IsValue);

    // Cache the upper bounds for valid integer widths. Bool and trit share width 1.
    private static class IntegerBounds
    {
        internal static readonly BigInteger[] Maximum = Build();
        private static BigInteger[] Build()
        {
            var result = new BigInteger[257];
            for (int width = 1; width < result.Length; width++)
                result[width] = (BigInteger.Pow(3, width) - 1) / 2;
            return result;
        }
    }
    public BigInteger MaxValue => IsScalar
        ? IntegerBounds.Maximum[Width]
        : throw new ArgumentException("Not an integer/bool type.");
    public override string ToString() => Kind == "buf" ? $"buf<{ElementType}>" : Kind == "tf" ? $"tf<{Width},{ExponentWidth}>" : Kind == "ti" ? $"ti<{Width}>" : Kind;

}

public readonly record struct TirValue
{
    public TirType Type { get; init; }
    private readonly BigInteger number;
    public static TirValue Void => new(TirType.Void,0);
    public BigInteger Number => Type!=TirType.Void && Complex is null && Float is null && Text is null ? number : throw new InvalidOperationException("Use Float, Complex or Text for a non-integer result.");
    public string? Text { get; private init; }
    public TernaryFloat? Float { get; private init; }
    public TirValue(TirType type,BigInteger number){Type=type;this.number=number;Float=null;Text=null;}
    public static TirValue Create(TirType type, BigInteger number)
    {
        if (type is null || !type.IsScalar) throw new ArgumentException("Invalid integer/bool TIR type.", nameof(type));
        if (number < type.MinValue || number > type.MaxValue)
            throw new OverflowException($"Value {number} does not fit {type}.");
        return new(type, number);
    }
    public TernaryComplex? Complex { get; private init; }
    public static TirValue FromComplex(TirType type, TernaryComplex value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (type is not { IsComplex: true } || type.Component.FloatFormat != value.Format)
            throw new ArgumentException("Complex components must match the result format.");
        return new(type, 0) { Complex = value };
    }
    public static TirValue FromFloat(TirType type,TernaryFloat value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if(type is null||!type.IsFloat||type.FloatFormat!=value.Format)throw new ArgumentException("Float value must match its TIR format.");
        return new(type,0){Float=value};
    }
    public static TirValue FromText(TirType type,string value)
    {
        if(type is null||!type.IsText||!TextLiterals.IsValid(value,type==TirType.Char))throw new ArgumentException("Text must be valid Unicode; char requires exactly one scalar value.");
        return new(type,0){Text=value};
    }
    public string DisplayValue(bool exact=false)
    {
        if(Type==TirType.Void)return "";
        if(Text is not null)return Text;
        if (Complex is { } z)
        {
            string real = FromFloat(Type.Component, z.Real).DisplayValue(exact);
            string imag = FromFloat(Type.Component, z.Imaginary).DisplayValue(exact);
            return imag.StartsWith('-') ? $"{real} - {imag[1..]}i" : $"{real} + {imag.TrimStart('+')}i";
        }
        if(Float is null)return Type==TirType.Bool?(number.IsZero?"false":"true"):number.ToString(CultureInfo.InvariantCulture);
        if(!exact)return FloatDisplay.Decimal(Float);
        if(Float.Kind!=FloatKind.Finite)return Float.Kind switch {FloatKind.NaN=>"nan",FloatKind.PositiveInfinity=>"+inf",_=>"-inf"};
        var q=Float.ToExactRational().Normalize();
        return q.Denominator.IsOne?q.Numerator.ToString(CultureInfo.InvariantCulture):$"{q.Numerator.ToString(CultureInfo.InvariantCulture)}/{q.Denominator.ToString(CultureInfo.InvariantCulture)}";
    }
    // Host equality compares encodings, including NaN, for round trips.
    private static bool SameComponent(TernaryFloat? a, TernaryFloat? b) =>
        a?.Kind == b?.Kind && a?.Significand == b?.Significand && a?.Exponent == b?.Exponent;
    public bool Equals(TirValue other)=>SameComponent(Complex?.Real, other.Complex?.Real) &&
        SameComponent(Complex?.Imaginary, other.Complex?.Imaginary) && Type==other.Type && number==other.number && Text==other.Text &&
        (Float is null?other.Float is null:other.Float is not null && Float.Kind==other.Float.Kind && Float.Significand==other.Float.Significand && Float.Exponent==other.Float.Exponent && Float.Format==other.Float.Format);
    public override int GetHashCode()=>HashCode.Combine(Type,number,Float?.Kind,Float?.Significand,Float?.Exponent,Float?.Format,Text,
        HashCode.Combine(Complex?.Real.Significand, Complex?.Imaginary.Significand));
    public override string ToString()=>Type==TirType.Void?"void":$"{DisplayValue()} : {Type}";
}

public sealed record BlockParameter(string Name, TirType Type);
public abstract record TirInstruction(string? Dest);
public sealed record AllocOp(string Dest, TirType ResultType, string Count) : TirInstruction(Dest);
public sealed record CapacityAllocOp(string Dest, TirType ResultType, string Length, string Capacity, bool FixedCapacity) : TirInstruction(Dest)
{
    public bool FixedLength { get; init; }
}
public sealed record CapacityOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
public sealed record LengthOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
public sealed record LoadOp(string Dest, TirType ResultType, string Buffer, string Index) : TirInstruction(Dest);
public sealed record ReserveOp(string Buffer, string Minimum) : TirInstruction((string?)null);
public sealed record PushAdaptiveOp(string Buffer, string Value) : TirInstruction((string?)null)
{
    public override string ToString() => $"mem.push.adaptive %{Buffer.TrimStart('%')},%{Value.TrimStart('%')}";
}
public sealed record PushInPlaceOp(string Buffer, string Value) : TirInstruction((string?)null);
public sealed record PushManyOp(string Buffer, string Source, int Policy) : TirInstruction((string?)null)
{
    public override string ToString() => $"mem.push.many %{Buffer.TrimStart('%')},%{Source.TrimStart('%')},{Policy}";
}
public sealed record PopManyOp(string Dest, TirType ResultType, string Buffer, string Count) : TirInstruction(Dest);
public sealed record PopOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
public sealed record StoreOp(string Buffer, string Index, string Value) : TirInstruction((string?)null);
public sealed record ConstOp(string Dest, TirValue Value) : TirInstruction(Dest);
public sealed record AddOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record SubOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record MulOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record DivOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record RemOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record NegOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
// Explicit, value-preserving numeric conversion; narrowing is checked at runtime.
public sealed record ConvertOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
// Checked membership against a nonempty, distinct set of representable integer enum members.
// Nominal source-type identity is intentionally erased after semantic checking.
public sealed record EnumCheckOp(string Dest, TirType ResultType, string Operand,
    IReadOnlyList<BigInteger> AllowedValues) : TirInstruction(Dest);
// Exact comparison against an inclusive, nonnegative absolute tolerance band.
public sealed record CmpBandOp(string Dest, string Left, string Right, string Tolerance) : TirInstruction(Dest);
// Selects an already-computed value in negative/zero/positive order.
public sealed record Select3Op(string Dest, TirType ResultType, string Condition,
    string Negative, string Zero, string Positive) : TirInstruction(Dest);
public enum TritwiseKind { Min, Max, Xor, Consensus, Sum, Multiply, Implication }
public sealed record TritwiseOp(string Dest, TirType ResultType, TritwiseKind Operation, string Left, string Right) : TirInstruction(Dest);
public sealed record TritwiseNegOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
public enum TritShiftKind { LeftChecked, Right, RotateLeft, RotateRight }
public sealed record TritShiftOp(string Dest, TirType ResultType, TritShiftKind Operation, string Value, string Count) : TirInstruction(Dest);
public sealed record TritExtractOp(string Dest, string Value, string Index) : TirInstruction(Dest);
public sealed record TritInsertOp(string Dest, TirType ResultType, string Value, string Index, string Digit) : TirInstruction(Dest);
public sealed record RangeOp(string Dest, string Value, string Minimum, string Maximum) : TirInstruction(Dest);
public sealed record AbsOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
public sealed record MinOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record MaxOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
public sealed record Cmp3Op(string Dest, string Left, string Right) : TirInstruction(Dest);

public sealed record BranchTarget(string Block, IReadOnlyList<string> Arguments)
{
    public BranchTarget(string block, params string[] arguments) : this(block, (IReadOnlyList<string>)arguments) { }
}
public abstract record TirTerminator;
public sealed record Branch(BranchTarget Target) : TirTerminator;
public sealed record Switch3(string Condition, BranchTarget Less, BranchTarget Equal, BranchTarget Greater) : TirTerminator;
public sealed record Return(string Value) : TirTerminator;
public sealed record ReturnVoid : TirTerminator;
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
    /// <summary>The ordered, immutable signature of the validated entry block.</summary>
    public IReadOnlyList<BlockParameter> EntryParameters { get; }
    internal ValidatedProgram(TirProgram program)
    {
        Program = program;
        EntryParameters = Array.AsReadOnly(program.Blocks[program.Entry].Parameters.ToArray());
    }

    internal bool UsesComplex
    {
        get
        {
            static bool Contains(TirType type) => type.IsComplex || type.ElementType?.IsComplex == true;
            return Contains(Program.ReturnType) || Program.Blocks.Values.Any(b =>
                b.Parameters.Any(p => Contains(p.Type)) || b.Instructions.Any(i => i switch
                {
                    ComplexOp => true,
                    AllocOp a => Contains(a.ResultType),
                    CapacityAllocOp a => Contains(a.ResultType),
                    LoadOp a => Contains(a.ResultType),
                    PopOp a => Contains(a.ResultType),
                    _ => false
                }));
        }
    }

    internal void RejectComplex(string target)
    {
        if (UsesComplex)
            throw new NotSupportedException($"{target} does not support complex values. Use the TIR interpreter or NativeAOT.");
    }

    internal void RequireParameterlessEntry(string target, bool allowComplex = false)
    {
        if (!allowComplex) RejectComplex(target);
        if (EntryParameters.Count != 0)
            throw new NotSupportedException($"UnsupportedEntryTarget: {target} does not yet support runtime entry arguments.");
    }
}

public enum ComplexKind { Make, Add, Sub, Mul, Div, Eq, Ne, Real, Imag, Conj, Abs2, Neg }
public sealed record ComplexOp(string Dest, TirType ResultType, ComplexKind Operation,
    string Left, string? Right = null, TieMode Rounding = TieMode.EvenRank) : TirInstruction(Dest);

public enum FloatBinaryKind { Add, Subtract, Multiply, Divide }
public enum FloatPredicate { Equal, NotEqual, Less, LessEqual, Greater, GreaterEqual, Ordered, Unordered }
public enum FloatClass { NaN, Infinity, Finite, Zero, Subnormal, Normal }
public enum FloatConversion { Format, FromInteger, ToInteger }
public sealed record FloatConstOp(string Dest,TirType ResultType,Rational Value,TieMode Rounding) : TirInstruction(Dest);
public sealed record FloatSpecialOp(string Dest,TirType ResultType,FloatKind Kind) : TirInstruction(Dest);
public sealed record FloatBinaryOp(string Dest,TirType ResultType,FloatBinaryKind Operation,string Left,string Right,TieMode Rounding) : TirInstruction(Dest);
public sealed record FloatCompareOp(string Dest,FloatPredicate Predicate,string Left,string Right) : TirInstruction(Dest);
public sealed record FloatClassOp(string Dest,FloatClass Class,string Operand) : TirInstruction(Dest);
public sealed record FloatConvertOp(string Dest,TirType ResultType,FloatConversion Conversion,string Operand,TieMode Rounding) : TirInstruction(Dest);

// Copying operations allocate fresh buffers; none mutates an input buffer.
public sealed record BufferCopyOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
public sealed record BufferSnapshotOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
public sealed record BufferDeepCopyOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
public sealed record BufferConcatOp(string Dest,TirType ResultType,string Left,string Right) : TirInstruction(Dest);
public sealed record BufferSliceOp(string Dest,TirType ResultType,string Buffer,string Start,string Count) : TirInstruction(Dest);
public sealed record PrintOp(string Value) : TirInstruction((string?)null);

public sealed record TextConstOp(string Dest,TirValue Value) : TirInstruction(Dest);

public sealed record TextSliceOp(string Dest,string Operand,string Start,string Count) : TirInstruction(Dest);
public sealed record TextConcatOp(string Dest,string Left,string Right) : TirInstruction(Dest);
public sealed record TextCopyOp(string Dest,string Operand) : TirInstruction(Dest);
public sealed record TextFormatOp(string Dest,string Operand,bool Exact=false) : TirInstruction(Dest);
public sealed record TextCountOp(string Dest,TirType ResultType,string Operand) : TirInstruction(Dest);
public sealed record TextAtOp(string Dest,string Operand,string Index) : TirInstruction(Dest);
public sealed record TextCompareOp(string Dest,string Left,string Right) : TirInstruction(Dest);
