using System.Numerics;
using System.Globalization;
using Triad.Float;

namespace Triad.Tir;

// Public records deliberately allow raw/malformed IR construction. Validation is
// the trust boundary, including for values that bypass the Create helper.
/// <summary>
/// Raw TIR type descriptor. Factories check supported shapes, while the validator must check
/// object-built descriptors before execution.
/// </summary>
/// <param name="Kind">Type kind spelling, such as ti, tf, buf, bool or trit.</param>
/// <param name="Width">Integer width or float precision in trits; zero for kinds without a width field.</param>
/// <param name="ElementType">Element type for homogeneous buffers, otherwise null.</param>
/// <param name="ExponentWidth">Exponent width in trits for tf types, otherwise zero.</param>
public sealed record TirType(string Kind, int Width, TirType? ElementType = null, int ExponentWidth = 0)
{
    /// <summary>
    /// Canonical return-only type with no SSA value.
    /// </summary>
    public static TirType Void { get; } = new("void",0);
    /// <summary>
    /// Canonical type for one Unicode scalar.
    /// </summary>
    public static TirType Char { get; } = new("char",0);
    /// <summary>
    /// Canonical type for an immutable Unicode scalar sequence.
    /// </summary>
    public static TirType String { get; } = new("string",0);
    /// <summary>
    /// Whether this is a well-shaped char or string descriptor.
    /// </summary>
    public bool IsText => Kind is "char" or "string" && Width==0 && ExponentWidth==0 && ElementType is null;
    /// <summary>
    /// Canonical complex type with tf&lt;18,9&gt; components.
    /// </summary>
    public static TirType Complex { get; } = new("complex", 0);
    /// <summary>
    /// Precision-oriented complex type with tf&lt;21,6&gt; components.
    /// </summary>
    public static TirType ComplexP { get; } = new("complexp", 0);
    /// <summary>
    /// Whether this descriptor is one of the supported well-shaped complex aliases.
    /// </summary>
    public bool IsComplex => Kind is "complex" or "complexp" && Width == 0 &&
        ElementType is null && ExponentWidth == 0;
    /// <summary>
    /// Float type of either component of a complex descriptor; throws InvalidOperationException
    /// for other types.
    /// </summary>
    public TirType Component => !IsComplex ? throw new InvalidOperationException("Expected complex type.")
        : Kind == "complex" ? Tf(18, 9) : Tf(21, 6);
    /// <summary>
    /// Whether the type is an admitted non-buffer scalar, float, text or complex value.
    /// </summary>
    public bool IsValue => IsScalar || IsFloat || IsText || IsComplex;
    /// <summary>
    /// Canonical Boolean type, distinct from numerical trit and ti&lt;1&gt;.
    /// </summary>
    public static TirType Bool { get; } = new("bool", 1);
    /// <summary>
    /// Canonical numerical trit type, representing -1, 0 and +1.
    /// </summary>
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
        /// <returns>Array indexed by width minus one containing the 256 interned integer descriptors.</returns>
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
    /// <param name="width">Requested integer width in trits, from 1 to 256.</param>
    /// <returns>Interned exact-width integer descriptor.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The width is outside the supported range.</exception>
    public static TirType Ti(int width) => width is >= 1 and <= 256
        ? IntegerDescriptors.All[width - 1] : throw new ArgumentOutOfRangeException(nameof(width));
    /// <summary>
    /// Construct a homogeneous buffer type over a non-buffer value type; nested buffers are
    /// not admitted.
    /// </summary>
    /// <param name="element">Admitted non-buffer value type to use as the element descriptor.</param>
    /// <returns>Homogeneous buffer type with that element type.</returns>
    /// <exception cref="ArgumentException">The element type is null or is not an admitted value type.</exception>
    public static TirType Buffer(TirType element) => element is not null && element.IsValue
        ? new("buf", 0, element) : throw new ArgumentException("Buffer elements must be non-buffer value types.", nameof(element));
    /// <summary>
    /// Construct a checked ternary float descriptor with explicit significand and exponent
    /// widths.
    /// </summary>
    /// <param name="precision">Significand precision in trits, from 2 to 256.</param>
    /// <param name="exponentWidth">Exponent width in trits, from 2 to 9.</param>
    /// <returns>Float descriptor for the specified format.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The precision or exponent width is unsupported.</exception>
    public static TirType Tf(int precision,int exponentWidth) => precision is >=2 and <=256 && exponentWidth is >=2 and <=9
        ? new("tf",precision,null,exponentWidth) : throw new ArgumentOutOfRangeException(nameof(precision),"TIR float formats require P=2..256 and E=2..9.");
    /// <summary>
    /// Whether the descriptor has a supported tf shape and precision/exponent widths.
    /// </summary>
    public bool IsFloat => Kind=="tf" && ElementType is null && Width is >=2 and <=256 && ExponentWidth is >=2 and <=9;
    /// <summary>
    /// Real float format of a valid tf descriptor; throws InvalidOperationException for other
    /// kinds.
    /// </summary>
    public FloatFormat FloatFormat => IsFloat ? new(Width,ExponentWidth) : throw new InvalidOperationException("Not a float type.");
    /// <summary>
    /// Whether the shape represents a numerical trit or supported ti integer; excludes bool and
    /// floats.
    /// </summary>
    public bool IsNumeric => ExponentWidth==0 && ElementType is null && (Kind == "trit" ? Width == 1 : Kind == "ti" && Width is >= 1 and <= 256);
    // Existing integer/bool-only APIs intentionally remain distinct from floats.
    /// <summary>
    /// Whether the descriptor is an admitted integer, numerical trit or Boolean type.
    /// </summary>
    public bool IsScalar => IsNumeric || (ExponentWidth==0 && ElementType is null && Kind == "bool" && Width == 1);
    /// <summary>
    /// Minimum scalar integer value; zero for bool and negative maximum for numerical scalars.
    /// </summary>
    public BigInteger MinValue => Kind == "bool" && IsScalar ? BigInteger.Zero : -MaxValue;
    /// <summary>
    /// Whether this descriptor is a valid SSA value or homogeneous buffer type; void is handled
    /// separately for returns.
    /// </summary>
    public bool IsValid => IsValue || (ExponentWidth==0 && Kind == "buf" && Width == 0 && ElementType is { } element && element.IsValue);

    // Cache the upper bounds for valid integer widths. Bool and trit share width 1.
    /// <summary>
    /// Caches exact maximum values by trit width for admitted scalar integer descriptors.
    /// </summary>
    private static class IntegerBounds
    {
        internal static readonly BigInteger[] Maximum = Build();
        /// <summary>
        /// Precompute the balanced-ternary integer maximum (3^width - 1)/2 for every
        /// supported width.
        /// </summary>
        /// <returns>Width-indexed table of exact symmetric maxima for widths 1 through 256; index zero is unused.</returns>
        private static BigInteger[] Build()
        {
            var result = new BigInteger[257];
            for (int width = 1; width < result.Length; width++)
                result[width] = (BigInteger.Pow(3, width) - 1) / 2;
            return result;
        }
    }
    /// <summary>
    /// Maximum scalar integer value, including one for bool; throws ArgumentException for
    /// non-scalar descriptors.
    /// </summary>
    public BigInteger MaxValue => IsScalar
        ? IntegerBounds.Maximum[Width]
        : throw new ArgumentException("Not an integer/bool type.");
    /// <summary>
    /// Format the canonical textual type spelling used by TIR and diagnostics.
    /// </summary>
    /// <returns>Textual kind with width, exponent width or element type where applicable.</returns>
    public override string ToString() => Kind == "buf" ? $"buf<{ElementType}>" : Kind == "tf" ? $"tf<{Width},{ExponentWidth}>" : Kind == "ti" ? $"ti<{Width}>" : Kind;

}

/// <summary>
/// Typed scalar/value carrier for checked integers, Boolean, trit, Unicode text, real and
/// complex floats, or void. Buffer handles live in RuntimeValue rather than this record.
/// </summary>
public readonly record struct TirValue
{
    /// <summary>
    /// Declared representation type of this carrier; raw construction does not establish
    /// validity.
    /// </summary>
    public TirType Type { get; init; }
    private readonly BigInteger number;
    /// <summary>
    /// Canonical void completion carrier.
    /// </summary>
    public static TirValue Void => new(TirType.Void,0);
    /// <summary>
    /// Raw numeric payload for a nonvoid integer-like carrier; throws InvalidOperationException
    /// for void or populated float, text or complex payloads.
    /// </summary>
    public BigInteger Number => Type!=TirType.Void && Complex is null && Float is null && Text is null ? number : throw new InvalidOperationException("Use Float, Complex or Text for a non-integer result.");
    /// <summary>
    /// Unicode text payload when constructed as char or string; null otherwise.
    /// </summary>
    public string? Text { get; private init; }
    /// <summary>
    /// Real ternary float payload when present; null otherwise.
    /// </summary>
    public TernaryFloat? Float { get; private init; }
    /// <summary>
    /// Construct a raw numeric representation; use Create for range-checked values at
    /// semantic boundaries.
    /// </summary>
    /// <param name="type">Raw declared type.</param>
    /// <param name="number">Raw integer payload; this constructor performs no semantic validation.</param>
    public TirValue(TirType type,BigInteger number){Type=type;this.number=number;Float=null;Text=null;}
    /// <summary>
    /// Validate the scalar type and symmetric integer or Boolean range, returning a typed
    /// number or an overflow trap.
    /// </summary>
    /// <param name="type">Admitted integer/bool/trit type.</param>
    /// <param name="number">Exact mathematical integer to represent.</param>
    /// <returns>Typed value with a checked numeric payload.</returns>
    /// <exception cref="ArgumentException">The type is not an admitted scalar integer or bool type.</exception>
    /// <exception cref="OverflowException">The number is outside the type's bounds.</exception>
    public static TirValue Create(TirType type, BigInteger number)
    {
        if (type is null || !type.IsScalar) throw new ArgumentException("Invalid integer/bool TIR type.", nameof(type));
        if (number < type.MinValue || number > type.MaxValue)
            throw new OverflowException($"Value {number} does not fit {type}.");
        return new(type, number);
    }
    /// <summary>
    /// Complex payload when present; null otherwise.
    /// </summary>
    public TernaryComplex? Complex { get; private init; }
    /// <summary>
    /// Wrap a complex result only when its component format matches the declared complex TIR
    /// alias.
    /// </summary>
    /// <param name="type">Declared complex alias with matching component format.</param>
    /// <param name="value">Complex value to wrap.</param>
    /// <returns>Typed carrier containing the complex pair.</returns>
    /// <exception cref="ArgumentNullException">The complex value is null.</exception>
    /// <exception cref="ArgumentException">The type or component format does not match.</exception>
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
    /// <param name="type">Declared float type.</param>
    /// <param name="value">Ternary float with matching format.</param>
    /// <returns>Typed carrier containing the float payload.</returns>
    /// <exception cref="ArgumentNullException">The float value is null.</exception>
    /// <exception cref="ArgumentException">The destination type or float format is invalid or incompatible.</exception>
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
    /// <param name="type">Declared char or string type.</param>
    /// <param name="value">Unicode scalar sequence represented as a .NET string.</param>
    /// <returns>Text carrier with that exact sequence.</returns>
    /// <exception cref="ArgumentException">The type, scalar sequence or char scalar count is invalid.</exception>
    public static TirValue FromText(TirType type,string value)
    {
        if(type is null||!type.IsText||!TextLiterals.IsValid(value,type==TirType.Char))throw new ArgumentException("Text must be valid Unicode; char requires exactly one scalar value.");
        return new(type,0){Text=value};
    }
    /// <summary>
    /// Format a value for observable output, with optional exact rational float display and
    /// conventional signed imaginary formatting; use invariant numeric culture.
    /// </summary>
    /// <param name="exact">Whether finite float components should use exact rational rather than decimal display.</param>
    /// <returns>Invariant display text for the value; empty for void.</returns>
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
    /// <summary>
    /// Compare the stored kind, significand and exponent of optional real components for host
    /// structural encoding equality.
    /// </summary>
    /// <param name="a">First optional component.</param>
    /// <param name="b">Second optional component.</param>
    /// <returns>True when both optional encodings compare equal.</returns>
    private static bool SameComponent(TernaryFloat? a, TernaryFloat? b) =>
        a?.Kind == b?.Kind && a?.Significand == b?.Significand && a?.Exponent == b?.Exponent;
    /// <summary>
    /// Compare typed host encodings for structural equality, including canonical NaN
    /// encodings; numeric floating-point comparisons are separate instructions.
    /// </summary>
    /// <param name="other">Other typed host value.</param>
    /// <returns>True if type and stored payload encodings satisfy structural equality, not numeric floating comparison.</returns>
    public bool Equals(TirValue other)=>SameComponent(Complex?.Real, other.Complex?.Real) &&
        SameComponent(Complex?.Imaginary, other.Complex?.Imaginary) && Type==other.Type && number==other.number && Text==other.Text &&
        (Float is null?other.Float is null:other.Float is not null && Float.Kind==other.Float.Kind && Float.Significand==other.Float.Significand && Float.Exponent==other.Float.Exponent && Float.Format==other.Float.Format);
    /// <summary>
    /// Compute a host hash compatible with structural value equality.
    /// </summary>
    /// <returns>Host hash derived from the stored type and payload fields.</returns>
    public override int GetHashCode()=>HashCode.Combine(Type,number,Float?.Kind,Float?.Significand,Float?.Exponent,Float?.Format,Text,
        HashCode.Combine(Complex?.Real.Significand, Complex?.Imaginary.Significand));
    /// <summary>
    /// Render the display value followed by its TIR type, or void for an empty return.
    /// </summary>
    /// <returns>Human-readable display with type suffix, or void.</returns>
    public override string ToString()=>Type==TirType.Void?"void":$"{DisplayValue()} : {Type}";
}

/// <summary>
/// Typed SSA block parameter receiving a value from the entry arguments or a simultaneous
/// control-flow edge transfer.
/// </summary>
/// <param name="Name">SSA parameter name, including the percent sigil when parsed from text.</param>
/// <param name="Type">Declared type of the incoming value.</param>
public sealed record BlockParameter(string Name, TirType Type);
/// <summary>
/// Base record for TIR instruction syntax; a null destination denotes an effect-only
/// instruction.
/// </summary>
/// <param name="Dest">Defined SSA value name, or null for an effect-only operation.</param>
public abstract record TirInstruction(string? Dest);
/// <summary>
/// Allocate a new zero-initialized homogeneous buffer of the requested length and return its
/// handle.
/// </summary>
/// <param name="Dest">SSA destination receiving the buffer handle.</param>
/// <param name="ResultType">Homogeneous buffer result type.</param>
/// <param name="Count">SSA integer containing the initial element count.</param>
public sealed record AllocOp(string Dest, TirType ResultType, string Count) : TirInstruction(Dest);
/// <summary>
/// Allocate a buffer with independent initializer length and capacity, plus
/// fixed-capacity/fixed-length policy flags.
/// </summary>
/// <param name="Dest">SSA destination receiving the buffer handle.</param>
/// <param name="ResultType">Homogeneous buffer result type.</param>
/// <param name="Length">SSA integer containing initial logical length.</param>
/// <param name="Capacity">SSA integer containing requested element capacity.</param>
/// <param name="FixedCapacity">Whether capacity growth is prohibited.</param>
public sealed record CapacityAllocOp(string Dest, TirType ResultType, string Length, string Capacity, bool FixedCapacity) : TirInstruction(Dest)
{
    /// <summary>
    /// Whether the allocation has a fixed logical length, as distinct from capacity-only
    /// restriction.
    /// </summary>
    public bool FixedLength { get; init; }
}
/// <summary>
/// Read a buffer's allocated element capacity as a typed integer.
/// </summary>
/// <param name="Dest">SSA destination receiving capacity.</param>
/// <param name="ResultType">Integer result type.</param>
/// <param name="Buffer">SSA buffer handle whose capacity is read.</param>
public sealed record CapacityOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
/// <summary>
/// Read a buffer's current logical element count as a typed integer.
/// </summary>
/// <param name="Dest">SSA destination receiving length.</param>
/// <param name="ResultType">Integer result type.</param>
/// <param name="Buffer">SSA buffer handle whose logical length is read.</param>
public sealed record LengthOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
/// <summary>
/// Read one element after checking the logical index against the buffer length.
/// </summary>
/// <param name="Dest">SSA destination receiving the loaded element.</param>
/// <param name="ResultType">Exact element result type.</param>
/// <param name="Buffer">SSA buffer handle to read.</param>
/// <param name="Index">SSA integer containing the zero-based logical element index.</param>
public sealed record LoadOp(string Dest, TirType ResultType, string Buffer, string Index) : TirInstruction(Dest);
/// <summary>
/// Reserve at least the requested element capacity on the same buffer identity; this is an
/// effect without an SSA result.
/// </summary>
/// <param name="Buffer">SSA buffer handle whose storage may be grown.</param>
/// <param name="Minimum">SSA integer containing the minimum requested element capacity.</param>
public sealed record ReserveOp(string Buffer, string Minimum) : TirInstruction((string?)null);
/// <summary>
/// Append one element using adaptive capacity selection, mutating the existing buffer
/// identity.
/// </summary>
/// <param name="Buffer">SSA buffer handle to mutate.</param>
/// <param name="Value">SSA value matching its element type.</param>
public sealed record PushAdaptiveOp(string Buffer, string Value) : TirInstruction((string?)null)
{
    /// <summary>
    /// Format the adaptive append operation with canonical percent-prefixed operand names.
    /// </summary>
    /// <returns>Textual adaptive append instruction with percent-prefixed operands.</returns>
    public override string ToString() => $"mem.push.adaptive %{Buffer.TrimStart('%')},%{Value.TrimStart('%')}";
}
/// <summary>
/// Append one element in existing spare capacity without growing or rebinding the buffer.
/// </summary>
/// <param name="Buffer">SSA buffer handle with available spare capacity.</param>
/// <param name="Value">SSA value matching its element type.</param>
public sealed record PushInPlaceOp(string Buffer, string Value) : TirInstruction((string?)null);
/// <summary>
/// Append the source array's pre-mutation contents to the destination using the encoded
/// growth policy, including self-append.
/// </summary>
/// <param name="Buffer">SSA destination buffer handle to mutate.</param>
/// <param name="Source">SSA source buffer handle with the matching element type.</param>
/// <param name="Policy">Encoded bulk append growth policy selector, checked by the validator.</param>
public sealed record PushManyOp(string Buffer, string Source, int Policy) : TirInstruction((string?)null)
{
    /// <summary>
    /// Format the bulk append operation including its explicit growth policy selector.
    /// </summary>
    /// <returns>Textual bulk append instruction with operand names and numeric policy selector.</returns>
    public override string ToString() => $"mem.push.many %{Buffer.TrimStart('%')},%{Source.TrimStart('%')},{Policy}";
}
/// <summary>
/// Remove a checked suffix count from a mutable buffer and return the removed values in a
/// fresh buffer.
/// </summary>
/// <param name="Dest">SSA destination receiving the new suffix buffer.</param>
/// <param name="ResultType">Buffer result type matching the input.</param>
/// <param name="Buffer">SSA buffer handle to shorten.</param>
/// <param name="Count">SSA integer containing the number of suffix elements to remove.</param>
public sealed record PopManyOp(string Dest, TirType ResultType, string Buffer, string Count) : TirInstruction(Dest);
/// <summary>
/// Remove and return the last element, trapping on empty or fixed-length buffers.
/// </summary>
/// <param name="Dest">SSA destination receiving the removed element.</param>
/// <param name="ResultType">Exact element result type.</param>
/// <param name="Buffer">SSA buffer handle to shorten.</param>
public sealed record PopOp(string Dest, TirType ResultType, string Buffer) : TirInstruction(Dest);
/// <summary>
/// Write one typed element at a checked logical index as an effect-only operation.
/// </summary>
/// <param name="Buffer">SSA buffer handle to mutate.</param>
/// <param name="Index">SSA integer containing the zero-based logical index.</param>
/// <param name="Value">SSA value with the buffer's element type.</param>
public sealed record StoreOp(string Buffer, string Index, string Value) : TirInstruction((string?)null);
/// <summary>
/// Define an SSA integer, trit or Boolean constant with its declared representation.
/// </summary>
/// <param name="Dest">SSA destination of the constant definition.</param>
/// <param name="Value">Typed numeric or Boolean value to define.</param>
public sealed record ConstOp(string Dest, TirValue Value) : TirInstruction(Dest);
/// <summary>
/// Checked addition of matching integer operands.
/// </summary>
/// <param name="Dest">SSA destination of the sum.</param>
/// <param name="ResultType">Checked integer result type matching both operands.</param>
/// <param name="Left">SSA name of the first addend.</param>
/// <param name="Right">SSA name of the second addend.</param>
public sealed record AddOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked subtraction of matching integer operands.
/// </summary>
/// <param name="Dest">SSA destination of the difference.</param>
/// <param name="ResultType">Checked integer result type matching both operands.</param>
/// <param name="Left">SSA name of the minuend.</param>
/// <param name="Right">SSA name of the subtrahend.</param>
public sealed record SubOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked multiplication of matching integer operands.
/// </summary>
/// <param name="Dest">SSA destination of the product.</param>
/// <param name="ResultType">Checked integer result type matching both operands.</param>
/// <param name="Left">SSA name of the first factor.</param>
/// <param name="Right">SSA name of the second factor.</param>
public sealed record MulOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked integer division truncating toward zero and trapping on zero divisor.
/// </summary>
/// <param name="Dest">SSA destination of the quotient.</param>
/// <param name="ResultType">Checked integer result type matching both operands.</param>
/// <param name="Left">SSA name of the dividend.</param>
/// <param name="Right">SSA name of the divisor, checked for zero at execution.</param>
public sealed record DivOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked integer remainder with the dividend's sign, trapping on zero divisor.
/// </summary>
/// <param name="Dest">SSA destination of the remainder.</param>
/// <param name="ResultType">Checked integer result type matching both operands.</param>
/// <param name="Left">SSA name of the dividend.</param>
/// <param name="Right">SSA name of the divisor, checked for zero at execution.</param>
public sealed record RemOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Checked arithmetic negation of a numeric operand.
/// </summary>
/// <param name="Dest">SSA destination of the negated value.</param>
/// <param name="ResultType">Matching numerical result type.</param>
/// <param name="Operand">SSA name of the operand whose sign is inverted.</param>
public sealed record NegOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
// Explicit, value-preserving numeric conversion; narrowing is checked at runtime.
/// <summary>
/// Explicit checked numerical conversion preserving the mathematical value between admitted
/// scalar types.
/// </summary>
/// <param name="Dest">SSA destination of the converted value.</param>
/// <param name="ResultType">Requested destination scalar type.</param>
/// <param name="Operand">SSA name of the input value to convert.</param>
public sealed record ConvertOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
// Checked membership against a nonempty, distinct set of representable integer enum members.
// Nominal source-type identity is intentionally erased after semantic checking.
/// <summary>
/// Check an integer's membership in a statically supplied enum raw-value set before returning
/// it.
/// </summary>
/// <param name="Dest">SSA destination of the checked value.</param>
/// <param name="ResultType">Underlying checked integer type.</param>
/// <param name="Operand">SSA name of the raw integer input.</param>
/// <param name="AllowedValues">Nonempty collection of distinct representable integer members.</param>
public sealed record EnumCheckOp(string Dest, TirType ResultType, string Operand,
    IReadOnlyList<BigInteger> AllowedValues) : TirInstruction(Dest);
// Exact comparison against an inclusive, nonnegative absolute tolerance band.
/// <summary>
/// Compare two numeric operands using an inclusive absolute tolerance band and produce an
/// ordering trit.
/// </summary>
/// <param name="Dest">SSA destination of the ordering trit.</param>
/// <param name="Left">SSA left numeric operand.</param>
/// <param name="Right">SSA right numeric operand.</param>
/// <param name="Tolerance">SSA nonnegative tolerance value.</param>
public sealed record CmpBandOp(string Dest, string Left, string Right, string Tolerance) : TirInstruction(Dest);
// Selects an already-computed value in negative/zero/positive order.
/// <summary>
/// Select one of three already evaluated values based on an existing numerical trit.
/// </summary>
/// <param name="Dest">SSA destination of the selected value.</param>
/// <param name="ResultType">Common type of the three alternatives.</param>
/// <param name="Condition">SSA trit selector.</param>
/// <param name="Negative">SSA name chosen for -1.</param>
/// <param name="Zero">SSA name chosen for zero.</param>
/// <param name="Positive">SSA name chosen for +1.</param>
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
/// <param name="Dest">SSA destination of the combined digits.</param>
/// <param name="ResultType">Numeric result type matching the operand width and type.</param>
/// <param name="Operation">Selected digit-wise truth table.</param>
/// <param name="Left">SSA left numerical operand.</param>
/// <param name="Right">SSA right numerical operand.</param>
public sealed record TritwiseOp(string Dest, TirType ResultType, TritwiseKind Operation, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Invert the polarity of every numerical trit in the operand.
/// </summary>
/// <param name="Dest">SSA destination of the digit-wise negation.</param>
/// <param name="ResultType">Matching numerical result type.</param>
/// <param name="Operand">SSA name of the operand whose trits are inverted.</param>
public sealed record TritwiseNegOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
/// <summary>
/// Checked left shift, zero-filling right shift and cyclic rotations over a fixed trit width.
/// </summary>
public enum TritShiftKind { LeftChecked, Right, RotateLeft, RotateRight }
/// <summary>
/// Apply a selected shift/rotation with a nonnegative mathematical digit count.
/// </summary>
/// <param name="Dest">SSA destination of the shifted or rotated value.</param>
/// <param name="ResultType">Numerical result type matching the input digit width.</param>
/// <param name="Operation">Selected shift or rotation mode.</param>
/// <param name="Value">SSA numerical operand.</param>
/// <param name="Count">SSA nonnegative integer digit count.</param>
public sealed record TritShiftOp(string Dest, TirType ResultType, TritShiftKind Operation, string Value, string Count) : TirInstruction(Dest);
/// <summary>
/// Extract a single numerical trit at a checked least-significant-digit-based index.
/// </summary>
/// <param name="Dest">SSA destination receiving the extracted trit.</param>
/// <param name="Value">SSA numerical value whose digits are inspected.</param>
/// <param name="Index">SSA integer digit index, counting from the least significant trit at zero.</param>
public sealed record TritExtractOp(string Dest, string Value, string Index) : TirInstruction(Dest);
/// <summary>
/// Replace one checked digit position with the supplied trit while preserving other digits
/// and the value width.
/// </summary>
/// <param name="Dest">SSA destination of the modified numerical value.</param>
/// <param name="ResultType">Result type preserving the original numerical width.</param>
/// <param name="Value">SSA numerical value to modify.</param>
/// <param name="Index">SSA integer index from the least significant trit at zero.</param>
/// <param name="Digit">SSA replacement trit.</param>
public sealed record TritInsertOp(string Dest, TirType ResultType, string Value, string Index, string Digit) : TirInstruction(Dest);
/// <summary>
/// Compare a numeric value to an inclusive minimum/maximum range; return negative, zero or
/// positive trit.
/// </summary>
/// <param name="Dest">SSA destination receiving the ordering trit.</param>
/// <param name="Value">SSA numeric value to compare.</param>
/// <param name="Minimum">SSA inclusive lower bound.</param>
/// <param name="Maximum">SSA inclusive upper bound.</param>
public sealed record RangeOp(string Dest, string Value, string Minimum, string Maximum) : TirInstruction(Dest);
/// <summary>
/// Compute the checked absolute value of a numeric operand.
/// </summary>
/// <param name="Dest">SSA destination of the absolute value.</param>
/// <param name="ResultType">Matching numerical result type.</param>
/// <param name="Operand">SSA name of the numeric operand.</param>
public sealed record AbsOp(string Dest, TirType ResultType, string Operand) : TirInstruction(Dest);
/// <summary>
/// Return the smaller of two same-typed numeric operands.
/// </summary>
/// <param name="Dest">SSA destination of the minimum.</param>
/// <param name="ResultType">Common numerical result type.</param>
/// <param name="Left">SSA first numeric candidate.</param>
/// <param name="Right">SSA second numeric candidate.</param>
public sealed record MinOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Return the larger of two same-typed numeric operands.
/// </summary>
/// <param name="Dest">SSA destination of the maximum.</param>
/// <param name="ResultType">Common numerical result type.</param>
/// <param name="Left">SSA first numeric candidate.</param>
/// <param name="Right">SSA second numeric candidate.</param>
public sealed record MaxOp(string Dest, TirType ResultType, string Left, string Right) : TirInstruction(Dest);
/// <summary>
/// Return a numerical trit representing exact less-than, equal or greater-than ordering.
/// </summary>
/// <param name="Dest">SSA destination receiving the ordering trit.</param>
/// <param name="Left">SSA left operand.</param>
/// <param name="Right">SSA right operand of the matching admitted type.</param>
public sealed record Cmp3Op(string Dest, string Left, string Right) : TirInstruction(Dest);

/// <summary>
/// Control-flow successor label and ordered SSA arguments that bind its block parameters
/// simultaneously.
/// </summary>
/// <param name="Block">Successor block label.</param>
/// <param name="Arguments">Ordered argument SSA names bound simultaneously to that block's parameters.</param>
public sealed record BranchTarget(string Block, IReadOnlyList<string> Arguments)
{
    /// <summary>
    /// Construct an edge from a label and a convenient variadic argument list; the validator
    /// later snapshots the list.
    /// </summary>
    /// <param name="block">Successor block label.</param>
    /// <param name="arguments">Variadic argument SSA names in destination parameter order; validation copies the list.</param>
    public BranchTarget(string block, params string[] arguments) : this(block, (IReadOnlyList<string>)arguments) { }
}
/// <summary>
/// Base record for the explicit instruction ending every basic block.
/// </summary>
public abstract record TirTerminator;
/// <summary>
/// Unconditional edge transfer to another block.
/// </summary>
/// <param name="Target">Unconditional successor and its ordered argument list.</param>
public sealed record Branch(BranchTarget Target) : TirTerminator;
/// <summary>
/// Choose exactly one successor according to the negative, zero or positive polarity of an
/// already-computed trit selector.
/// </summary>
/// <param name="Condition">SSA numerical trit selector.</param>
/// <param name="Less">Successor for negative polarity.</param>
/// <param name="Equal">Successor for zero.</param>
/// <param name="Greater">Successor for positive polarity.</param>
public sealed record Switch3(string Condition, BranchTarget Less, BranchTarget Equal, BranchTarget Greater) : TirTerminator;
/// <summary>
/// Complete execution with the designated typed SSA result.
/// </summary>
/// <param name="Value">SSA name of the value returned by execution.</param>
public sealed record Return(string Value) : TirTerminator;
/// <summary>
/// Complete a void-returning execution without a value operand.
/// </summary>
public sealed record ReturnVoid : TirTerminator;
/// <summary>
/// Basic block containing ordered typed parameters and instructions followed by one explicit
/// terminator.
/// </summary>
/// <param name="Parameters">Ordered typed SSA parameters.</param>
/// <param name="Instructions">Instruction sequence in execution order.</param>
/// <param name="Terminator">Explicit terminal operation, including any successor transfers.</param>
public sealed record TirBlock(IReadOnlyList<BlockParameter> Parameters,
    IReadOnlyList<TirInstruction> Instructions, TirTerminator Terminator);
/// <summary>
/// Raw single-entry TIR graph with its declared return type; construct freely but validate
/// before execution.
/// </summary>
/// <param name="Entry">Entry block label.</param>
/// <param name="ReturnType">Declared program result type or void.</param>
/// <param name="Blocks">Raw block graph indexed by labels.</param>
public sealed record TirProgram(string Entry, TirType ReturnType, IReadOnlyDictionary<string, TirBlock> Blocks);

/// <summary>
/// Semantic validation failure carrying a stable diagnostic code for programmatic handling.
/// </summary>
/// <param name="code">Stable validation diagnostic code.</param>
/// <param name="message">Human-readable diagnostic detail.</param>
public sealed class TirValidationException(string code, string message) : Exception($"{code}: {message}")
{
    /// <summary>
    /// Machine-readable validation diagnostic category.
    /// </summary>
    public string Code { get; } = code;
}

// Only the validator can produce this handle. Its copied graph is not exposed
// publicly, so changing the input lists after validation cannot alter execution.
/// <summary>
/// Validator-produced wrapper around a detached, checked TIR graph, providing the execution
/// trust boundary.
/// </summary>
public sealed class ValidatedProgram
{
    /// <summary>
    /// Internal validated graph snapshot; not exposed as caller-mutable raw IR.
    /// </summary>
    internal TirProgram Program { get; }
    /// <summary>The ordered, immutable signature of the validated entry block.</summary>
    public IReadOnlyList<BlockParameter> EntryParameters { get; }
    /// <summary>
    /// Create the validated wrapper over the validator's copied graph and expose a read-only
    /// snapshot of the entry signature.
    /// </summary>
    /// <param name="program">Validator-owned checked program graph.</param>
    internal ValidatedProgram(TirProgram program)
    {
        Program = program;
        EntryParameters = Array.AsReadOnly(program.Blocks[program.Entry].Parameters.ToArray());
    }

    /// <summary>
    /// Whether the entry/result or scanned IR forms use complex scalars or complex buffer
    /// elements.
    /// </summary>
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
    /// <param name="target">Target name included in unsupported-feature diagnostics.</param>
    /// <exception cref="NotSupportedException">The scanned program requires complex support not admitted by the caller.</exception>
    internal void RejectComplex(string target)
    {
        if (UsesComplex)
            throw new NotSupportedException($"{target} does not support complex values. Use the TIR interpreter or NativeAOT.");
    }

    /// <summary>
    /// Enforce the standalone parameterless-entry restriction of a target and optionally
    /// reject complex values before emission.
    /// </summary>
    /// <param name="target">Target name included in capability diagnostics.</param>
    /// <param name="allowComplex">Whether this target admits complex-dependent programs.</param>
    /// <exception cref="NotSupportedException">Entry parameters are present or complex use is disallowed.</exception>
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
/// <param name="Dest">SSA result name.</param>
/// <param name="ResultType">Type of the result, including scalar projection or Boolean comparison types.</param>
/// <param name="Operation">Selected complex operation.</param>
/// <param name="Left">SSA first operand or unary component/pair.</param>
/// <param name="Right">SSA second operand for operations that require one, otherwise null.</param>
/// <param name="Rounding">Tie policy for operations requiring rounding.</param>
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
/// <param name="Dest">SSA destination of the float constant.</param>
/// <param name="ResultType">Requested float result type.</param>
/// <param name="Value">Exact rational literal supplied to the rounder.</param>
/// <param name="Rounding">Selected nearest-rounding tie policy.</param>
public sealed record FloatConstOp(string Dest,TirType ResultType,Rational Value,TieMode Rounding) : TirInstruction(Dest);
/// <summary>
/// Define a canonical nonfinite floating-point value in the specified destination format.
/// </summary>
/// <param name="Dest">SSA destination of the nonfinite constant.</param>
/// <param name="ResultType">Requested float result type.</param>
/// <param name="Kind">Canonical nonfinite value kind.</param>
public sealed record FloatSpecialOp(string Dest,TirType ResultType,FloatKind Kind) : TirInstruction(Dest);
/// <summary>
/// Perform one real float binary operation and round to the declared destination format with
/// the selected tie policy.
/// </summary>
/// <param name="Dest">SSA destination of the rounded result.</param>
/// <param name="ResultType">Float result type matching the operands.</param>
/// <param name="Operation">Selected real arithmetic operation.</param>
/// <param name="Left">SSA left operand.</param>
/// <param name="Right">SSA right operand.</param>
/// <param name="Rounding">Selected nearest-rounding tie policy.</param>
public sealed record FloatBinaryOp(string Dest,TirType ResultType,FloatBinaryKind Operation,string Left,string Right,TieMode Rounding) : TirInstruction(Dest);
/// <summary>
/// Compare two floating-point SSA values with the selected predicate and return a Boolean.
/// </summary>
/// <param name="Dest">SSA destination of the Boolean result.</param>
/// <param name="Predicate">Comparison predicate, including ordered/unordered semantics.</param>
/// <param name="Left">SSA left float operand.</param>
/// <param name="Right">SSA right float operand.</param>
public sealed record FloatCompareOp(string Dest,FloatPredicate Predicate,string Left,string Right) : TirInstruction(Dest);
/// <summary>
/// Test a floating-point classification predicate and return a Boolean.
/// </summary>
/// <param name="Dest">SSA destination of the Boolean result.</param>
/// <param name="Class">Requested classification predicate.</param>
/// <param name="Operand">SSA float operand.</param>
public sealed record FloatClassOp(string Dest,FloatClass Class,string Operand) : TirInstruction(Dest);
/// <summary>
/// Convert between float formats or between integer and float values; float-to-integer
/// conversion truncates and checks range.
/// </summary>
/// <param name="Dest">SSA destination of the converted value.</param>
/// <param name="ResultType">Requested result representation type.</param>
/// <param name="Conversion">Conversion direction or float format conversion.</param>
/// <param name="Operand">SSA input operand.</param>
/// <param name="Rounding">Rounding tie policy where relevant to conversion.</param>
public sealed record FloatConvertOp(string Dest,TirType ResultType,FloatConversion Conversion,string Operand,TieMode Rounding) : TirInstruction(Dest);

// Copying operations allocate fresh buffers; none mutates an input buffer.
/// <summary>
/// Allocate a fresh shallow copy of the source buffer, preserving its admitted element values
/// and capacity policy.
/// </summary>
/// <param name="Dest">SSA destination receiving the fresh buffer.</param>
/// <param name="ResultType">Matching homogeneous buffer type.</param>
/// <param name="Buffer">SSA source buffer handle.</param>
public sealed record BufferCopyOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
/// <summary>
/// Capture the logical contents and policy of a buffer as a separate value; backends may
/// represent snapshots with managed sharing.
/// </summary>
/// <param name="Dest">SSA destination receiving the snapshot value.</param>
/// <param name="ResultType">Matching homogeneous buffer type.</param>
/// <param name="Buffer">SSA source buffer handle whose contents and policy are captured.</param>
public sealed record BufferSnapshotOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
/// <summary>
/// Copy a buffer and its admitted reference payload graph, preserving repeated reference
/// topology rather than merging equal text.
/// </summary>
/// <param name="Dest">SSA destination receiving the independent copy.</param>
/// <param name="ResultType">Matching homogeneous buffer type.</param>
/// <param name="Buffer">SSA source buffer handle whose admitted reference graph is copied.</param>
public sealed record BufferDeepCopyOp(string Dest,TirType ResultType,string Buffer) : TirInstruction(Dest);
/// <summary>
/// Allocate a fresh buffer containing the left array followed by the right array without
/// mutating either input.
/// </summary>
/// <param name="Dest">SSA destination receiving the new concatenation buffer.</param>
/// <param name="ResultType">Matching homogeneous buffer type.</param>
/// <param name="Left">SSA buffer whose elements come first.</param>
/// <param name="Right">SSA buffer whose elements follow.</param>
public sealed record BufferConcatOp(string Dest,TirType ResultType,string Left,string Right) : TirInstruction(Dest);
/// <summary>
/// Allocate a fresh buffer from a checked start/count range of an input array.
/// </summary>
/// <param name="Dest">SSA destination receiving the new slice buffer.</param>
/// <param name="ResultType">Matching homogeneous buffer type.</param>
/// <param name="Buffer">SSA source buffer handle.</param>
/// <param name="Start">SSA integer zero-based element start.</param>
/// <param name="Count">SSA integer number of elements.</param>
public sealed record BufferSliceOp(string Dest,TirType ResultType,string Buffer,string Start,string Count) : TirInstruction(Dest);
/// <summary>
/// Print a scalar or formatted buffer to the run's output stream as an effect-only
/// instruction.
/// </summary>
/// <param name="Value">SSA value or buffer handle to format on the output stream.</param>
public sealed record PrintOp(string Value) : TirInstruction((string?)null);

/// <summary>
/// Define a validated character or string constant.
/// </summary>
/// <param name="Dest">SSA destination of the text constant.</param>
/// <param name="Value">Typed char or string constant payload.</param>
public sealed record TextConstOp(string Dest,TirValue Value) : TirInstruction(Dest);

/// <summary>
/// Create a string from a checked Unicode scalar start/count slice.
/// </summary>
/// <param name="Dest">SSA destination receiving the sliced string.</param>
/// <param name="Operand">SSA source text value.</param>
/// <param name="Start">SSA integer zero-based Unicode scalar start.</param>
/// <param name="Count">SSA integer scalar count.</param>
public sealed record TextSliceOp(string Dest,string Operand,string Start,string Count) : TirInstruction(Dest);
/// <summary>
/// Create a string containing the two input text sequences in order.
/// </summary>
/// <param name="Dest">SSA destination receiving the concatenated string.</param>
/// <param name="Left">SSA left text sequence.</param>
/// <param name="Right">SSA right text sequence.</param>
public sealed record TextConcatOp(string Dest,string Left,string Right) : TirInstruction(Dest);
/// <summary>
/// Explicitly copy a string value, preserving its Unicode scalar contents.
/// </summary>
/// <param name="Dest">SSA destination of the copied string value.</param>
/// <param name="Operand">SSA source string value.</param>
public sealed record TextCopyOp(string Dest,string Operand) : TirInstruction(Dest);
/// <summary>
/// Convert a supported value to string representation, optionally displaying exact numeric
/// rational values.
/// </summary>
/// <param name="Dest">SSA destination of the formatted string.</param>
/// <param name="Operand">SSA name of the value to render.</param>
/// <param name="Exact">Whether exact finite numeric rational display is requested.</param>
public sealed record TextFormatOp(string Dest,string Operand,bool Exact=false) : TirInstruction(Dest);
/// <summary>
/// Return the number of Unicode scalars rather than UTF-16 code units in a string.
/// </summary>
/// <param name="Dest">SSA destination receiving scalar count.</param>
/// <param name="ResultType">Integer result type.</param>
/// <param name="Operand">SSA source text value.</param>
public sealed record TextCountOp(string Dest,TirType ResultType,string Operand) : TirInstruction(Dest);
/// <summary>
/// Return the character at a checked Unicode scalar index.
/// </summary>
/// <param name="Dest">SSA destination receiving a char.</param>
/// <param name="Operand">SSA source text value.</param>
/// <param name="Index">SSA integer zero-based Unicode scalar index.</param>
public sealed record TextAtOp(string Dest,string Operand,string Index) : TirInstruction(Dest);
/// <summary>
/// Compare two text values ordinally by Unicode scalar value and return an ordering trit.
/// </summary>
/// <param name="Dest">SSA destination receiving the ordering trit.</param>
/// <param name="Left">SSA left text value.</param>
/// <param name="Right">SSA right text value.</param>
public sealed record TextCompareOp(string Dest,string Left,string Right) : TirInstruction(Dest);
