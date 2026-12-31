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
    /// <summary>
    /// Interned descriptor cache for all supported integer widths to avoid allocating a type
    /// record at every use.
    /// </summary>
    private static class IntegerDescriptors
    {
        internal static readonly TirType[] All = Build();
        /// <summary>
        /// Construct the canonical integer type descriptors for widths 1 through 256.
        /// </summary>
        private static TirType[] Build()
        {
            var result = new TirType[256];
            for (int i = 0; i < result.Length; i++)
                result[i] = new TirType("ti", i + 1);
            return result;
        }
    }
    /// <summary>
    /// Return the interned ti descriptor for a valid trit width, rejecting unsupported
    /// widths.
    /// </summary>
    public static TirType Ti(int width) => width is >= 1 and <= 256
        ? IntegerDescriptors.All[width - 1] : throw new ArgumentOutOfRangeException(nameof(width));
    /// <summary>
    /// Construct a homogeneous buffer type over a non-buffer value type; nested buffers are
    /// not admitted.
    /// </summary>
    public static TirType Buffer(TirType element) => element is not null && element.IsValue
        ? new("buf", 0, element) : throw new ArgumentException("Buffer elements must be non-buffer value types.", nameof(element));
    /// <summary>
    /// Construct a checked ternary float descriptor with explicit significand and exponent
    /// widths.
    /// </summary>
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
        /// <summary>
        /// Precompute the balanced-ternary integer maximum (3^width - 1)/2 for every
        /// supported width.
        /// </summary>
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
    /// <summary>
    /// Format the canonical textual type spelling used by TIR and diagnostics.
    /// </summary>
    public override string ToString() => Kind == "buf" ? $"buf<{ElementType}>" : Kind == "tf" ? $"tf<{Width},{ExponentWidth}>" : Kind == "ti" ? $"ti<{Width}>" : Kind;

}

/// <summary>
/// Typed scalar/value carrier for checked integers, Boolean, trit, Unicode text, real and
/// complex floats, or void. Buffer handles live in RuntimeValue rather than this record.
/// </summary>
public readonly record struct TirValue
{
    public TirType Type { get; init; }
    private readonly BigInteger number;
    public static TirValue Void => new(TirType.Void,0);
    public BigInteger Number => Type!=TirType.Void && Complex is null && Float is null && Text is null ? number : throw new InvalidOperationException("Use Float, Complex or Text for a non-integer result.");
    public string? Text { get; private init; }
    public TernaryFloat? Float { get; private init; }
    /// <summary>
    /// Construct a raw numeric representation; use Create for range-checked values at
    /// semantic boundaries.
    /// </summary>
    public TirValue(TirType type,BigInteger number){Type=type;this.number=number;Float=null;Text=null;}
    /// <summary>
    /// Validate the scalar type and symmetric integer or Boolean range, returning a typed
    /// number or an overflow trap.
    /// </summary>
    public static TirValue Create(TirType type, BigInteger number)
    {
        if (type is null || !type.IsScalar) throw new ArgumentException("Invalid integer/bool TIR type.", nameof(type));
        if (number < type.MinValue || number > type.MaxValue)
            throw new OverflowException($"Value {number} does not fit {type}.");
        return new(type, number);
    }
    public TernaryComplex? Complex { get; private init; }
    /// <summary>
    /// Wrap a complex result only when its component format matches the declared complex TIR
    /// alias.
    /// </summary>
    public static TirValue FromComplex(TirType type, TernaryComplex value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (type is not { IsComplex: true } || type.Component.FloatFormat != value.Format)
            throw new ArgumentException("Complex components must match the result format.");
        return new(type, 0) { Complex = value };
    }
    /// <summary>
    /// Wrap a ternary float only when its format exactly matches the declared destination
    /// type.
    /// </summary>
    public static TirValue FromFloat(TirType type,TernaryFloat value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if(type is null||!type.IsFloat||type.FloatFormat!=value.Format)throw new ArgumentException("Float value must match its TIR format.");
        return new(type,0){Float=value};
    }
    /// <summary>
    /// Wrap Unicode scalar text, requiring exactly one scalar for char and a valid scalar
    /// sequence for string.
    /// </summary>
    public static TirValue FromText(TirType type,string value)
    {
        if(type is null||!type.IsText||!TextLiterals.IsValid(value,type==TirType.Char))throw new ArgumentException("Text must be valid Unicode; char requires exactly one scalar value.");
        return new(type,0){Text=value};
    }
    /// <summary>
    /// Format a value for observable output, with optional exact rational float display and
    /// conventional signed imaginary formatting; use invariant numeric culture.
    /// </summary>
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
    /// <summary>
    /// Compare typed host encodings for structural equality, including canonical NaN
    /// encodings; numeric floating-point comparisons are separate instructions.
    /// </summary>
    public bool Equals(TirValue other)=>SameComponent(Complex?.Real, other.Complex?.Real) &&
        SameComponent(Complex?.Imaginary, other.Complex?.Imaginary) && Type==other.Type && number==other.number && Text==other.Text &&
        (Float is null?other.Float is null:other.Float is not null && Float.Kind==other.Float.Kind && Float.Significand==other.Float.Significand && Float.Exponent==other.Float.Exponent && Float.Format==other.Float.Format);
    /// <summary>
    /// Compute a host hash compatible with structural value equality.
    /// </summary>
    public override int GetHashCode()=>HashCode.Combine(Type,number,Float?.Kind,Float?.Significand,Float?.Exponent,Float?.Format,Text,
        HashCode.Combine(Complex?.Real.Significand, Complex?.Imaginary.Significand));
    /// <summary>
    /// Render the display value followed by its TIR type, or void for an empty return.
    /// </summary>
    public override string ToString()=>Type==TirType.Void?"void":$"{DisplayValue()} : {Type}";
}

/// <summary>
/// Typed SSA block parameter receiving a value from the entry arguments or a simultaneous
/// control-flow edge transfer.
/// </summary>
public sealed record BlockParameter(string Name, TirType Type);
/// <summary>
/// Base record for TIR instruction syntax; a null destination denotes an effect-only
/// instruction.
/// </summary>
public abstract record TirInstruction(string? Dest);
/// <summary>
/// Allocate a new zero-initialized homogeneous buffer of the requested length and return its
/// handle.
/// </summary>
public sealed record AllocOp(string Dest, TirType ResultType, string Count) : TirInstruction(Dest);
/// <summary>
/// Allocate a buffer with independent initializer length and capacity, plus
/// fixed-capacity/fixed-length policy flags.
/// </summary>
public sealed record CapacityAllocOp(string Dest, TirType ResultType, string Length, string Capacity, bool FixedCapacity) : TirInstruction(Dest)
{
    public bool FixedLength { get; init; }
}
/// <summary>
/// Read a buffer's allocated element capacity as a typed integer.
/// </summary>
public sealed record CapacityOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
/// <summary>
/// Read a buffer's current logical element count as a typed integer.
/// </summary>
public sealed record LengthOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
/// <summary>
/// Read one element after checking the logical index against the buffer length.
/// </summary>
public sealed record LoadOp(string Dest, TirType ResultType, string Buffer, string Index) : TirInstruction(Dest);
/// <summary>
/// Reserve at least the requested element capacity on the same buffer identity; this is an
/// effect without an SSA result.
/// </summary>
public sealed record ReserveOp(string Buffer, string Minimum) : TirInstruction((string?)null);
/// <summary>
/// Append one element using adaptive capacity selection, mutating the existing buffer
/// identity.
/// </summary>
public sealed record PushAdaptiveOp(string Buffer, string Value) : TirInstruction((string?)null)
{
    /// <summary>
    /// Format the adaptive append operation with canonical percent-prefixed operand names.
    /// </summary>
    public override string ToString() => $"mem.push.adaptive %{Buffer.TrimStart('%')},%{Value.TrimStart('%')}";
}
/// <summary>
/// Append one element in existing spare capacity without growing or rebinding the buffer.
/// </summary>
public sealed record PushInPlaceOp(string Buffer, string Value) : TirInstruction((string?)null);
/// <summary>
/// Append the source array's pre-mutation contents to the destination using the encoded
/// growth policy, including self-append.
/// </summary>
public sealed record PushManyOp(string Buffer, string Source, int Policy) : TirInstruction((string?)null)
{
    /// <summary>
    /// Format the bulk append operation including its explicit growth policy selector.
    /// </summary>
    public override string ToString() => $"mem.push.many %{Buffer.TrimStart('%')},%{Source.TrimStart('%')},{Policy}";
}
/// <summary>
/// Remove a checked suffix count from a mutable buffer and return the removed values in a
/// fresh buffer.
/// </summary>
public sealed record PopManyOp(string Dest, TirType ResultType, string Buffer, string Count) : TirInstruction(Dest);
/// <summary>
/// Remove and return the last element, trapping on empty or fixed-length buffers.
/// </summary>
public sealed record PopOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
/// <summary>
/// Write one typed element at a checked logical index as an effect-only operation.
/// </summary>
public sealed record StoreOp(string Buffer, string Index, string Value) : TirInstruction((string?)null);
/// <summary>
/// Define an SSA integer, trit or Boolean constant with its declared representation.
/// </summary>
public sealed record ConstOp(string Dest, TirValue Value) : TirInstruction(Dest);
/// <summary>
/// Checked addition of matching integer operands.
/// </summary>
public sealed record AddOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked subtraction of matching integer operands.
/// </summary>
public sealed record SubOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked multiplication of matching integer operands.
/// </summary>
public sealed record MulOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked integer division truncating toward zero and trapping on zero divisor.
/// </summary>
public sealed record DivOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked integer remainder with the dividend's sign, trapping on zero divisor.
/// </summary>
public sealed record RemOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked arithmetic negation of a numeric operand.
/// </summary>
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
/// <summary>
/// Supported per-trit truth tables, distinct from carry-propagating integer arithmetic.
/// </summary>
public enum TritwiseKind { Min, Max, Xor, Consensus, Sum, Multiply, Implication }
/// <summary>
/// Apply the selected truth table independently at each position of equal-width numerical
/// operands.
/// </summary>
public sealed record TritwiseOp(string Dest, TirType ResultType, TritwiseKind Operation, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Invert the polarity of every numerical trit in the operand.
/// </summary>
public sealed record TritwiseNegOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
/// <summary>
/// Checked left shift, zero-filling right shift and cyclic rotations over a fixed trit width.
/// </summary>
public enum TritShiftKind { LeftChecked, Right, RotateLeft, RotateRight }
/// <summary>
/// Apply a selected shift/rotation with a nonnegative mathematical digit count.
/// </summary>
public sealed record TritShiftOp(string Dest, TirType ResultType, TritShiftKind Operation, string Value, string Count) : TirInstruction(Dest);
/// <summary>
/// Extract a single numerical trit at a checked least-significant-digit-based index.
/// </summary>
public sealed record TritExtractOp(string Dest, string Value, string Index) : TirInstruction(Dest);
/// <summary>
/// Replace one checked digit position with the supplied trit while preserving other digits
/// and the value width.
/// </summary>
public sealed record TritInsertOp(string Dest, TirType ResultType, string Value, string Index, string Digit) : TirInstruction(Dest);
/// <summary>
/// Compare a numeric value to an inclusive minimum/maximum range; return negative, zero or
/// positive trit.
/// </summary>
public sealed record RangeOp(string Dest, string Value, string Minimum, string Maximum) : TirInstruction(Dest);
/// <summary>
/// Compute the checked absolute value of a numeric operand.
/// </summary>
public sealed record AbsOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
/// <summary>
/// Return the smaller of two same-typed numeric operands.
/// </summary>
public sealed record MinOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Return the larger of two same-typed numeric operands.
/// </summary>
public sealed record MaxOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Return a numerical trit representing exact less-than, equal or greater-than ordering.
/// </summary>
public sealed record Cmp3Op(string Dest, string Left, string Right) : TirInstruction(Dest);

/// <summary>
/// Control-flow successor label and ordered SSA arguments that bind its block parameters
/// simultaneously.
/// </summary>
public sealed record BranchTarget(string Block, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// Construct an edge from a label and a convenient variadic argument list; the validator
    /// later snapshots the list.
    /// </summary>
    public BranchTarget(string block, params string[] arguments) : this(block, (IReadOnlyList<string>)arguments) { }
}
/// <summary>
/// Base record for the explicit instruction ending every basic block.
/// </summary>
public abstract record TirTerminator;
/// <summary>
/// Unconditional edge transfer to another block.
/// </summary>
public sealed record Branch(BranchTarget Target) : TirTerminator;
/// <summary>
/// Choose exactly one successor according to the negative, zero or positive polarity of an
/// already-computed trit selector.
/// </summary>
public sealed record Switch3(string Condition, BranchTarget Less, BranchTarget Equal, BranchTarget Greater) : TirTerminator;
/// <summary>
/// Complete execution with the designated typed SSA result.
/// </summary>
public sealed record Return(string Value) : TirTerminator;
/// <summary>
/// Complete a void-returning execution without a value operand.
/// </summary>
public sealed record ReturnVoid : TirTerminator;
/// <summary>
/// Basic block containing ordered typed parameters and instructions followed by one explicit
/// terminator.
/// </summary>
public sealed record TirBlock(IReadOnlyList<BlockParameter> Parameters,
    IReadOnlyList<TirInstruction> Instructions, TirTerminator Terminator);
/// <summary>
/// Raw single-entry TIR graph with its declared return type; construct freely but validate
/// before execution.
/// </summary>
public sealed record TirProgram(string Entry, TirType ReturnType, IReadOnlyDictionary<string, TirBlock> Blocks);

/// <summary>
/// Semantic validation failure carrying a stable diagnostic code for programmatic handling.
/// </summary>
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
    /// <summary>
    /// Create the validated wrapper over the validator's copied graph and expose a read-only
    /// snapshot of the entry signature.
    /// </summary>
    internal ValidatedProgram(TirProgram program)
    {
        Program = program;
        EntryParameters = Array.AsReadOnly(program.Blocks[program.Entry].Parameters.ToArray());
    }

    internal bool UsesComplex
    {
        get
        {
            // Test whether a type directly contains a complex value or is a buffer of complex
            // values.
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

    /// <summary>
    /// Reject complex-dependent programs for a backend that does not implement the complex
    /// subset.
    /// </summary>
    internal void RejectComplex(string target)
    {
        if (UsesComplex)
            throw new NotSupportedException($"{target} does not support complex values. Use the TIR interpreter or NativeAOT.");
    }

    /// <summary>
    /// Enforce the standalone parameterless-entry restriction of a target and optionally
    /// reject complex values before emission.
    /// </summary>
    internal void RequireParameterlessEntry(string target, bool allowComplex = false)
    {
        if (!allowComplex) RejectComplex(target);
        if (EntryParameters.Count != 0)
            throw new NotSupportedException($"UnsupportedEntryTarget: {target} does not yet support runtime entry arguments.");
    }
}

/// <summary>
/// First-class complex construction, arithmetic, comparison, projection and conjugation
/// operations.
/// </summary>
public enum ComplexKind { Make, Add, Sub, Mul, Div, Eq, Ne, Real, Imag, Conj, Abs2, Neg }
/// <summary>
/// Typed complex SSA operation; optional right operand distinguishes unary operations and
/// projections from binary arithmetic and construction.
/// </summary>
public sealed record ComplexOp(string Dest, TirType ResultType, ComplexKind Operation,
    string Left, string? Right = null, TieMode Rounding = TieMode.EvenRank) : TirInstruction(Dest);

/// <summary>
/// Binary real floating-point arithmetic operations with an explicit nearest-rounding tie
/// policy.
/// </summary>
public enum FloatBinaryKind { Add, Subtract, Multiply, Divide }
/// <summary>
/// Boolean floating-point ordering/equality and ordered/unordered predicates, including NaN
/// behavior.
/// </summary>
public enum FloatPredicate { Equal, NotEqual, Less, LessEqual, Greater, GreaterEqual, Ordered, Unordered }
/// <summary>
/// Supported floating-point classification predicates.
/// </summary>
public enum FloatClass { NaN, Infinity, Finite, Zero, Subnormal, Normal }
/// <summary>
/// Explicit format conversion or conversion between integer and float values.
/// </summary>
public enum FloatConversion { Format, FromInteger, ToInteger }
/// <summary>
/// Define a float by rounding an exact rational at the specified destination format.
/// </summary>
public sealed record FloatConstOp(string Dest,TirType ResultType,Rational Value,TieMode Rounding) : TirInstruction(Dest);
/// <summary>
/// Define a canonical nonfinite floating-point value in the specified destination format.
/// </summary>
public sealed record FloatSpecialOp(string Dest,TirType ResultType,FloatKind Kind) : TirInstruction(Dest);
/// <summary>
/// Perform one real float binary operation and round to the declared destination format with
/// the selected tie policy.
/// </summary>
public sealed record FloatBinaryOp(string Dest,TirType ResultType,FloatBinaryKind Operation,string Left,string Right,TieMode Rounding) : TirInstruction(Dest);
/// <summary>
/// Compare two floating-point SSA values with the selected predicate and return a Boolean.
/// </summary>
public sealed record FloatCompareOp(string Dest,FloatPredicate Predicate,string Left,string Right) : TirInstruction(Dest);
/// <summary>
/// Test a floating-point classification predicate and return a Boolean.
/// </summary>
public sealed record FloatClassOp(string Dest,FloatClass Class,string Operand) : TirInstruction(Dest);
/// <summary>
/// Convert between float formats or between integer and float values; float-to-integer
/// conversion truncates and checks range.
/// </summary>
public sealed record FloatConvertOp(string Dest,TirType ResultType,FloatConversion Conversion,string Operand,TieMode Rounding) : TirInstruction(Dest);

// Copying operations allocate fresh buffers; none mutates an input buffer.
public sealed record BufferCopyOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
/// <summary>
/// Capture the logical contents and policy of a buffer as a separate value; backends may
/// represent snapshots with managed sharing.
/// </summary>
public sealed record BufferSnapshotOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
/// <summary>
/// Copy a buffer and its admitted reference payload graph, preserving repeated reference
/// topology rather than merging equal text.
/// </summary>
public sealed record BufferDeepCopyOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
/// <summary>
/// Allocate a fresh buffer containing the left array followed by the right array without
/// mutating either input.
/// </summary>
public sealed record BufferConcatOp(string Dest,TirType ResultType,string Left,string Right) : TirInstruction(Dest);
/// <summary>
/// Allocate a fresh buffer from a checked start/count range of an input array.
/// </summary>
public sealed record BufferSliceOp(string Dest,TirType ResultType,string Buffer,string Start,string Count) : TirInstruction(Dest);
/// <summary>
/// Print a scalar or formatted buffer to the run's output stream as an effect-only
/// instruction.
/// </summary>
public sealed record PrintOp(string Value) : TirInstruction((string?)null);

/// <summary>
/// Define a validated character or string constant.
/// </summary>
public sealed record TextConstOp(string Dest,TirValue Value) : TirInstruction(Dest);

/// <summary>
/// Create a string from a checked Unicode scalar start/count slice.
/// </summary>
public sealed record TextSliceOp(string Dest,string Operand,string Start,string Count) : TirInstruction(Dest);
/// <summary>
/// Create a string containing the two input text sequences in order.
/// </summary>
public sealed record TextConcatOp(string Dest,string Left,string Right) : TirInstruction(Dest);
/// <summary>
/// Explicitly copy a string value, preserving its Unicode scalar contents.
/// </summary>
public sealed record TextCopyOp(string Dest,string Operand) : TirInstruction(Dest);
/// <summary>
/// Convert a supported value to string representation, optionally displaying exact numeric
/// rational values.
/// </summary>
public sealed record TextFormatOp(string Dest,string Operand,bool Exact=false) : TirInstruction(Dest);
/// <summary>
/// Return the number of Unicode scalars rather than UTF-16 code units in a string.
/// </summary>
public sealed record TextCountOp(string Dest,TirType ResultType,string Operand) : TirInstruction(Dest);
/// <summary>
/// Return the character at a checked Unicode scalar index.
/// </summary>
public sealed record TextAtOp(string Dest,string Operand,string Index) : TirInstruction(Dest);
/// <summary>
/// Compare two text values ordinally by Unicode scalar value and return an ordering trit.
/// </summary>
public sealed record TextCompareOp(string Dest,string Left,string Right) : TirInstruction(Dest);
