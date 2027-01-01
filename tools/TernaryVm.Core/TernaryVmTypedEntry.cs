using System.Globalization;
using System.Numerics;
using Triad.Float;
using Triad.Text;
using System.Text;
using System.Text.Json;

namespace Triad.TernaryVm;

/// <summary>Typed monitor v1, extended with text and typed array tags. Uses the existing extended service encoding.
/// r2 = type tag; r0 = canonical word on success; r1 = 0 OK, 1 parse, 2 range, 3 limit.
/// A failed read never updates r0. No dependency on TIR or the compiler.</summary>
public static class TernaryVmTypedEntry
{
    public const int ReadSelector = 4 * 729 + 1;
    public const int MaxNumericTokenChars = 32_768;
    public const int CharTag = 3;
    public const int StringTag = 4;
    // The same wire bound as numeric tokens; actual string capacity is lower
    // and is enforced by the shared VM heap, including descriptors.
    public const int MaxTextTokenChars = 32_768;
    public const int WriteRangeSelector = ReadSelector + 1;
    private const int FloatTag = TernaryVmFloatCodec.PrecisionTag;
    private const int RangeTag = TernaryVmFloatCodec.RangeTag;
    /// <summary>
    /// Recognize type tags supported by the typed-input monitor service.
    /// </summary>
    /// <param name="tag">Candidate scalar or text request tag.</param>
    /// <returns>True for the registered bool, trit, char, string, float and integer tags.</returns>
    internal static bool IsSupportedTag(long tag) => tag is 1 or 2 or CharTag or StringTag or FloatTag or RangeTag or >= 101 and <= 127;

    // Array request tags are separate from the stored element tags. Existing
    // scalar/text request values and buffer descriptors are unchanged.
    public const int ArrayTagBase = 20000;
    public const int MaxArrayTokenChars = 32_768;
    /// <summary>
    /// Identify tags representing supported input arrays.
    /// </summary>
    /// <param name="tag">Candidate typed monitor array request tag including the array tag base.</param>
    /// <returns>True for a supported array request, not a stored descriptor tag.</returns>
    internal static bool IsArrayTag(long tag) => tag - ArrayTagBase is 1 or 2 or CharTag or StringTag or FloatTag or RangeTag or >= 101 and <= 127;

    // JsonDocument parses UTF-8 internally; reject malformed raw UTF-16 before
    // it can be replaced during transcoding. Escaped surrogates are checked
    // separately by ParseText using the original JSON literal spelling.
    /// <summary>
    /// Check raw UTF-16 for valid Unicode scalar sequences before JSON parsing can substitute
    /// malformed characters.
    /// </summary>
    /// <param name="value">Host token text.</param>
    /// <returns>True when every UTF-16 sequence decodes to a scalar.</returns>
    private static bool ValidRawUnicode(string value)
    {
        for (int i = 0; i < value.Length;)
        {
            if (Rune.DecodeFromUtf16(value.AsSpan(i), out _, out int consumed) != System.Buffers.OperationStatus.Done)
                return false;
            i += consumed;
        }
        return true;
    }

    /// <summary>
    /// Parse a string-array input token into individually encoded UTF-9T values or return a
    /// status.
    /// </summary>
    /// <param name="token">JSON array token containing string literals, subject to wire length and RAM limits.</param>
    /// <param name="strings">Receives all UTF-9T encoded strings on success, null otherwise.</param>
    /// <returns>Status zero on success, one malformed token or three capacity/size limit.</returns>
    internal static int ParseStringArray(string? token, out PackedTernaryText[]? strings)
    {
        strings = null;
        if (token is null) return 1;
        if (token.Length > MaxArrayTokenChars) return 3;
        if (!ValidRawUnicode(token)) return 1;
        try
        {
            using var document = JsonDocument.Parse(token, new JsonDocumentOptions { MaxDepth = 2 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return 1;
            int length = root.GetArrayLength();
            if (length > TernaryVmMachine.RamWordCount - 2) return 3;
            var result = new PackedTernaryText[length];
            int i = 0;
            long totalWords = length + 2;
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) return 1;
                int status = ParseText(StringTag, item.GetRawText(), out var packed, out _);
                if (status != 0) return status;
                totalWords += 3 + packed!.Words.Length;
                result[i++] = packed!;
            }
            if (totalWords > TernaryVmMachine.RamWordCount) return 3;
            strings = result;
            return 0;
        }
        catch (JsonException) { return 1; }
        catch (InvalidOperationException) { return 1; }
        catch (ArgumentException) { return 1; }
    }

    /// <summary>
    /// Parse a typed array token and validate each element before exposing encoded words.
    /// </summary>
    /// <param name="elementTag">Requested scalar element tag without array request base; strings use ParseStringArray.</param>
    /// <param name="token">JSON array token for the requested type.</param>
    /// <param name="words">Receives canonical words on success; null on failure.</param>
    /// <returns>Status zero success, one invalid token/type, two range, three size limit.</returns>
    internal static int ParseArray(long elementTag, string? token, out TritNumber[]? words)
    {
        words = null;
        if (token is null) return 1;
        if (token.Length > MaxArrayTokenChars) return 3;
        if (!IsArrayTag(elementTag + ArrayTagBase) || elementTag == StringTag || !ValidRawUnicode(token)) return 1;
        try
        {
            using var document = JsonDocument.Parse(token, new JsonDocumentOptions { MaxDepth = 2 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return 1;
            int length = root.GetArrayLength();
            // No guest allocation or per-element host storage for impossible lengths.
            if (length > TernaryVmMachine.RamWordCount - 2) return 3;
            var result = new TritNumber[length];
            int i = 0;
            foreach (var item in root.EnumerateArray())
            {
                if (elementTag == CharTag)
                {
                    if (item.ValueKind != JsonValueKind.String) return 1;
                    int textStatus = ParseText(CharTag, item.GetRawText(), out _, out var scalar);
                    if (textStatus != 0) return textStatus;
                    result[i++] = scalar!;
                    continue;
                }
                string raw;
                if (elementTag == 1 && item.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    raw = item.GetRawText();
                else if (elementTag != 1 && item.ValueKind == JsonValueKind.Number)
                    raw = item.GetRawText();
                else if (TernaryVmFloatCodec.IsFloatTag(elementTag) && item.ValueKind == JsonValueKind.String)
                {
                    raw = item.GetString()!;
                    if (raw is not ("nan" or "+inf" or "-inf")) return 1;
                }
                else return 1;
                int status = Parse(elementTag, raw, out var word);
                if (status != 0) return status;
                result[i++] = word!;
            }
            words = result;
            return 0;
        }
        catch (JsonException) { return 1; }
        catch (InvalidOperationException) { return 1; }
        catch (ArgumentException) { return 1; }
    }

    /// <summary>
    /// Parse a scalar input token according to its type tag, returning the service's status
    /// code.
    /// </summary>
    /// <param name="tag">Scalar type request tag: bool, trit, integer width or registered float.</param>
    /// <param name="token">Complete numeric or Boolean token, or null on missing input.</param>
    /// <param name="word">Receives canonical VM word on success; callers must ignore it on failure.</param>
    /// <returns>Zero success, one invalid token/type, two range overflow or three wire length limit.</returns>
    internal static int Parse(long tag, string? token, out TritNumber? word)
    {
        word = null;
        if (token is null || token.Length == 0) return 1;
        if (token.Length > MaxNumericTokenChars) return 3;
        if (tag == 1)
        {
            if (token is not ("true" or "false")) return 1;
            word = TernaryVmInteger.FromInt64(token == "true" ? 1 : 0);
            return 0;
        }
        try
        {
            if (TernaryVmFloatCodec.IsFloatTag(tag))
            {
                int formatId = TernaryVmFloatCodec.IdForTag(tag);
                var format = TernaryVmFloatCodec.ReferenceFormat(formatId);
                TernaryFloat value;
                if (token == "nan") value = TernaryFloat.NaN(format);
                else if (token == "+inf") value = TernaryFloat.PositiveInfinity(format);
                else if (token == "-inf") value = TernaryFloat.NegativeInfinity(format);
                else
                {
                    if (!IsNumber(token, true)) return 1;
                    value = FloatEntryConversion.FromRational(format, DecimalRational.Parse(token));
                }
                // Same canonical word layout as the VM's existing float constants.
                word = TernaryVmFloatCodec.EncodeReference(value);
                _ = TernaryVmFloatCodec.Decode(word, formatId);
                return 0;
            }
            if (!IsSupportedTag(tag) || tag is CharTag or StringTag) return 1;
            if (!IsNumber(token, false)) return 1;
            var n = BigInteger.Parse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            long max = TernaryVmInteger.MaximumForWidth(tag == 2 ? 1 : (int)tag - 100);
            if (n < -max || n > max) return 2;
            word = TernaryVmInteger.FromInt64((long)n);
            return 0;
        }
        catch (OverflowException) { return 2; }
        catch (FormatException) { return 1; }
    }

    // Strict single JSON string token, without normalization or replacement
    // of malformed surrogate pairs. Decoding by UTF-16 code unit here lets
    // the existing UTF-9T codec validate the complete scalar sequence.
    /// <summary>
    /// Parse a single strict JSON string, preserving Unicode scalar validity and enforcing char
    /// cardinality for char requests.
    /// </summary>
    /// <param name="tag">Char or string request tag.</param>
    /// <param name="token">Complete quoted JSON token including escape sequences.</param>
    /// <param name="encoded">Receives UTF-9T text for successful string input.</param>
    /// <param name="scalar">Receives canonical integer Unicode scalar for successful char input.</param>
    /// <returns>Zero success, one malformed token/type, two wrong char cardinality or three wire length limit.</returns>
    internal static int ParseText(long tag, string? token, out PackedTernaryText? encoded, out TritNumber? scalar)
    {
        encoded = null;
        scalar = null;
        if (token is null || token.Length < 2) return 1;
        if (token.Length > MaxTextTokenChars) return 3;
        if (token[0] != '"' || token[^1] != '"') return 1;
        var text = new StringBuilder(token.Length - 2);
        for (int i = 1; i < token.Length - 1; i++)
        {
            char c = token[i];
            if (c == '"' || c < ' ') return 1;
            if (c == '\\')
            {
                if (++i >= token.Length - 1) return 1;
                c = token[i];
                switch (c)
                {
                    case '"': case '\\': case '/': break;
                    case 'b': c = '\b'; break;
                    case 'f': c = '\f'; break;
                    case 'n': c = '\n'; break;
                    case 'r': c = '\r'; break;
                    case 't': c = '\t'; break;
                    case 'u':
                        if (i + 4 >= token.Length - 1) return 1;
                        int value = 0;
                        for (int j = 0; j < 4; j++)
                        {
                            char h = token[++i];
                            int digit = h is >= '0' and <= '9' ? h - '0' :
                                h is >= 'a' and <= 'f' ? h - 'a' + 10 :
                                h is >= 'A' and <= 'F' ? h - 'A' + 10 : -1;
                            if (digit < 0) return 1;
                            value = value * 16 + digit;
                        }
                        c = (char)value; break;
                    default: return 1;
                }
            }
            text.Append(c);
        }
        string decoded = text.ToString();
        try
        {
            var packed = Utf9TEncoding.Instance.Encode(decoded);
            if (tag == CharTag)
            {
                if (packed.ScalarCount != 1) return 2;
                scalar = TernaryVmInteger.FromInt64(char.ConvertToUtf32(decoded, 0));
            }
            else if (tag == StringTag) encoded = packed;
            else return 1;
            return 0;
        }
        catch (FormatException) { return 1; }
    }

    /// <summary>
    /// Check the strict numeric token syntax, permitting a decimal point only when requested.
    /// </summary>
    /// <param name="raw">Nonempty token, optionally beginning with plus or minus.</param>
    /// <param name="allowPoint">Whether a single decimal point is permitted.</param>
    /// <returns>True only for allowed characters with at least one digit; exponent syntax is not accepted.</returns>
    private static bool IsNumber(string raw, bool allowPoint)
    {
        int start = raw[0] is '+' or '-' ? 1 : 0;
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
}
