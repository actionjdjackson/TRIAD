using System.Globalization;

namespace Triad.TernaryVm;

public sealed class TernaryVmAssembler
{
    public TernaryVmImage Assemble(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var parsedLines = new List<ParsedLine>();
        int address = 0;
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
                int instructionCount = GetInstructionCount(parsed);
                if (instructionCount > TernaryVmMachine.RamWordCount - address)
                    throw Error(lineNumber, $"Program exceeds the {TernaryVmMachine.RamWordCount}-word image limit.");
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

        TernaryVmImageCodec.ValidateBranchTargets(words);
        return new TernaryVmImage(words);
    }

    private static void Emit(ParsedLine line, IReadOnlyDictionary<string, int> labels, List<TritNumber> words)
    {
        string[] operands = line.Operands;
        TernaryVmInstruction instruction;
        switch (line.Mnemonic)
        {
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

    private static long ParseBranchOffset(ParsedLine line, string token, IReadOnlyDictionary<string, int> labels)
    {
        if (labels.TryGetValue(token, out int target))
            return (long)target - (line.Address + 1);
        return ParseInt64(line, token);
    }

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

    private static int ParseRegister(ParsedLine line, string token)
    {
        if (token.Length < 2 || (token[0] is not ('r' or 'R')) ||
            !int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int register) ||
            register is < 0 or >= TernaryVmMachine.RegisterCount)
            throw Error(line.LineNumber, $"Invalid register '{token}'; expected r0 through r8.");
        return register;
    }

    private static long ParseInt64(ParsedLine line, string token)
    {
        if (!long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value))
            throw Error(line.LineNumber, $"Invalid signed decimal integer '{token}'.");
        return value;
    }

    private static int DecodeTrit(char digit) => digit switch
    {
        '-' => -1,
        '0' => 0,
        '+' => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(digit))
    };

    private static void Add(TernaryVmInstruction instruction, List<TritNumber> words) =>
        words.Add(TernaryVmInstructionCodec.Encode(instruction));

    private static void RequireCount(ParsedLine line, int expected)
    {
        if (line.Operands.Length != expected)
            throw Error(line.LineNumber, $"{line.Mnemonic} expects {expected} operand(s), but received {line.Operands.Length}.");
    }

    private static string StripComment(string line)
    {
        int commentStart = line.IndexOf(';');
        return commentStart < 0 ? line : line[..commentStart];
    }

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

    private static bool IsLabel(string value)
    {
        if (value.Length == 0 || !(char.IsAsciiLetter(value[0]) || value[0] == '_'))
            return false;
        for (int i = 1; i < value.Length; i++)
            if (!char.IsAsciiLetterOrDigit(value[i]) && value[i] != '_')
                return false;
        return true;
    }

    private static FormatException Error(int line, string message, Exception? inner = null) =>
        new($"Line {line}: {message}", inner);

    private sealed record ParsedLine(int LineNumber, int Address, string Mnemonic, string[] Operands);
}
