using System.Globalization;

namespace Triad.TernaryVm;

/// <summary>
/// Assembles the legacy and expanded VM instruction language into versioned ternary images
/// with resolved labels.
/// </summary>
public sealed class TernaryVmAssembler
{
    /// <summary>
    /// Parse source lines, compute label addresses and emit the encoded instruction image.
    /// </summary>
    public TernaryVmImage Assemble(string source, int? imageVersion = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (imageVersion is not (null or 1 or 2 or 3 or 4 or 5 or 6))
            throw new ArgumentOutOfRangeException(nameof(imageVersion), "Supported image versions are 1, 2, 3, 4, 5 and 6.");
        var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var parsedLines = new List<ParsedLine>();
        int address = 0;
        bool usesFloat = false, usesField = false, usesRange = false;
        using var reader = new StringReader(source);

        string? text;
        int lineNumber = 0;
        while ((text = reader.ReadLine()) is not null)
        {
            lineNumber++;
            string line = StripComment(text).Trim();
            if (line.Length == 0)
                continue;

            try
            {
                if (TryReadLabel(ref line, out string? label))
                {
                    if (!labels.TryAdd(label, address))
                        throw Error(lineNumber, $"Duplicate label '{label}'.");
                    if (line.Length == 0)
                        continue;
                }

                string[] tokens = line.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (tokens.Length == 0)
                    continue;

                var parsed = new ParsedLine(lineNumber, address, tokens[0].ToUpperInvariant(), tokens[1..]);
                if (FloatFunction(parsed.Mnemonic) is { } function && TernaryVmInstructionCodec.IsComplexFunction(function) && imageVersion != 6)
                    throw Error(lineNumber, "Complex FLOAT instructions require explicit image version 6.");
                if (parsed.Mnemonic is "TEXTRACT" or "TINSERT")
                {
                    usesField = true;
                    if (imageVersion is 1 or 2) throw Error(lineNumber, "Trit-field instructions require image version 3.");
                }
                if (parsed.Mnemonic.EndsWith(".R", StringComparison.Ordinal) || parsed.Mnemonic == "FCVT")
                {
                    if (parsed.Mnemonic != "FLI.R" && FloatFunction(parsed.Mnemonic) is null)
                        throw Error(lineNumber, "Unknown range-format mnemonic.");
                    usesRange = true;
                    if (imageVersion is 1 or 2 or 3) throw Error(lineNumber, "Multiple float formats require image version 4.");
                }
                if (parsed.Mnemonic is "FLI" or "FLI.R" || FloatFunction(parsed.Mnemonic) is not null ||
                    (parsed.Mnemonic == "SYS" && parsed.Operands.Length == 1 && ParseInt64(parsed, parsed.Operands[0]) is >= 4 and <= 13))
                {
                    usesFloat = true;
                    if (imageVersion == 1) throw Error(lineNumber, "Float instructions and extended monitor services require image version 2.");
                }
                if (parsed.Mnemonic is "FLI" or "FLI.R")
                    parsed = parsed with { Mnemonic = "LI", Operands = [parsed.Operands.Length > 0 ? parsed.Operands[0] : "",
                        FloatLiteral(parsed).ToString(CultureInfo.InvariantCulture)] };
                int instructionCount = GetInstructionCount(parsed);
                if (instructionCount > TernaryVmImage.MaximumWords(imageVersion ?? 1) - address)
                    throw Error(lineNumber, $"Program exceeds the {TernaryVmImage.MaximumWords(imageVersion ?? 1)}-word image limit.");
                parsedLines.Add(parsed);
                address += instructionCount;
            }
            catch (FormatException exception) when (!exception.Message.StartsWith($"Line {lineNumber}:", StringComparison.Ordinal))
            {
                throw Error(lineNumber, exception.Message, exception);
            }
            catch (OverflowException exception)
            {
                throw Error(lineNumber, "Constant is outside the signed ti<27> range.", exception);
            }
        }

        if (address == 0)
            throw new FormatException("Assembly source contains no instructions.");

        var words = new List<TritNumber>(address);
        foreach (ParsedLine parsed in parsedLines)
        {
            try
            {
                Emit(parsed, labels, words);
            }
            catch (FormatException exception) when (!exception.Message.StartsWith($"Line {parsed.LineNumber}:", StringComparison.Ordinal))
            {
                throw Error(parsed.LineNumber, exception.Message, exception);
            }
            catch (ArgumentException exception)
            {
                throw Error(parsed.LineNumber, exception.Message, exception);
            }
        }

        int version = imageVersion ?? (usesRange ? 4 : usesField ? 3 : usesFloat ? 2 : 1);
        TernaryVmImageCodec.ValidateBranchTargets(words, version);
        return new TernaryVmImage(words, version: version);
    }

    /// <summary>
    /// Translate a parsed mnemonic and operands into encoded words, resolving relative
    /// branches.
    /// </summary>
    private static void Emit(ParsedLine line, IReadOnlyDictionary<string, int> labels, List<TritNumber> words)
    {
        string[] operands = line.Operands;
        TernaryVmInstruction instruction;
        if (FloatFunction(line.Mnemonic) is { } function)
        {
            EmitFloat(line, function, words);
            return;
        }
        switch (line.Mnemonic)
        {
            case "TEXTRACT":
            case "TINSERT":
                RequireCount(line, 4);
                long start = ParseInt64(line, operands[2]), width = ParseInt64(line, operands[3]);
                if (start < 0 || start >= 27 || width < 1 || width > 27 - start)
                    throw Error(line.LineNumber, "Invalid trit-field range; start is 0..26 and width is 1..(27-start).");
                instruction = new(TernaryVmOpcode.Field, ParseRegister(line, operands[0]), ParseRegister(line, operands[1]),
                    FieldFunction: line.Mnemonic == "TEXTRACT" ? TernaryVmFieldFunction.Extract : TernaryVmFieldFunction.Insert,
                    FieldStart: (int)start, FieldWidth: (int)width);
                break;
            case "HALT":
                RequireCount(line, 0);
                instruction = new(TernaryVmOpcode.Halt);
                Add(instruction, words);
                return;
            case "LI":
                RequireCount(line, 2);
                EmitLoadImmediate(line, ParseRegister(line, operands[0]), ParseInt64(line, operands[1]), words);
                return;
            case "MOV":
                RequireCount(line, 2);
                instruction = new(TernaryVmOpcode.Move, ParseRegister(line, operands[0]), ParseRegister(line, operands[1]));
                break;
            case "ADD":
            case "SUB":
            case "MUL":
            case "DIV":
            case "REM":
            case "CMP":
                RequireCount(line, 3);
                instruction = new(
                    ParseOpcode(line.Mnemonic),
                    ParseRegister(line, operands[0]),
                    ParseRegister(line, operands[1]),
                    ParseRegister(line, operands[2]));
                break;
            case "ADDI":
                RequireCount(line, 3);
                instruction = new(
                    TernaryVmOpcode.AddImmediate,
                    ParseRegister(line, operands[0]),
                    ParseRegister(line, operands[1]),
                    Immediate: ParseInt64(line, operands[2]));
                break;
            case "NEG":
            case "MUL3":
                RequireCount(line, 2);
                instruction = new(
                    line.Mnemonic == "NEG" ? TernaryVmOpcode.Negate : TernaryVmOpcode.MultiplyByThree,
                    ParseRegister(line, operands[0]),
                    ParseRegister(line, operands[1]));
                break;
            case "BR":
                RequireCount(line, 1);
                instruction = new(TernaryVmOpcode.Branch, Immediate: ParseBranchOffset(line, operands[0], labels));
                break;
            case "BRZ":
            case "BRN":
            case "BRP":
                RequireCount(line, 2);
                instruction = new(
                    line.Mnemonic switch
                    {
                        "BRZ" => TernaryVmOpcode.BranchZero,
                        "BRN" => TernaryVmOpcode.BranchNegative,
                        _ => TernaryVmOpcode.BranchPositive
                    },
                    SourceA: ParseRegister(line, operands[0]),
                    Immediate: ParseBranchOffset(line, operands[1], labels));
                break;
            case "LD":
            case "ST":
                RequireCount(line, 3);
                instruction = new(
                    line.Mnemonic == "LD" ? TernaryVmOpcode.Load : TernaryVmOpcode.Store,
                    ParseRegister(line, operands[0]),
                    ParseRegister(line, operands[1]),
                    Immediate: ParseInt64(line, operands[2]));
                break;
            case "CHK":
                RequireCount(line, 2);
                instruction = new(
                    TernaryVmOpcode.CheckWidth,
                    ParseRegister(line, operands[0]),
                    Immediate: ParseInt64(line, operands[1]));
                break;
            case "ADJSP":
                RequireCount(line, 1);
                instruction = new(TernaryVmOpcode.AdjustStack, Immediate: ParseInt64(line, operands[0]));
                break;
            case "LDSP":
            case "STSP":
                RequireCount(line, 2);
                instruction = new(
                    line.Mnemonic == "LDSP" ? TernaryVmOpcode.LoadStack : TernaryVmOpcode.StoreStack,
                    ParseRegister(line, operands[0]),
                    Immediate: ParseInt64(line, operands[1]));
                break;
            case "SYS":
                RequireCount(line, 1);
                instruction = new(TernaryVmOpcode.SystemCall, Immediate: ParseInt64(line, operands[0]));
                break;
            case "TRAP":
                RequireCount(line, 1);
                instruction = new(TernaryVmOpcode.Trap, Immediate: ParseInt64(line, operands[0]));
                break;
            default:
                throw Error(line.LineNumber, $"Unknown mnemonic '{line.Mnemonic}'.");
        }

        Add(instruction, words);
    }

    /// <summary>
    /// Recognize a mnemonic belonging to the VM's floating-point or complex instruction
    /// family.
    /// </summary>
    private static TernaryVmFloatFunction? FloatFunction(string mnemonic) => (mnemonic.EndsWith(".R", StringComparison.Ordinal) ? mnemonic[..^2] : mnemonic) switch
    {
        "FADD" => TernaryVmFloatFunction.Add, "FSUB" => TernaryVmFloatFunction.Subtract,
        "FMUL" => TernaryVmFloatFunction.Multiply, "FDIV" => TernaryVmFloatFunction.Divide,
        "FNEG" => TernaryVmFloatFunction.Negate, "FCMP" => TernaryVmFloatFunction.Compare,
        "FCLASS" => TernaryVmFloatFunction.Classify, "ITOF" => TernaryVmFloatFunction.FromInteger,
        "FCVT" => TernaryVmFloatFunction.ConvertFormat,
        "FTOI" => TernaryVmFloatFunction.ToInteger, "FCHK" => TernaryVmFloatFunction.Check,
        "CADD" => TernaryVmFloatFunction.ComplexAdd, "CSUB" => TernaryVmFloatFunction.ComplexSubtract,
        "CMUL" => TernaryVmFloatFunction.ComplexMultiply, "CDIV" => TernaryVmFloatFunction.ComplexDivide,
        "CNEG" => TernaryVmFloatFunction.ComplexNegate, "CCONJ" => TernaryVmFloatFunction.ComplexConjugate,
        "CABS2" => TernaryVmFloatFunction.ComplexAbsSquared, "CCMP" => TernaryVmFloatFunction.ComplexCompare,
        _ => null
    };

    /// <summary>
    /// Resolve a named operation mode or report a line-specific operand error.
    /// </summary>
    private static int NamedMode(ParsedLine line, string value, params string[] names)
    {
        int mode = Array.FindIndex(names, n => string.Equals(value, n, StringComparison.OrdinalIgnoreCase));
        if (mode < 0) throw Error(line.LineNumber, $"Invalid {line.Mnemonic} mode '{value}'.");
        return mode;
    }

    /// <summary>
    /// Parse float-family operands and mode fields and emit the selected instruction.
    /// </summary>
    private static void EmitFloat(ParsedLine line, TernaryVmFloatFunction function, List<TritNumber> words)
    {
        var operands = line.Operands;
        bool binary = TernaryVmInstructionCodec.FloatBinary(function);
        int count = function == TernaryVmFloatFunction.Check ? 1 : binary ? 4 :
            function is TernaryVmFloatFunction.FromInteger or TernaryVmFloatFunction.Classify or TernaryVmFloatFunction.ConvertFormat or TernaryVmFloatFunction.ComplexAbsSquared ? 3 : 2;
        RequireCount(line, count);
        int mode = function switch
        {
            TernaryVmFloatFunction.Add or TernaryVmFloatFunction.Subtract or TernaryVmFloatFunction.Multiply or
            TernaryVmFloatFunction.Divide or TernaryVmFloatFunction.FromInteger or TernaryVmFloatFunction.ConvertFormat or
            TernaryVmFloatFunction.ComplexAdd or TernaryVmFloatFunction.ComplexSubtract or
            TernaryVmFloatFunction.ComplexMultiply or TernaryVmFloatFunction.ComplexDivide or TernaryVmFloatFunction.ComplexAbsSquared =>
                NamedMode(line, operands[^1], "EvenRank", "TowardZero"),
            TernaryVmFloatFunction.ComplexCompare => NamedMode(line, operands[^1], "equal", "notEqual"),
            TernaryVmFloatFunction.Compare =>
                NamedMode(line, operands[^1], "equal", "notEqual", "less", "lessEqual", "greater", "greaterEqual", "ordered", "unordered"),
            TernaryVmFloatFunction.Classify =>
                NamedMode(line, operands[^1], "nan", "infinity", "finite", "zero", "normal", "subnormal"),
            _ => 0
        };
        int destination = function == TernaryVmFloatFunction.Check ? 0 : ParseRegister(line, operands[0]);
        int source = ParseRegister(line, operands[function == TernaryVmFloatFunction.Check ? 0 : 1]);
        int sourceB = binary ? ParseRegister(line, operands[2]) : 0;
        if (TernaryVmInstructionCodec.IsComplexFunction(function) &&
            (!TernaryVmInstructionCodec.IsPairBase(source) || binary && !TernaryVmInstructionCodec.IsPairBase(sourceB) ||
             TernaryVmInstructionCodec.HasPairDestination(function) && !TernaryVmInstructionCodec.IsPairBase(destination)))
            throw Error(line.LineNumber, "Complex register pair bases must be r0, r2, r4 or r6.");
        Add(new(TernaryVmOpcode.Float, destination, source,
            sourceB, FloatFunction: function, Mode: mode,
            FloatFormatId: line.Mnemonic.EndsWith(".R", StringComparison.Ordinal) ? 1 : 0), words);
    }

    /// <summary>
    /// Parse and encode an assembly floating-point literal.
    /// </summary>
    private static long FloatLiteral(ParsedLine line)
    {
        if (line.Operands.Length is not (2 or 3)) throw Error(line.LineNumber, "FLI expects a register, literal, and explicit rounding for finite values.");
        string token = line.Operands[1];
        var format = TernaryVmFloatCodec.ReferenceFormat(line.Mnemonic == "FLI.R" ? 1 : 0);
        Triad.Float.TernaryFloat value;
        if (token.ToLowerInvariant() is "nan" or "+inf" or "-inf")
        {
            RequireCount(line, 2);
            value = token.ToLowerInvariant() switch
            {
                "nan" => Triad.Float.TernaryFloat.NaN(format),
                "+inf" => Triad.Float.TernaryFloat.PositiveInfinity(format),
                _ => Triad.Float.TernaryFloat.NegativeInfinity(format)
            };
        }
        else
        {
            RequireCount(line, 3);
            int mode = NamedMode(line, line.Operands[2], "EvenRank", "TowardZero");
            if (token.Length > 1024 || !System.Text.RegularExpressions.Regex.IsMatch(token,
                @"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                throw Error(line.LineNumber, "Invalid decimal/scientific float literal (maximum 1024 characters).");
            string[] pieces = token.Split(['e', 'E']);
            int exponent = 0;
            if (pieces.Length == 2 && (!int.TryParse(pieces[1], NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out exponent) || exponent is < -4096 or > 4096))
                throw Error(line.LineNumber, "Float literal exponent must be -4096..4096.");
            int dot = pieces[0].IndexOf('.');
            int fractional = dot < 0 ? 0 : pieces[0].Length - dot - 1;
            var numerator = System.Numerics.BigInteger.Parse(pieces[0].Replace(".", ""), CultureInfo.InvariantCulture);
            int scale = exponent - fractional;
            var rational = scale >= 0
                ? new Triad.Float.Rational(numerator * System.Numerics.BigInteger.Pow(10, scale), 1)
                : new Triad.Float.Rational(numerator, System.Numerics.BigInteger.Pow(10, -scale));
            value = Triad.Float.FloatRounder.Round(rational, format, (Triad.Float.TieMode)mode);
        }
        return checked((long)(value.Exponent * System.Numerics.BigInteger.Pow(3, format.P) + value.Significand));
    }

    /// <summary>
    /// Emit the instruction sequence needed to materialize a signed immediate in the
    /// destination register.
    /// </summary>
    private static void EmitLoadImmediate(ParsedLine line, int destination, long value, List<TritNumber> words)
    {
        long immediateMaximum = TernaryVmInteger.MaximumForWidth(22);
        if (value >= -immediateMaximum && value <= immediateMaximum)
        {
            Add(new(TernaryVmOpcode.LoadImmediate, destination, Immediate: value), words);
            return;
        }

        string digits = TernaryVmInteger.FromInt64(value).ToString();
        int firstNonzero = 0;
        while (firstNonzero < digits.Length - 1 && digits[firstNonzero] == '0')
            firstNonzero++;
        int firstDigit = DecodeTrit(digits[firstNonzero]);
        Add(new(TernaryVmOpcode.LoadImmediate, destination, Immediate: firstDigit), words);
        for (int i = firstNonzero + 1; i < digits.Length; i++)
        {
            Add(new(TernaryVmOpcode.MultiplyByThree, destination, destination), words);
            int digit = DecodeTrit(digits[i]);
            if (digit != 0)
                Add(new(TernaryVmOpcode.AddImmediate, destination, destination, Immediate: digit), words);
        }
    }

    /// <summary>
    /// Determine the number of encoded words needed by a parsed line for label resolution.
    /// </summary>
    private static int GetInstructionCount(ParsedLine line)
    {
        if (line.Mnemonic != "LI")
            return 1;
        RequireCount(line, 2);
        long value = ParseInt64(line, line.Operands[1]);
        long immediateMaximum = TernaryVmInteger.MaximumForWidth(22);
        if (value >= -immediateMaximum && value <= immediateMaximum)
            return 1;

        string digits = TernaryVmInteger.FromInt64(value).ToString();
        int firstNonzero = 0;
        while (firstNonzero < digits.Length - 1 && digits[firstNonzero] == '0')
            firstNonzero++;
        int count = 1;
        for (int i = firstNonzero + 1; i < digits.Length; i++)
            count += digits[i] == '0' ? 1 : 2;
        return count;
    }

    /// <summary>
    /// Resolve a label or numeric operand into a PC-relative branch displacement.
    /// </summary>
    private static long ParseBranchOffset(ParsedLine line, string token, IReadOnlyDictionary<string, int> labels)
    {
        if (labels.TryGetValue(token, out int target))
            return (long)target - (line.Address + 1);
        return ParseInt64(line, token);
    }

    /// <summary>
    /// Map a textual mnemonic to its VM opcode.
    /// </summary>
    private static TernaryVmOpcode ParseOpcode(string mnemonic) => mnemonic switch
    {
        "ADD" => TernaryVmOpcode.Add,
        "SUB" => TernaryVmOpcode.Subtract,
        "MUL" => TernaryVmOpcode.Multiply,
        "DIV" => TernaryVmOpcode.Divide,
        "REM" => TernaryVmOpcode.Remainder,
        "CMP" => TernaryVmOpcode.Compare,
        _ => throw new ArgumentOutOfRangeException(nameof(mnemonic))
    };

    /// <summary>
    /// Validate and decode the register operand, reporting source line errors.
    /// </summary>
    private static int ParseRegister(ParsedLine line, string token)
    {
        if (token.Length < 2 || (token[0] is not ('r' or 'R')) ||
            !int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int register) ||
            register is < 0 or >= TernaryVmMachine.RegisterCount)
            throw Error(line.LineNumber, $"Invalid register '{token}'; expected r0 through r8.");
        return register;
    }

    /// <summary>
    /// Parse a signed decimal operand as a host integer using invariant culture.
    /// </summary>
    private static long ParseInt64(ParsedLine line, string token)
    {
        if (!long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value))
            throw Error(line.LineNumber, $"Invalid signed decimal integer '{token}'.");
        return value;
    }

    /// <summary>
    /// Translate one textual balanced-ternary digit into its numerical value.
    /// </summary>
    private static int DecodeTrit(char digit) => digit switch
    {
        '-' => -1,
        '0' => 0,
        '+' => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(digit))
    };

    /// <summary>
    /// Encode and append an instruction word.
    /// </summary>
    private static void Add(TernaryVmInstruction instruction, List<TritNumber> words) =>
        words.Add(TernaryVmInstructionCodec.Encode(instruction));

    /// <summary>
    /// Enforce the expected operand count for a parsed line.
    /// </summary>
    private static void RequireCount(ParsedLine line, int expected)
    {
        if (line.Operands.Length != expected)
            throw Error(line.LineNumber, $"{line.Mnemonic} expects {expected} operand(s), but received {line.Operands.Length}.");
    }

    /// <summary>
    /// Remove assembly comment text before parsing.
    /// </summary>
    private static string StripComment(string line)
    {
        int commentStart = line.IndexOf(';');
        return commentStart < 0 ? line : line[..commentStart];
    }

    /// <summary>
    /// Consume a leading label declaration and return its name.
    /// </summary>
    private static bool TryReadLabel(ref string line, out string label)
    {
        int colon = line.IndexOf(':');
        if (colon < 0)
        {
            label = string.Empty;
            return false;
        }

        string candidate = line[..colon].Trim();
        if (!IsLabel(candidate))
            throw new FormatException($"Invalid label '{candidate}'.");
        label = candidate;
        line = line[(colon + 1)..].Trim();
        return true;
    }

    /// <summary>
    /// Validate the spelling of an assembly label.
    /// </summary>
    private static bool IsLabel(string value)
    {
        if (value.Length == 0 || !(char.IsAsciiLetter(value[0]) || value[0] == '_'))
            return false;
        for (int i = 1; i < value.Length; i++)
            if (!char.IsAsciiLetterOrDigit(value[i]) && value[i] != '_')
                return false;
        return true;
    }

    /// <summary>
    /// Create a format error with the original source line number and optional underlying
    /// exception.
    /// </summary>
    private static FormatException Error(int line, string message, Exception? inner = null) =>
        new($"Line {line}: {message}", inner);

    /// <summary>
    /// Carries a parsed instruction's source line, word address, mnemonic and operand tokens.
    /// </summary>
    private sealed record ParsedLine(int LineNumber, int Address, string Mnemonic, string[] Operands);
}
