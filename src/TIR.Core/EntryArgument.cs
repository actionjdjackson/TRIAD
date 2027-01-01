using System.Buffers;
using System.Text;
using Triad.Float;

namespace Triad.Tir;

/// <summary>Logical input: a typed value or a declared one-dimensional sequence.
/// Array elements are snapshotted at invocation, after checking the run's limits.
/// Callers must not mutate sequences while input preparation is in progress.</summary>
public sealed class EntryArgument
{
    private readonly TirValue value;
    private readonly IReadOnlyList<TirValue>? elements;
    private readonly TirType type;

    /// <summary>
    /// Wrap a scalar entry value, recording its declared TIR type without allocating guest
    /// memory.
    /// </summary>
    /// <param name="value">Typed scalar input whose payload will be checked at invocation.</param>
    private EntryArgument(TirValue value)
    {
        this.value = value;
        type = value.Type;
    }

    /// <summary>
    /// Retain the caller-provided homogeneous element sequence and its declared type; the
    /// invocation later validates and snapshots it before guest allocation.
    /// </summary>
    /// <param name="elementType">Declared element type, including for an empty array.</param>
    /// <param name="elements">Caller-owned sequence to snapshot later.</param>
    private EntryArgument(TirType elementType, IReadOnlyList<TirValue> elements)
    {
        type = TirType.Buffer(elementType);
        this.elements = elements;
    }

    /// <summary>
    /// Wrap a caller-provided typed value as an entry argument; validation of its type and
    /// payload is deferred to invocation.
    /// </summary>
    /// <param name="value">Typed scalar input; no coercion is performed here.</param>
    /// <returns>An entry argument wrapping the supplied value.</returns>
    public static EntryArgument FromValue(TirValue value) => new(value);

    /// <summary>Declare an array input without allocating a copy yet. Empty
    /// arrays retain elementType. Changes made before invocation are observed;
    /// the interpreter never writes to the caller's sequence.</summary>
    /// <param name="elementType">Declared TIR array element type.</param>
    /// <param name="elements">Non-null caller-owned sequence, which must remain stable during invocation preparation.</param>
    /// <returns>A buffer entry argument retaining the declared type and sequence.</returns>
    /// <exception cref="ArgumentNullException">The sequence is null.</exception>
    public static EntryArgument FromArray(TirType elementType, IReadOnlyList<TirValue> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        return new(elementType, elements);
    }

    /// <summary>
    /// Declared argument type, which is a buffer type for array inputs.
    /// </summary>
    public TirType Type => type;
    /// <summary>
    /// Stored scalar value; only meaningful for non-array arguments.
    /// </summary>
    internal TirValue Value => value;
    /// <summary>
    /// Caller-provided element sequence for arrays, or null for scalar arguments.
    /// </summary>
    internal IReadOnlyList<TirValue>? Elements => elements;
}

/// <summary>Argument-stage failure, distinct from traps during program execution.
/// Indices are zero-based; a missing index denotes a whole-invocation error.</summary>
/// <param name="code">Machine-readable construction diagnostic code.</param>
/// <param name="message">Human-readable description of the input error.</param>
/// <param name="argumentIndex">Zero-based argument index, or null for a whole-invocation failure.</param>
/// <param name="elementIndex">Zero-based element index, or null when not an array-element failure.</param>
public sealed class EntryArgumentException(string code, string message, int? argumentIndex = null, int? elementIndex = null)
    : ArgumentException($"{code}: {message}")
{
    /// <summary>
    /// Machine-readable input construction error code.
    /// </summary>
    public string Code { get; } = code;
    /// <summary>
    /// Constant construction-stage label, distinct from execution.
    /// </summary>
    public string Stage => "construction";
    /// <summary>
    /// Zero-based affected argument index, if known.
    /// </summary>
    public int? ArgumentIndex { get; } = argumentIndex;
    /// <summary>
    /// Zero-based affected array element index, if applicable.
    /// </summary>
    public int? ElementIndex { get; } = elementIndex;
}

/// <summary>
/// Reference interpreter entry-binding helper. Preflight input types and all argument budgets
/// before constructing runtime values.
/// </summary>
internal static class EntryBinding
{
    /// <summary>
    /// Validate argument arity, type, contents and aggregate resource requirements against
    /// the entry signature, then allocate/populate fresh runtime buffers and scalar values.
    /// </summary>
    /// <param name="signature">Validated entry block parameter signature in argument order.</param>
    /// <param name="arguments">Caller-provided typed values or array sequences.</param>
    /// <param name="memory">Run-local memory state into which fresh buffers are allocated only after preflight.</param>
    /// <param name="maxCells">Aggregate input-array cell limit.</param>
    /// <param name="maxAllocations">Aggregate input-array allocation limit, including empty arrays.</param>
    /// <param name="maxTextScalars">Aggregate Unicode scalar budget across text inputs and array elements.</param>
    /// <returns>Runtime arguments in signature order, with independent array buffers.</returns>
    /// <exception cref="EntryArgumentException">Argument arity, type, payload or configured resource limit is invalid.</exception>
    internal static RuntimeValue[] Prepare(IReadOnlyList<BlockParameter> signature,
        IReadOnlyList<EntryArgument> arguments, MemoryState memory,
        long maxCells, long maxAllocations, long maxTextScalars)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Count != signature.Count)
            throw new EntryArgumentException("ArgumentCount", $"Expected {signature.Count} arguments, received {arguments.Count}.");
        if (signature.Count == 0) return Array.Empty<RuntimeValue>();
        // Count is bounded by the validated signature, not an arbitrary caller list.
        // Concurrent mutation by callers while snapshotting is unsupported.
        var snapshot = new EntryArgument[signature.Count];
        for (int i = 0; i < snapshot.Length; i++) snapshot[i] = arguments[i];
        var result = new RuntimeValue[snapshot.Length];
        TirValue[]?[] arrays = new TirValue[snapshot.Length][];
        long remaining = maxTextScalars;
        long remainingCells = maxCells;
        long remainingAllocations = maxAllocations;
        for (int i = 0; i < result.Length; i++)
        {
            var argument = snapshot[i];
            var expected = signature[i].Type;
            if (argument is null)
                throw new EntryArgumentException("ArgumentType", $"Argument {i} is null.", i);
            if ((argument.Elements is not null) != (expected.Kind == "buf") ||
                (argument.Elements is not null && argument.Type != expected))
                throw new EntryArgumentException("ArgumentType", $"Argument {i}: Expected {expected}, received {argument.Type?.ToString() ?? "<missing type>"} or incompatible argument kind.", i);
            if (argument.Elements is not { } elements)
            {
                result[i] = CheckValue(expected, argument.Value, i, null, ref remaining);
                continue;
            }
            int length = elements.Count;
            // Check aggregate limits before allocating a snapshot or reading any
            // elements of this argument. Empty arrays still consume an allocation.
            if (length < 0 || length > Array.MaxLength || length > remainingCells || remainingAllocations == 0)
                throw new EntryArgumentException("ArgumentLimit", $"Argument {i}: Input array exceeds the run's cell, allocation or host length limit.", i);
            remainingCells -= length;
            remainingAllocations--;
            var copy = new TirValue[length];
            for (int j = 0; j < length; j++)
                copy[j] = CheckValue(expected.ElementType!, elements[j], i, j, ref remaining);
            arrays[i] = copy;
        }
        // All arguments have passed validation. Allocate independent buffers in
        // the same MemoryState the interpreter will use for body allocations.
        // Actual host allocation faults remain infrastructure failures.
        for (int i = 0; i < result.Length; i++)
        {
            if (arrays[i] is not { } copy) continue;
            var buffer = memory.Allocate(signature[i].Type, copy.Length);
            Array.Copy(copy, buffer.Buffer!.Cells, copy.Length);
            result[i] = buffer;
        }
        return result;
    }

    // Shared scalar/array-element validation. Never infer or coerce types.
    /// <summary>
    /// Validate a single scalar argument or array element without coercing its declared type or
    /// payload.
    /// </summary>
    /// <param name="expected">Exact TIR type required by the entry signature.</param>
    /// <param name="value">Supplied typed value to validate.</param>
    /// <param name="index">Zero-based argument index for diagnostic attribution.</param>
    /// <param name="elementIndex">Zero-based array element index, or null for a scalar argument.</param>
    /// <param name="remainingTextScalars">Remaining aggregate text budget; decremented by validated Unicode scalar count on successful text input.</param>
    /// <returns>Original validated value, without rounding or conversion.</returns>
    /// <exception cref="EntryArgumentException">Incorrect type, value range, noncanonical representation, invalid Unicode or exhausted text budget.</exception>
    internal static TirValue CheckValue(TirType expected, TirValue value, int index, int? elementIndex, ref long remainingTextScalars)
    {
        var where = elementIndex is int e ? $"Argument {index}, element {e}" : $"Argument {index}";
        // Produce a validation error with the currently checked argument and optional array
        // element location.
        EntryArgumentException Error(string code, string message) => new(code, $"{where}: {message}", index, elementIndex);
        if (value.Complex is not null || expected.IsComplex || value.Type != expected || !expected.IsValue)
            throw Error("ArgumentType", $"Expected {expected}, received {value.Type?.ToString() ?? "<missing type>"}.");
        if (expected.IsScalar)
        {
            if (value.Float is not null || value.Text is not null)
                throw Error("ArgumentType", "Integer or bool argument has an incompatible payload.");
            if (value.Number < expected.MinValue || value.Number > expected.MaxValue)
                throw Error("ArgumentRange", $"Value does not fit {expected}.");
            return value;
        }
        if (expected.IsFloat)
        {
            if (value.Text is not null || value.Float is not { } f || f.Format != expected.FloatFormat)
                throw Error("ArgumentType", "Missing or mismatched float payload.");
            TernaryFloat canonical;
            try
            {
                canonical = f.Kind switch
                {
                    FloatKind.Finite => TernaryFloat.Finite(f.Format, f.Significand, f.Exponent),
                    FloatKind.PositiveInfinity => TernaryFloat.PositiveInfinity(f.Format),
                    FloatKind.NegativeInfinity => TernaryFloat.NegativeInfinity(f.Format),
                    FloatKind.NaN => TernaryFloat.NaN(f.Format),
                    _ => throw new ArgumentException("Unknown float kind.")
                };
            }
            catch (ArgumentException)
            {
                throw Error("ArgumentType", "Invalid float representation.");
            }
            if (!value.Equals(TirValue.FromFloat(expected, canonical)))
                throw Error("ArgumentType", "Noncanonical float representation.");
            return value; // Preserve the original exact payload, without rounding.
        }
        if (value.Float is not null || value.Text is not { } text)
            throw Error("ArgumentType", "Missing or incompatible text payload.");
        long count = 0;
        for (int offset = 0; offset < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(offset), out _, out int consumed) != OperationStatus.Done)
                throw Error("ArgumentType", "Text contains invalid Unicode.");
            offset += consumed;
            count++;
            if (count > remainingTextScalars)
                throw Error("ArgumentLimit", "Combined input text scalar budget exceeded.");
        }
        if (expected == TirType.Char && count != 1)
            throw Error("ArgumentRange", "A char requires exactly one Unicode scalar.");
        if (!value.Equals(TirValue.FromText(expected, text)))
            throw Error("ArgumentType", "Noncanonical text representation.");
        remainingTextScalars -= count;
        return value;
    }
}
