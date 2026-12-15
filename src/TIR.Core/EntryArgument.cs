using System.Buffers;
using System.Text;
using Triad.Float;

namespace Triad.Tir;

/// <summary>Closed logical input representation. IO1B1 exposes scalar/text values;
/// IO1B2 will add an owned sequence variant, not public runtime buffer handles.</summary>
public sealed class EntryArgument
{
    private readonly TirValue value;
    private EntryArgument(TirValue value) => this.value = value;
    public static EntryArgument FromValue(TirValue value) => new(value);
    public TirType Type => value.Type;
    internal TirValue Value => value;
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

internal static class EntryBinding
{
    internal static RuntimeValue[] Prepare(IReadOnlyList<BlockParameter> signature,
        IReadOnlyList<EntryArgument> arguments, long maxTextScalars)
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
        long remaining = maxTextScalars;
        for (int i = 0; i < result.Length; i++)
        {
            var argument = snapshot[i];
            if (argument is null)
                throw new EntryArgumentException("ArgumentType", $"Argument {i} is null.", i);
            result[i] = CheckValue(signature[i].Type, argument.Value, i, null, ref remaining);
        }
        return result;
    }

    // Shared with the future array-element validation path. Never infer or
    // coerce an argument type from its numeric or text representation.
    internal static TirValue CheckValue(TirType expected, TirValue value, int index, int? elementIndex, ref long remainingTextScalars)
    {
        var where = elementIndex is int e ? $"Argument {index}, element {e}" : $"Argument {index}";
        EntryArgumentException Error(string code, string message) => new(code, $"{where}: {message}", index, elementIndex);
        if (value.Type != expected || !expected.IsValue)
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
