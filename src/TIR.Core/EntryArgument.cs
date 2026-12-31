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
    private EntryArgument(TirValue value)
    {
        this.value = value;
        type = value.Type;
    }

    /// <summary>
    /// Retain the caller-provided homogeneous element sequence and its declared type; the
    /// invocation later validates and snapshots it before guest allocation.
    /// </summary>
    private EntryArgument(TirType elementType, IReadOnlyList<TirValue> elements)
    {
        type = TirType.Buffer(elementType);
        this.elements = elements;
    }

    /// <summary>
    /// Wrap a caller-provided typed value as an entry argument; validation of its type and
    /// payload is deferred to invocation.
    /// </summary>
    public static EntryArgument FromValue(TirValue value) => new(value);

    /// <summary>Declare an array input without allocating a copy yet. Empty
    /// arrays retain elementType. Changes made before invocation are observed;
    /// the interpreter never writes to the caller's sequence.</summary>
    public static EntryArgument FromArray(TirType elementType, IReadOnlyList<TirValue> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        return new(elementType, elements);
    }

    public TirType Type => type;
    internal TirValue Value => value;
    internal IReadOnlyList<TirValue>? Elements => elements;
}

/// <summary>Argument-stage failure, distinct from traps during program execution.
/// Indices are zero-based; a missing index denotes a whole-invocation error.</summary>
public sealed class EntryArgumentException(string code, string message, int? argumentIndex = null, int? elementIndex = null)
    : ArgumentException($"{code}: {message}")
{
    public string Code { get; } = code;
    public string Stage => "construction";
    public int? ArgumentIndex { get; } = argumentIndex;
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
