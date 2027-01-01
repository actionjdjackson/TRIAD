namespace Triad.TernaryVm;

/// <summary>
/// Maps VM instruction records to 27-trit words and validates their versioned operand
/// encodings.
/// </summary>
public static class TernaryVmInstructionCodec
{
    public const int InstructionWidth = TernaryVmInteger.WordWidth;

    /// <summary>
    /// Encode a validated instruction, rejecting out-of-range operands and inconsistent
    /// unused fields.
    /// </summary>
    /// <param name="instruction">Instruction record with opcode, registers, immediates and applicable extension fields.</param>
    /// <returns>Encoded 27-trit instruction word. Version admission is checked by decoding.</returns>
    /// <exception cref="ArgumentException">An unused operand is populated or an encoded field does not fit.</exception>
    /// <exception cref="TernaryVmDecodeException">Float function or operand encoding is invalid.</exception>
    public static TritNumber Encode(TernaryVmInstruction instruction)
    {
        var opcode = instruction.Opcode;
        if (!Enum.IsDefined(opcode))
            throw new ArgumentOutOfRangeException(nameof(instruction), "Unknown VM opcode.");

        if (opcode != TernaryVmOpcode.Float && (instruction.FloatFunction != default || instruction.Mode != 0 || instruction.FloatFormatId != 0))
            throw new ArgumentException("Integer instruction contains float extension fields.", nameof(instruction));
        if (opcode != TernaryVmOpcode.Field && (instruction.FieldFunction != default || instruction.FieldStart != 0 || instruction.FieldWidth != 0))
            throw new ArgumentException("Instruction contains unused field operands.", nameof(instruction));
        var digits = new char[InstructionWidth];
        Array.Fill(digits, '0');
        WriteBalanced(digits, 0, 3, (int)opcode - 13);

        switch (opcode)
        {
            case TernaryVmOpcode.Field:
                EnsureUnused(instruction, true, false, nameof(instruction), registers: 2);
                if (!Enum.IsDefined(instruction.FieldFunction) || !ValidField(instruction.FieldStart, instruction.FieldWidth))
                    throw new ArgumentOutOfRangeException(nameof(instruction), "Invalid field function or range.");
                WriteBalanced(digits, 3, 1, (int)instruction.FieldFunction);
                WriteRegister(digits, 4, instruction.Destination);
                WriteRegister(digits, 6, instruction.SourceA);
                WriteBalanced(digits, 8, 3, instruction.FieldStart - 13);
                WriteBalanced(digits, 11, 3, instruction.FieldWidth - 14);
                break;
            case TernaryVmOpcode.Float:
                ValidateFloat(instruction);
                WriteBalanced(digits, 3, 3, (int)instruction.FloatFunction - 13);
                if (instruction.FloatFunction != TernaryVmFloatFunction.Check)
                    WriteRegister(digits, 6, instruction.Destination);
                WriteRegister(digits, 8, instruction.SourceA);
                if (FloatBinary(instruction.FloatFunction))
                    WriteRegister(digits, 10, instruction.SourceB);
                WriteBalanced(digits, 12, 2, instruction.Mode - 4);
                WriteBalanced(digits, 14, 1, instruction.FloatFormatId);
                break;
            case TernaryVmOpcode.Halt:
                EnsureUnused(instruction, hasRegisters: false, hasImmediate: false, nameof(instruction));
                break;
            case TernaryVmOpcode.LoadImmediate:
                EnsureUnused(instruction, hasRegisters: true, hasImmediate: true, nameof(instruction), registers: 1);
                WriteRegister(digits, 3, instruction.Destination);
                WriteBalanced(digits, 5, 22, instruction.Immediate);
                break;
            case TernaryVmOpcode.Move:
            case TernaryVmOpcode.Negate:
            case TernaryVmOpcode.MultiplyByThree:
                EnsureUnused(instruction, hasRegisters: true, hasImmediate: false, nameof(instruction), registers: 2);
                WriteRegister(digits, 3, instruction.Destination);
                WriteRegister(digits, 5, instruction.SourceA);
                break;
            case TernaryVmOpcode.Add:
            case TernaryVmOpcode.Subtract:
            case TernaryVmOpcode.Multiply:
            case TernaryVmOpcode.Divide:
            case TernaryVmOpcode.Remainder:
            case TernaryVmOpcode.Compare:
                EnsureUnused(instruction, hasRegisters: true, hasImmediate: false, nameof(instruction), registers: 3);
                WriteRegister(digits, 3, instruction.Destination);
                WriteRegister(digits, 5, instruction.SourceA);
                WriteRegister(digits, 7, instruction.SourceB);
                break;
            case TernaryVmOpcode.AddImmediate:
            case TernaryVmOpcode.Load:
            case TernaryVmOpcode.Store:
                EnsureUnused(instruction, hasRegisters: true, hasImmediate: true, nameof(instruction), registers: 2);
                WriteRegister(digits, 3, instruction.Destination);
                WriteRegister(digits, 5, instruction.SourceA);
                WriteBalanced(digits, 7, 20, instruction.Immediate);
                break;
            case TernaryVmOpcode.Branch:
            case TernaryVmOpcode.Trap:
                EnsureUnused(instruction, hasRegisters: false, hasImmediate: true, nameof(instruction));
                WriteBalanced(digits, 3, 24, instruction.Immediate);
                break;
            case TernaryVmOpcode.BranchZero:
            case TernaryVmOpcode.BranchNegative:
            case TernaryVmOpcode.BranchPositive:
                if (instruction.Destination != 0 || instruction.SourceB != 0)
                    throw new ArgumentException("Branch instruction contains an unused register operand.", nameof(instruction));
                WriteRegister(digits, 3, instruction.SourceA);
                WriteBalanced(digits, 5, 22, instruction.Immediate);
                break;
            case TernaryVmOpcode.CheckWidth:
                EnsureUnused(instruction, hasRegisters: true, hasImmediate: true, nameof(instruction), registers: 1);
                WriteRegister(digits, 3, instruction.Destination);
                WriteBalanced(digits, 5, 22, instruction.Immediate);
                break;
            case TernaryVmOpcode.AdjustStack:
                EnsureUnused(instruction, hasRegisters: false, hasImmediate: true, nameof(instruction));
                WriteBalanced(digits, 3, 24, instruction.Immediate);
                break;
            case TernaryVmOpcode.LoadStack:
            case TernaryVmOpcode.StoreStack:
                EnsureUnused(instruction, hasRegisters: true, hasImmediate: true, nameof(instruction), registers: 1);
                WriteRegister(digits, 3, instruction.Destination);
                WriteBalanced(digits, 5, 22, instruction.Immediate);
                break;
            case TernaryVmOpcode.SystemCall:
                EnsureUnused(instruction, hasRegisters: false, hasImmediate: true, nameof(instruction));
                if (instruction.Immediate is < 1 or > 13)
                    throw new ArgumentOutOfRangeException(nameof(instruction), "System call ID must be 1 through 13.");
                // Preserve the original two-trit field; use its following reserved trit as the high digit.
                long high = instruction.Immediate > 4 ? 1 : 0;
                WriteBalanced(digits, 3, 2, instruction.Immediate - 9 * high);
                WriteBalanced(digits, 5, 1, high);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(instruction), "Opcode has no encoding.");
        }

        return TritNumber.Parse(new string(digits));
    }

    /// <summary>
    /// Decode the opcode and fields, validating the instruction against the specified image
    /// version.
    /// </summary>
    /// <param name="word">Non-null 27-trit encoded instruction.</param>
    /// <param name="imageVersion">Encoding version one, two, three, four or six; expanded version five callers pass four.</param>
    /// <returns>Decoded instruction record with checked opcode and reserved fields.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Encoding version is unsupported.</exception>
    /// <exception cref="TernaryVmDecodeException">Opcode or operand encoding is invalid.</exception>
    public static TernaryVmInstruction Decode(TritNumber word, int imageVersion = 1)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (imageVersion is not (1 or 2 or 3 or 4 or 6)) throw new ArgumentOutOfRangeException(nameof(imageVersion));
        if (word.Width != InstructionWidth)
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidEncoding, "VM instruction words must contain exactly 27 trits.");

        string digits = word.ToString();
        int opcodeId = checked((int)ReadBalanced(digits, 0, 3) + 13);
        if (opcodeId == 0 || opcodeId == 13 && imageVersion < 3 || opcodeId == 26 && imageVersion == 1 || !Enum.IsDefined(typeof(TernaryVmOpcode), opcodeId))
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidOpcode, $"Invalid VM opcode ID {opcodeId}.");

        var opcode = (TernaryVmOpcode)opcodeId;
        return opcode switch
        {
            TernaryVmOpcode.Field => DecodeField(digits),
            TernaryVmOpcode.Float => DecodeFloat(digits, imageVersion),
            TernaryVmOpcode.Halt => DecodeNoOperand(opcode, digits),
            TernaryVmOpcode.LoadImmediate => DecodeRi(opcode, digits),
            TernaryVmOpcode.Move or TernaryVmOpcode.Negate or TernaryVmOpcode.MultiplyByThree =>
                DecodeR(opcode, digits),
            TernaryVmOpcode.Add or TernaryVmOpcode.Subtract or TernaryVmOpcode.Multiply or
                TernaryVmOpcode.Divide or TernaryVmOpcode.Remainder or TernaryVmOpcode.Compare =>
                DecodeRrr(opcode, digits),
            TernaryVmOpcode.AddImmediate or TernaryVmOpcode.Load or TernaryVmOpcode.Store =>
                DecodeRri(opcode, digits),
            TernaryVmOpcode.Branch or TernaryVmOpcode.Trap => DecodeB(opcode, digits),
            TernaryVmOpcode.BranchZero or TernaryVmOpcode.BranchNegative or TernaryVmOpcode.BranchPositive =>
                DecodeBr(opcode, digits),
            TernaryVmOpcode.CheckWidth => DecodeCheckWidth(opcode, digits),
            TernaryVmOpcode.AdjustStack => DecodeStackImmediate(opcode, digits),
            TernaryVmOpcode.LoadStack or TernaryVmOpcode.StoreStack => DecodeStackRegister(opcode, digits),
            TernaryVmOpcode.SystemCall => DecodeSystemCall(opcode, digits, imageVersion),
            _ => throw new TernaryVmDecodeException(TernaryVmTrap.InvalidOpcode, $"Unsupported VM opcode {opcode}.")
        };
    }

    /// <summary>
    /// Check whether a trit field's start and width fit the word.
    /// </summary>
    /// <param name="start">Zero-based least-significant trit offset within a data word.</param>
    /// <param name="width">Requested positive field width in trits.</param>
    /// <returns>True when the entire field fits in 27 trits.</returns>
    private static bool ValidField(int start, int width) =>
        start >= 0 && start < InstructionWidth && width >= 1 && width <= InstructionWidth - start;

    /// <summary>
    /// Decode the register and field operands of a field-ALU instruction.
    /// </summary>
    /// <param name="digits">Text of a 27-trit instruction word with field opcode already identified.</param>
    /// <returns>Decoded extract/insert operation with register operands, start and width.</returns>
    /// <exception cref="TernaryVmDecodeException">Function, reserved trits or field range is invalid.</exception>
    private static TernaryVmInstruction DecodeField(string digits)
    {
        var function = (TernaryVmFieldFunction)ReadBalanced(digits, 3, 1);
        if (!Enum.IsDefined(function))
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidOpcode, "Reserved trit-field function.");
        RequireZero(digits, 14, 13);
        int start = (int)ReadBalanced(digits, 8, 3) + 13;
        int width = (int)ReadBalanced(digits, 11, 3) + 14;
        if (!ValidField(start, width))
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidEncoding, "Invalid trit-field range.");
        return new(TernaryVmOpcode.Field, ReadRegister(digits, 4), ReadRegister(digits, 6),
            FieldFunction: function, FieldStart: start, FieldWidth: width);
    }

    // Canonical assembly rendering for the field extension. The VM currently
    // has no general disassembler; do not pretend to format unrelated opcodes.
    /// <summary>
    /// Render a field instruction as canonical assembly, not a general disassembler.
    /// </summary>
    /// <param name="instruction">Field instruction record to validate then format.</param>
    /// <returns>Invariant assembly text spelling the mnemonic, registers and field range.</returns>
    /// <exception cref="ArgumentException">Instruction is not a field operation.</exception>
    public static string FormatField(TernaryVmInstruction instruction)
    {
        if (instruction.Opcode != TernaryVmOpcode.Field)
            throw new ArgumentException("Expected a field instruction.", nameof(instruction));
        _ = Encode(instruction);
        string mnemonic = instruction.FieldFunction == TernaryVmFieldFunction.Extract ? "TEXTRACT" : "TINSERT";
        return FormattableString.Invariant($"{mnemonic} r{instruction.Destination}, r{instruction.SourceA}, {instruction.FieldStart}, {instruction.FieldWidth}");
    }

    /// <summary>
    /// Identify float-family operations that require a second source operand.
    /// </summary>
    /// <param name="function">Scalar or complex float function.</param>
    /// <returns>True for arithmetic/comparison functions with a second input register or pair.</returns>
    internal static bool FloatBinary(TernaryVmFloatFunction function) =>
        function is TernaryVmFloatFunction.Add or TernaryVmFloatFunction.Subtract or
            TernaryVmFloatFunction.Multiply or TernaryVmFloatFunction.Divide or TernaryVmFloatFunction.Compare or
            TernaryVmFloatFunction.ComplexAdd or TernaryVmFloatFunction.ComplexSubtract or
            TernaryVmFloatFunction.ComplexMultiply or TernaryVmFloatFunction.ComplexDivide or TernaryVmFloatFunction.ComplexCompare;

    /// <summary>
    /// Identify instruction functions operating on complex values.
    /// </summary>
    /// <param name="function">Candidate float-family function.</param>
    /// <returns>True for the contiguous registered complex function range.</returns>
    internal static bool IsComplexFunction(TernaryVmFloatFunction function) =>
        function is >= TernaryVmFloatFunction.ComplexAdd and <= TernaryVmFloatFunction.ComplexCompare;

    /// <summary>
    /// Check whether a register is an allowed base for a complex register pair.
    /// </summary>
    /// <param name="register">Register index proposed as complex pair base.</param>
    /// <returns>True for aligned r0, r2, r4 or r6.</returns>
    internal static bool IsPairBase(int register) => register is 0 or 2 or 4 or 6;

    /// <summary>
    /// Identify complex instructions that return a paired-register result.
    /// </summary>
    /// <param name="function">Candidate float-family function.</param>
    /// <returns>True for complex functions returning two adjacent words rather than a scalar comparison or squared magnitude.</returns>
    internal static bool HasPairDestination(TernaryVmFloatFunction function) =>
        IsComplexFunction(function) && function is not (TernaryVmFloatFunction.ComplexAbsSquared or TernaryVmFloatFunction.ComplexCompare);

    /// <summary>
    /// Validate the float-family function, mode, operands and register-pair restrictions.
    /// </summary>
    /// <param name="i">Float-family instruction record with candidate format, mode and operands.</param>
    /// <exception cref="TernaryVmDecodeException">Function, format, unused fields, mode or pair alignment is invalid.</exception>
    private static void ValidateFloat(TernaryVmInstruction i)
    {
        if (!Enum.IsDefined(i.FloatFunction))
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidOpcode, "Unknown float function.");
        int maximum = i.FloatFunction switch
        {
            TernaryVmFloatFunction.Add or TernaryVmFloatFunction.Subtract or
            TernaryVmFloatFunction.Multiply or TernaryVmFloatFunction.Divide or
            TernaryVmFloatFunction.FromInteger or TernaryVmFloatFunction.ConvertFormat or
            TernaryVmFloatFunction.ComplexAdd or TernaryVmFloatFunction.ComplexSubtract or
            TernaryVmFloatFunction.ComplexMultiply or TernaryVmFloatFunction.ComplexDivide or
            TernaryVmFloatFunction.ComplexAbsSquared or TernaryVmFloatFunction.ComplexCompare => 1,
            TernaryVmFloatFunction.Compare => 7,
            TernaryVmFloatFunction.Classify => 5,
            _ => 0
        };
        if (i.FloatFormatId is not (0 or 1) || i.Mode < 0 || i.Mode > maximum || i.Immediate != 0 ||
            !FloatBinary(i.FloatFunction) && i.SourceB != 0 ||
            i.FloatFunction == TernaryVmFloatFunction.Check && i.Destination != 0)
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidEncoding, "Invalid float mode or unused operand.");
        if (IsComplexFunction(i.FloatFunction) &&
            (!IsPairBase(i.SourceA) || FloatBinary(i.FloatFunction) && !IsPairBase(i.SourceB) ||
             HasPairDestination(i.FloatFunction) && !IsPairBase(i.Destination)))
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidEncoding, "Invalid aligned complex register pair.");
    }

    /// <summary>
    /// Decode a float-family instruction and enforce the version's supported operation and
    /// format rules.
    /// </summary>
    /// <param name="digits">Encoded 27-trit FLOAT instruction text.</param>
    /// <param name="imageVersion">Encoding version controlling precision/range and complex-function admission.</param>
    /// <returns>Validated scalar or complex float-family instruction record.</returns>
    private static TernaryVmInstruction DecodeFloat(string digits, int imageVersion)
    {
        var function = (TernaryVmFloatFunction)(ReadBalanced(digits, 3, 3) + 13);
        if (!Enum.IsDefined(function))
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidOpcode, "Unknown float function.");
        if (imageVersion < 4 && function == TernaryVmFloatFunction.ConvertFormat)
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidOpcode, "Float format conversion requires version 4.");
        if (imageVersion < 6 && IsComplexFunction(function))
            throw new TernaryVmDecodeException(TernaryVmTrap.InvalidOpcode, "Complex FLOAT requires version 6.");
        int formatId = 0;
        if (imageVersion < 4) RequireZero(digits, 14, 13);
        else
        {
            formatId = checked((int)ReadBalanced(digits, 14, 1));
            RequireZero(digits, 15, 12);
        }
        int destination = 0, sourceB = 0;
        if (function == TernaryVmFloatFunction.Check) RequireZero(digits, 6, 2);
        else destination = ReadRegister(digits, 6);
        if (FloatBinary(function)) sourceB = ReadRegister(digits, 10);
        else RequireZero(digits, 10, 2);
        var result = new TernaryVmInstruction(TernaryVmOpcode.Float, destination,
            ReadRegister(digits, 8), sourceB, FloatFunction: function,
            Mode: checked((int)ReadBalanced(digits, 12, 2) + 4), FloatFormatId: formatId);
        ValidateFloat(result);
        return result;
    }

    /// <summary>
    /// Decode an operandless instruction and require its remaining encoding fields to be
    /// zero.
    /// </summary>
    /// <param name="opcode">Opcode already decoded by caller.</param>
    /// <param name="digits">Encoded instruction text.</param>
    /// <returns>Operandless record; nonzero reserved fields are rejected.</returns>
    private static TernaryVmInstruction DecodeNoOperand(TernaryVmOpcode opcode, string digits)
    {
        RequireZero(digits, 3, 24);
        return new(opcode);
    }

    /// <summary>
    /// Decode a one-register instruction and validate reserved fields.
    /// </summary>
    /// <param name="opcode">Decoded move, negate or multiply-by-three opcode.</param>
    /// <param name="digits">Instruction digits containing destination and source fields.</param>
    /// <returns>Decoded record with two register operands and zero reserved fields.</returns>
    /// <remarks>The form actually contains a destination and a source register.</remarks>
    private static TernaryVmInstruction DecodeR(TernaryVmOpcode opcode, string digits)
    {
        int destination = ReadRegister(digits, 3);
        int sourceA = ReadRegister(digits, 5);
        RequireZero(digits, 7, 20);
        return new(opcode, destination, sourceA);
    }

    /// <summary>
    /// Decode an instruction with destination and two source registers.
    /// </summary>
    /// <param name="opcode">Decoded register-register arithmetic/comparison opcode.</param>
    /// <param name="digits">Instruction digits containing three register fields.</param>
    /// <returns>Decoded destination and two source register operands.</returns>
    private static TernaryVmInstruction DecodeRrr(TernaryVmOpcode opcode, string digits)
    {
        int destination = ReadRegister(digits, 3);
        int sourceA = ReadRegister(digits, 5);
        int sourceB = ReadRegister(digits, 7);
        RequireZero(digits, 9, 18);
        return new(opcode, destination, sourceA, sourceB);
    }

    /// <summary>
    /// Decode the one-register and immediate instruction form.
    /// </summary>
    /// <param name="opcode">Decoded register-immediate opcode.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <returns>Record with destination and signed 22-trit immediate.</returns>
    private static TernaryVmInstruction DecodeRi(TernaryVmOpcode opcode, string digits)
    {
        int destination = ReadRegister(digits, 3);
        long immediate = ReadBalanced(digits, 5, 22);
        return new(opcode, destination, Immediate: immediate);
    }

    /// <summary>
    /// Decode the destination, source register and immediate instruction form.
    /// </summary>
    /// <param name="opcode">Decoded opcode using two registers and a signed immediate.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <returns>Record with destination, source A and 20-trit signed immediate.</returns>
    private static TernaryVmInstruction DecodeRri(TernaryVmOpcode opcode, string digits)
    {
        int destination = ReadRegister(digits, 3);
        int sourceA = ReadRegister(digits, 5);
        long immediate = ReadBalanced(digits, 7, 20);
        return new(opcode, destination, sourceA, Immediate: immediate);
    }

    /// <summary>
    /// Decode an unconditional relative branch displacement.
    /// </summary>
    /// <param name="opcode">Decoded unconditional branch or trap opcode.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <returns>Record with signed 24-trit immediate.</returns>
    private static TernaryVmInstruction DecodeB(TernaryVmOpcode opcode, string digits) =>
        new(opcode, Immediate: ReadBalanced(digits, 3, 24));

    /// <summary>
    /// Decode a conditional branch's register and relative displacement.
    /// </summary>
    /// <param name="opcode">Decoded conditional branch opcode.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <returns>Record with tested source register and signed 22-trit displacement.</returns>
    private static TernaryVmInstruction DecodeBr(TernaryVmOpcode opcode, string digits)
    {
        int sourceA = ReadRegister(digits, 3);
        long immediate = ReadBalanced(digits, 5, 22);
        return new(opcode, SourceA: sourceA, Immediate: immediate);
    }

    /// <summary>
    /// Decode a width-check instruction and validate its width operand.
    /// </summary>
    /// <param name="opcode">Decoded width-check opcode.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <returns>Record with register and signed encoded width; execution checks the admitted width.</returns>
    /// <remarks>This helper extracts the encoded width; the executing machine performs the semantic width check.</remarks>
    private static TernaryVmInstruction DecodeCheckWidth(TernaryVmOpcode opcode, string digits)
    {
        int destination = ReadRegister(digits, 3);
        long width = ReadBalanced(digits, 5, 22);
        return new(opcode, destination, Immediate: width);
    }

    /// <summary>
    /// Decode a stack-pointer immediate adjustment.
    /// </summary>
    /// <param name="opcode">Decoded stack-adjust opcode.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <returns>Record containing signed 24-trit word adjustment.</returns>
    private static TernaryVmInstruction DecodeStackImmediate(TernaryVmOpcode opcode, string digits) =>
        new(opcode, Immediate: ReadBalanced(digits, 3, 24));

    /// <summary>
    /// Decode a stack-relative register transfer and offset.
    /// </summary>
    /// <param name="opcode">Decoded stack load or store opcode.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <returns>Record containing data register and signed 22-trit stack-relative offset.</returns>
    private static TernaryVmInstruction DecodeStackRegister(TernaryVmOpcode opcode, string digits)
    {
        int register = ReadRegister(digits, 3);
        long immediate = ReadBalanced(digits, 5, 22);
        return new(opcode, register, Immediate: immediate);
    }

    /// <summary>
    /// Decode a system-call service identifier, enforcing the image version's allowed range.
    /// </summary>
    /// <param name="opcode">Decoded SYS opcode.</param>
    /// <param name="digits">Encoded instruction digits.</param>
    /// <param name="imageVersion">Encoding version governing whether an extended service digit is admitted.</param>
    /// <returns>Record with decoded service number; dispatch checks supported services.</returns>
    /// <exception cref="TernaryVmDecodeException">Reserved fields or extension encoding are invalid.</exception>
    private static TernaryVmInstruction DecodeSystemCall(TernaryVmOpcode opcode, string digits, int imageVersion)
    {
        long serviceId = ReadBalanced(digits, 3, 2);
        if (imageVersion >= 2)
        {
            long extension = ReadBalanced(digits, 5, 1);
            serviceId += 9 * extension;
            RequireZero(digits, 6, 21);
            if (extension != 0 && serviceId is not (5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13))
                throw new TernaryVmDecodeException(TernaryVmTrap.InvalidEncoding, "Invalid extended monitor service encoding.");
        }
        else RequireZero(digits, 5, 22);
        return new(opcode, Immediate: serviceId);
    }

    /// <summary>
    /// Reject populated instruction-record fields that are not part of the current encoding
    /// form.
    /// </summary>
    /// <param name="instruction">Instruction whose unused operands are to be checked.</param>
    /// <param name="hasRegisters">Whether any register field belongs to the form.</param>
    /// <param name="hasImmediate">Whether the form includes an immediate.</param>
    /// <param name="parameterName">Parameter name for error diagnostics.</param>
    /// <param name="registers">Count of leading register fields used by the form.</param>
    /// <exception cref="ArgumentException">An unused register or immediate field is nonzero.</exception>
    private static void EnsureUnused(
        TernaryVmInstruction instruction,
        bool hasRegisters,
        bool hasImmediate,
        string parameterName,
        int registers = 0)
    {
        if ((!hasRegisters || registers < 1) && instruction.Destination != 0 ||
            (!hasRegisters || registers < 2) && instruction.SourceA != 0 ||
            (!hasRegisters || registers < 3) && instruction.SourceB != 0 ||
            !hasImmediate && instruction.Immediate != 0)
            throw new ArgumentException("Instruction contains operands not used by its opcode.", parameterName);
    }

    /// <summary>
    /// Encode a validated register number into the specified trit field.
    /// </summary>
    /// <param name="digits">Mutable encoded instruction digit array.</param>
    /// <param name="offset">Starting character index from the most-significant end.</param>
    /// <param name="register">Register index zero through eight.</param>
    /// <exception cref="ArgumentOutOfRangeException">Register index is invalid.</exception>
    private static void WriteRegister(char[] digits, int offset, int register)
    {
        if (register is < 0 or > 8)
            throw new ArgumentOutOfRangeException(nameof(register), "Register index must be between 0 and 8.");
        WriteBalanced(digits, offset, 2, register - 4);
    }

    /// <summary>
    /// Decode and validate a register number from its field.
    /// </summary>
    /// <param name="digits">Encoded instruction text.</param>
    /// <param name="offset">Starting character index of the two-trit register field.</param>
    /// <returns>Architectural register index, obtained by adding four to the signed field value.</returns>
    private static int ReadRegister(string digits, int offset) =>
        checked((int)ReadBalanced(digits, offset, 2) + 4);

    /// <summary>
    /// Encode a signed immediate into a balanced-ternary field of the given width.
    /// </summary>
    /// <param name="digits">Mutable destination digit array.</param>
    /// <param name="offset">Start character index from the most-significant end.</param>
    /// <param name="width">Number of trits in the field.</param>
    /// <param name="value">Signed host value to encode.</param>
    /// <exception cref="ArgumentOutOfRangeException">Value cannot fit the field width.</exception>
    private static void WriteBalanced(char[] digits, int offset, int width, long value)
    {
        for (int position = offset + width - 1; position >= offset; position--)
        {
            long quotient = value / 3;
            long remainder = value % 3;
            if (remainder > 1)
            {
                remainder -= 3;
                quotient++;
            }
            else if (remainder < -1)
            {
                remainder += 3;
                quotient--;
            }

            digits[position] = remainder switch
            {
                -1 => '-',
                0 => '0',
                1 => '+',
                _ => throw new InvalidOperationException("Balanced conversion produced an invalid trit.")
            };
            value = quotient;
        }

        if (value != 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Value does not fit the encoded field.");
    }

    /// <summary>
    /// Read a signed balanced-ternary field from the instruction digits.
    /// </summary>
    /// <param name="digits">Encoded instruction text.</param>
    /// <param name="offset">Start character index from the most-significant end.</param>
    /// <param name="width">Field width in trits.</param>
    /// <returns>Signed integer represented by the selected field.</returns>
    private static long ReadBalanced(string digits, int offset, int width)
    {
        long value = 0;
        for (int i = offset; i < offset + width; i++)
        {
            int digit = digits[i] switch
            {
                '-' => -1,
                '0' => 0,
                '+' => 1,
                _ => throw new TernaryVmDecodeException(TernaryVmTrap.InvalidEncoding, "Instruction contains an invalid trit.")
            };
            value = checked(value * 3 + digit);
        }
        return value;
    }

    /// <summary>
    /// Reject nonzero trits in a reserved encoding field.
    /// </summary>
    /// <param name="digits">Encoded instruction text.</param>
    /// <param name="offset">Start character index of reserved field.</param>
    /// <param name="width">Field width in trits.</param>
    /// <exception cref="TernaryVmDecodeException">A reserved trit is nonzero.</exception>
    private static void RequireZero(string digits, int offset, int width)
    {
        for (int i = offset; i < offset + width; i++)
            if (digits[i] != '0')
                throw new TernaryVmDecodeException(TernaryVmTrap.InvalidEncoding, "Reserved instruction fields must be zero.");
    }
}
