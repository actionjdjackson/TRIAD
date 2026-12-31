using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Triad.Float;

namespace Triad.Tir.Text;

/// <summary>Optional decimal/JSON transport for the logical typed entry API.
/// Does not compile or execute a program. The interpreter independently validates
/// the resulting arguments and allocates the invocation-owned buffers.</summary>
public static class EntryArgumentText
{
    public const int MaxNumericTokenChars = 32_768;
    // Bound JSON DOM allocation independently of logical cell/text limits.
    public const int MaxJsonTokenChars = 16_777_216;

    /// <summary>
    /// Parse host-provided argument tokens against the validated entry signature, applying
    /// cell, allocation and Unicode scalar input budgets before execution.
    /// </summary>
    public static IReadOnlyList<EntryArgument> Parse(ValidatedProgram program,
        IReadOnlyList<string> tokens, long maxCells = 1_000_000,
        long maxAllocations = 10_000, long maxTextScalars = 1_000_000)
    {
        ArgumentNullException.ThrowIfNull(program);
        return ParseSignature(program.EntryParameters, tokens, maxCells, maxAllocations, maxTextScalars);
    }

    /// <summary>Decode transport against an already compiled, trusted signature.
    /// The NativeAOT executable uses its own emitted signature without reconstructing TIR.</summary>
    public static IReadOnlyList<EntryArgument> ParseSignature(IReadOnlyList<BlockParameter> signature,
        IReadOnlyList<string> tokens, long maxCells = 1_000_000,
        long maxAllocations = 10_000, long maxTextScalars = 1_000_000)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCells);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAllocations);
        ArgumentOutOfRangeException.ThrowIfNegative(maxTextScalars);
        if (tokens.Count != signature.Count)
            throw new EntryArgumentException("ArgumentCount", $"Expected {signature.Count} arguments, received {tokens.Count}.");
        var result = new EntryArgument[signature.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var type = signature[i].Type;
            string raw = tokens[i];
            if (raw is null) throw Error("ArgumentParse", "Missing text token.", i);
            if (type.Kind != "buf")
            {
                result[i] = EntryArgument.FromValue(ParseValue(type, raw, i, null, ref maxTextScalars));
                continue;
            }
            if (maxAllocations == 0 || raw.Length > MaxJsonTokenChars)
                throw Error("ArgumentLimit", "Input array exceeds allocation or JSON transport limit.", i);
            if (!TextLiterals.IsValid(raw)) throw Error("ArgumentParse", "Invalid Unicode in JSON transport.", i);
            JsonDocument doc;
            try { doc = JsonDocument.Parse(raw); }
            catch (JsonException) { throw Error("ArgumentParse", "Expected a strict JSON array.", i); }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Array)
                    throw Error("ArgumentType", "Expected a JSON array.", i);
                int length = root.GetArrayLength();
                if (length > maxCells || length > Array.MaxLength)
                    throw Error("ArgumentLimit", "Input array exceeds remaining cell or host length limit.", i);
                maxCells -= length;
                maxAllocations--;
                var elementType = type.ElementType!;
                var values = new TirValue[length];
                int j = 0;
                foreach (var element in root.EnumerateArray())
                {
                    string token = JsonToken(elementType, element, i, j);
                    values[j] = ParseValue(elementType, token, i, j, ref maxTextScalars);
                    j++;
                }
                result[i] = EntryArgument.FromArray(elementType, values);
            }
        }
        return Array.AsReadOnly(result);
    }

    /// <summary>
    /// Construct an indexed entry-input diagnostic that identifies the argument and, for
    /// arrays, the failing element.
    /// </summary>
    private static EntryArgumentException Error(string code, string message, int i, int? j = null) =>
        new(code, j is int index ? $"Argument {i}, element {index}: {message}" : $"Argument {i}: {message}", i, j);

    /// <summary>
    /// Translate a JSON array element into the scalar token expected for its declared TIR
    /// type; reject mismatched JSON kinds.
    /// </summary>
    private static string JsonToken(TirType type, JsonElement value, int i, int j)
    {
        if (type == TirType.Bool && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return value.GetRawText();
        if ((type.IsNumeric || type.IsFloat) && value.ValueKind == JsonValueKind.Number)
            return value.GetRawText();
        if ((type.IsText || type.IsFloat) && value.ValueKind == JsonValueKind.String)
        {
            // JsonDocument validates JSON syntax, but do not rely on a decoder's
            // treatment of unpaired escaped surrogates. Check the raw lexeme.
            var raw = value.GetRawText();
            if (!ValidEscapedSurrogates(raw))
                throw Error("ArgumentParse", "Unpaired JSON Unicode surrogate.", i, j);
            string decoded;
            try { decoded = value.GetString()!; }
            catch (InvalidOperationException) { throw Error("ArgumentParse", "Invalid JSON string encoding.", i, j); }
            if (type.IsText || decoded is "nan" or "+inf" or "-inf") return decoded;
        }
        throw Error("ArgumentType", $"Expected a JSON element matching {type}.", i, j);
    }

    /// <summary>
    /// Check escaped UTF-16 surrogate pairs in JSON text before decoding so malformed escapes
    /// cannot silently become replacement characters.
    /// </summary>
    private static bool ValidEscapedSurrogates(string raw)
    {
        for (int i = 1; i < raw.Length - 1; i++)
        {
            if (raw[i] != '\\') continue;
            if (raw[++i] != 'u') continue; // Includes escaped backslash.
            if (!ReadHex(raw, i + 1, out char c)) return false;
            i += 4;
            if (char.IsLowSurrogate(c)) return false;
            if (!char.IsHighSurrogate(c)) continue;
            if (i + 6 >= raw.Length || raw[i + 1] != '\\' || raw[i + 2] != 'u' ||
                !ReadHex(raw, i + 3, out char low) || !char.IsLowSurrogate(low)) return false;
            i += 6;
        }
        return true;
    }

    /// <summary>
    /// Read one four-hex-digit Unicode escape without accepting malformed or truncated input.
    /// </summary>
    private static bool ReadHex(string raw, int start, out char value)
    {
        value = default;
        if (start + 4 > raw.Length || !ushort.TryParse(raw.AsSpan(start, 4),
            NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort parsed)) return false;
        value = (char)parsed;
        return true;
    }

    /// <summary>
    /// Recognize the accepted invariant-culture numeric token grammar, optionally permitting
    /// a fractional point.
    /// </summary>
    private static bool IsNumber(string raw, bool allowPoint)
    {
        int start = raw.Length > 0 && raw[0] is '+' or '-' ? 1 : 0;
        bool digit = false, point = false;
        for (int i = start; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c is >= '0' and <= '9') digit = true;
            else if (allowPoint && !point && c == '.') point = true;
            else return false;
        }
        return digit;
    }

    /// <summary>
    /// Parse one typed scalar input, including checked numeric ranges and float rounding;
    /// account for remaining text scalars and attach argument/element diagnostics.
    /// </summary>
    private static TirValue ParseValue(TirType type, string raw, int i, int? j, ref long remainingText)
    {
        if (type.IsText)
        {
            if (!TextLiterals.IsValid(raw)) throw Error("ArgumentParse", "Invalid Unicode text.", i, j);
            long count = 0;
            foreach (var rune in raw.EnumerateRunes()) count++;
            if (type == TirType.Char && count != 1)
                throw Error("ArgumentRange", "A char requires exactly one Unicode scalar.", i, j);
            if (count > remainingText) throw Error("ArgumentLimit", "Combined input text scalar budget exceeded.", i, j);
            remainingText -= count;
            return TirValue.FromText(type, raw);
        }
        if (type == TirType.Bool)
        {
            if (raw is not ("true" or "false")) throw Error("ArgumentParse", "Expected true or false.", i, j);
            return TirValue.Create(type, raw == "true" ? 1 : 0);
        }
        if (raw.Length > MaxNumericTokenChars) throw Error("ArgumentLimit", "Numeric transport token too long.", i, j);
        try
        {
            if (type.IsNumeric)
            {
                if (!IsNumber(raw, false)) throw Error("ArgumentParse", "Expected an ASCII signed integer.", i, j);
                return TirValue.Create(type, BigInteger.Parse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
            }
            if (type.IsFloat)
            {
                var f = type.FloatFormat;
                if (raw == "nan") return TirValue.FromFloat(type, TernaryFloat.NaN(f));
                if (raw == "+inf") return TirValue.FromFloat(type, TernaryFloat.PositiveInfinity(f));
                if (raw == "-inf") return TirValue.FromFloat(type, TernaryFloat.NegativeInfinity(f));
                if (!IsNumber(raw, true)) throw Error("ArgumentParse", "Expected a fixed-point decimal or nan, +inf, -inf.", i, j);
                return EntryValueFactory.FromRational(type, DecimalRational.Parse(raw));
            }
        }
        catch (OverflowException) { throw Error("ArgumentRange", $"Input value does not fit {type}.", i, j); }
        catch (FormatException) { throw Error("ArgumentParse", $"Invalid numeric input for {type}.", i, j); }
        throw Error("ArgumentType", $"Unsupported input type {type}.", i, j);
    }
}
