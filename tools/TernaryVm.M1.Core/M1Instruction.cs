namespace Triad.TernaryVm.M1;

// Existing integer and scalar FLOAT instruction encodings, independently decoded by M1.
// No reference to a legacy executor, instruction codec or register bank.
/// <summary>
/// Primary opcode namespace supported by the independent M1 instruction decoder.
/// </summary>
internal enum M1Opcode
{
    Halt = 1, LoadImmediate, Move, Add, AddImmediate, Subtract, Negate, Multiply,
    Divide, Remainder, MultiplyByThree, Compare, Field, Branch, BranchZero,
    BranchNegative, BranchPositive, Load, Store, CheckWidth, AdjustStack,
    LoadStack, StoreStack, SystemCall, Trap, Float
}

/// <summary>
/// Identifiers for the independently decoded M1 scalar FLOAT suboperations.
/// </summary>
internal enum M1FloatFunction
{
    Add = 1, Subtract, Multiply, Divide, Negate, Compare, Classify,
    FromInteger, ToInteger, Check, ConvertFormat
}

/// <summary>
/// Decoded M1 instruction fields; a successful decoder result carries only the applicable
/// registers, immediates and function selectors.
/// </summary>
/// <param name="Opcode">Decoded primary operation.</param>
/// <param name="D">Destination or opcode-specific register index.</param>
/// <param name="A">First source register index.</param>
/// <param name="B">Second source register index for binary operations.</param>
/// <param name="Immediate">Opcode-specific signed operand or selector.</param>
/// <param name="FieldFunction">Signed extract or insert field selector.</param>
/// <param name="Start">Starting trit index of a field operation.</param>
/// <param name="Width">Size in trits of a field operation.</param>
/// <param name="FloatFunction">Scalar FLOAT operation selector.</param>
/// <param name="Mode">Operation-specific rounding, comparison or classification selector.</param>
/// <param name="FormatId">Supported scalar FLOAT encoding format identifier.</param>
internal readonly record struct M1Instruction(M1Opcode Opcode, int D = 0, int A = 0, int B = 0,
    long Immediate = 0, int FieldFunction = 0, int Start = 0, int Width = 0,
    M1FloatFunction FloatFunction = default, int Mode = 0, int FormatId = 0)
{
    /// <summary>
    /// Decompose a signed integer into balanced digits in most-significant-first order using
    /// carry adjustment for remainder magnitude two.
    /// </summary>
    /// <param name="word">Signed input integer to decompose; caller ensures it fits the selected width.</param>
    /// <param name="digits">Destination span whose length sets the width; written most-significant-first.</param>
    internal static void Digits(long word, Span<sbyte> digits)
    {
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            long rem = word % 3;
            word /= 3;
            if (rem == 2) { rem = -1; word++; }
            if (rem == -2) { rem = 1; word--; }
            digits[i] = (sbyte)rem;
        }
    }

    /// <summary>
    /// Reconstruct a signed integer from most-significant-first balanced digits.
    /// </summary>
    /// <param name="digits">Most-significant-first balanced digits in the caller's supported width.</param>
    /// <returns>Signed value reconstructed by repeated multiply by three and addition.</returns>
    internal static long Value(ReadOnlySpan<sbyte> digits)
    {
        long word = 0;
        foreach (int digit in digits) word = 3 * word + digit;
        return word;
    }

    /// <summary>
    /// Compute the maximum positive signed value representable in the requested trit width.
    /// </summary>
    /// <param name="width">Supported balanced trit width.</param>
    /// <returns>Maximum positive value of that width.</returns>
    internal static long Maximum(int width)
    {
        long max = 0;
        for (int i = 0; i < width; i++) max = 3 * max + 1;
        return max;
    }

    /// <summary>
    /// Translate a two-trit register encoding into the architectural index from zero through
    /// eight.
    /// </summary>
    /// <param name="digits">Two-trit register field in most-significant-first order.</param>
    /// <returns>Architectural register index from zero through eight.</returns>
    private static int Register(ReadOnlySpan<sbyte> digits) => (int)Value(digits) + 4;
    /// <summary>
    /// Test that a reserved instruction field is entirely zero.
    /// </summary>
    /// <param name="digits">Reserved trit field to examine.</param>
    /// <returns>True when every digit, if any, equals zero.</returns>
    private static bool Zero(ReadOnlySpan<sbyte> digits) => !digits.ContainsAnyExcept((sbyte)0);

    /// <summary>
    /// Decode a signed 27-trit M1 word by opcode, rejecting invalid reserved trits and
    /// out-of-range field selectors.
    /// </summary>
    /// <param name="word">Signed raw instruction word.</param>
    /// <param name="instruction">Decoded instruction on success; default on rejection.</param>
    /// <returns>Success, invalid opcode or invalid encoding as appropriate.</returns>
    internal static M1ExecutionStatus Decode(long word, out M1Instruction instruction)
    {
        instruction = default;
        if (word < -M1LocalHandle.MaximumWord || word > M1LocalHandle.MaximumWord)
            return M1ExecutionStatus.InvalidEncoding;
        Span<sbyte> t = stackalloc sbyte[27];
        Digits(word, t);
        var op = (M1Opcode)(Value(t[..3]) + 13);
        int d = Register(t[3..5]), a = Register(t[5..7]), b = Register(t[7..9]);
        switch (op)
        {
            case M1Opcode.Halt:
                if (!Zero(t[3..])) return M1ExecutionStatus.InvalidEncoding;
                instruction = new(op);
                break;
            case M1Opcode.LoadImmediate:
            case M1Opcode.CheckWidth:
            case M1Opcode.LoadStack:
            case M1Opcode.StoreStack:
                instruction = new(op, d, Immediate: Value(t[5..]));
                break;
            case M1Opcode.Move:
            case M1Opcode.Negate:
            case M1Opcode.MultiplyByThree:
                if (!Zero(t[7..])) return M1ExecutionStatus.InvalidEncoding;
                instruction = new(op, d, a);
                break;
            case M1Opcode.Add:
            case M1Opcode.Subtract:
            case M1Opcode.Multiply:
            case M1Opcode.Divide:
            case M1Opcode.Remainder:
            case M1Opcode.Compare:
                if (!Zero(t[9..])) return M1ExecutionStatus.InvalidEncoding;
                instruction = new(op, d, a, b);
                break;
            case M1Opcode.AddImmediate:
            case M1Opcode.Load:
            case M1Opcode.Store:
                instruction = new(op, d, a, Immediate: Value(t[7..]));
                break;
            case M1Opcode.Field:
                if (t[3] == 0) return M1ExecutionStatus.InvalidOpcode;
                int start = (int)Value(t[8..11]) + 13, width = (int)Value(t[11..14]) + 14;
                if (!Zero(t[14..]) || start < 0 || start >= 27 || width < 1 || width > 27 - start)
                    return M1ExecutionStatus.InvalidEncoding;
                instruction = new(op, Register(t[4..6]), Register(t[6..8]),
                    FieldFunction: t[3], Start: start, Width: width);
                break;
            case M1Opcode.Branch:
            case M1Opcode.AdjustStack:
            case M1Opcode.Trap:
                instruction = new(op, Immediate: Value(t[3..]));
                break;
            case M1Opcode.BranchZero:
            case M1Opcode.BranchNegative:
            case M1Opcode.BranchPositive:
                instruction = new(op, A: d, Immediate: Value(t[5..]));
                break;
            case M1Opcode.SystemCall:
                long service = Value(t[3..5]) + 9 * t[5];
                if (!Zero(t[6..]) || (t[5] != 0 && service is < 5 or > 13))
                    return M1ExecutionStatus.InvalidEncoding;
                instruction = new(op, Immediate: service);
                break;
            case M1Opcode.Float:
                return DecodeFloat(t, out instruction);
            default:
                return M1ExecutionStatus.InvalidOpcode;
        }
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Decode a FLOAT suboperation, validating format, mode and unused operand fields for its
    /// function.
    /// </summary>
    /// <param name="t">Complete 27-trit instruction in most-significant-first order.</param>
    /// <param name="instruction">Decoded FLOAT instruction on success; default on rejection.</param>
    /// <returns>Success, invalid opcode or invalid encoding as appropriate.</returns>
    private static M1ExecutionStatus DecodeFloat(ReadOnlySpan<sbyte> t, out M1Instruction instruction)
    {
        instruction = default;
        int id = (int)Value(t[3..6]) + 13;
        if (id is < 1 or > 11) return M1ExecutionStatus.InvalidOpcode;
        var function = (M1FloatFunction)id;
        int format = t[14], mode = (int)Value(t[12..14]) + 4;
        bool binary = IsFloatBinary(function);
        int maxMode = function switch
        {
            M1FloatFunction.Add or M1FloatFunction.Subtract or M1FloatFunction.Multiply or
                M1FloatFunction.Divide or M1FloatFunction.FromInteger or M1FloatFunction.ConvertFormat => 1,
            M1FloatFunction.Compare => 7,
            M1FloatFunction.Classify => 5,
            _ => 0
        };
        if (!Zero(t[15..]) || format is not (0 or 1) || mode < 0 || mode > maxMode ||
            (!binary && !Zero(t[10..12])) ||
            (function == M1FloatFunction.Check && !Zero(t[6..8])))
            return M1ExecutionStatus.InvalidEncoding;
        instruction = new(M1Opcode.Float, function == M1FloatFunction.Check ? 0 : Register(t[6..8]),
            Register(t[8..10]), binary ? Register(t[10..12]) : 0,
            FloatFunction: function, Mode: mode, FormatId: format);
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Identify FLOAT functions that consume both source registers.
    /// </summary>
    /// <param name="function">Decoded FLOAT operation selector.</param>
    /// <returns>True for add, subtract, multiply, divide and compare.</returns>
    internal static bool IsFloatBinary(M1FloatFunction function) => function is
        M1FloatFunction.Add or M1FloatFunction.Subtract or M1FloatFunction.Multiply or
        M1FloatFunction.Divide or M1FloatFunction.Compare;
}
