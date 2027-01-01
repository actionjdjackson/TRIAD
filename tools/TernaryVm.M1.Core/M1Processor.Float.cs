using Triad.Float;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Independent M1 scalar F27 execution using the canonical float representation and reference
/// arithmetic.
/// </summary>
internal sealed partial class M1Processor
{
    /// <summary>
    /// Read a non-owning register and decode its specified float format, returning an
    /// encoding trap rather than normalizing malformed data.
    /// </summary>
    /// <param name="c">Scheduled guest context.</param>
    /// <param name="register">Decoded register index containing a packed F27 scalar.</param>
    /// <param name="format">Supported format ID for decoding the word.</param>
    /// <param name="value">Receives canonical float on success; null on rejection.</param>
    /// <returns>Success or access-denied/invalid-float-encoding status.</returns>
    private static M1ExecutionStatus ReadFloat(Context c, int register, int format, out TernaryFloat? value)
    {
        value = null;
        var status = ReadNumeric(c, register, out long word);
        if (status != M1ExecutionStatus.Success) return status;
        return M1FloatCodec.TryDecode(word, format, out value)
            ? M1ExecutionStatus.Success : M1ExecutionStatus.InvalidFloatEncoding;
    }

    // M1 host-reference arithmetic is exact rational, not binary floating-point
    // or a claim of modeled digit work. The existing digit ALU is an independent
    // differential control in tests, not an execution-time dependency.
    /// <summary>
    /// Execute decoded M1 float operations with the exact-rational host-reference
    /// implementation, validating encodings before writing numeric results.
    /// </summary>
    /// <param name="c">Scheduled context with operand and destination registers.</param>
    /// <param name="op">Decoded FLOAT function, format, mode and register fields.</param>
    /// <returns>Operation status including malformed encoding, numeric authority or destination rejection.</returns>
    private static M1ExecutionStatus ExecuteFloat(Context c, M1Instruction op)
    {
        var function = op.FloatFunction;
        var format = M1FloatCodec.Format(op.FormatId);
        var mode = (TieMode)op.Mode;
        if (function == M1FloatFunction.FromInteger)
        {
            var read = ReadNumeric(c, op.A, out long n);
            if (read != M1ExecutionStatus.Success) return read;
            return WriteNumeric(c, op.D, M1FloatCodec.Encode(FloatRounder.Round(Rational.FromInteger(n), format, mode)));
        }

        int sourceFormat = function == M1FloatFunction.ConvertFormat ? 1 - op.FormatId : op.FormatId;
        var status = ReadFloat(c, op.A, sourceFormat, out var left);
        if (status != M1ExecutionStatus.Success) return status;
        var a = left!;
        if (function == M1FloatFunction.Check) return M1ExecutionStatus.Success;
        if (M1Instruction.IsFloatBinary(function))
        {
            status = ReadFloat(c, op.B, op.FormatId, out var right);
            if (status != M1ExecutionStatus.Success) return status;
            var b = right!;
            if (function == M1FloatFunction.Compare)
                return WriteNumeric(c, op.D, FloatCompare(a, b, op.Mode) ? 1 : 0);
            var result = function switch
            {
                M1FloatFunction.Add => FloatArithmetic.Add(a, b, mode),
                M1FloatFunction.Subtract => FloatArithmetic.Subtract(a, b, mode),
                M1FloatFunction.Multiply => FloatArithmetic.Multiply(a, b, mode),
                M1FloatFunction.Divide => FloatArithmetic.Divide(a, b, mode),
                _ => throw new InvalidOperationException("Unreachable float binary function.")
            };
            return WriteNumeric(c, op.D, M1FloatCodec.Encode(result));
        }

        switch (function)
        {
            case M1FloatFunction.Negate:
                return WriteNumeric(c, op.D, M1FloatCodec.Encode(a.Kind switch
                {
                    FloatKind.NaN => a,
                    FloatKind.PositiveInfinity => TernaryFloat.NegativeInfinity(format),
                    FloatKind.NegativeInfinity => TernaryFloat.PositiveInfinity(format),
                    _ => TernaryFloat.Finite(format, -a.Significand, a.Exponent)
                }));
            case M1FloatFunction.ConvertFormat:
                return WriteNumeric(c, op.D, M1FloatCodec.Encode(a.Kind switch
                {
                    FloatKind.NaN => TernaryFloat.NaN(format),
                    FloatKind.PositiveInfinity => TernaryFloat.PositiveInfinity(format),
                    FloatKind.NegativeInfinity => TernaryFloat.NegativeInfinity(format),
                    _ => FloatRounder.Round(a.ToExactRational(), format, mode)
                }));
            case M1FloatFunction.ToInteger:
                if (a.Kind != FloatKind.Finite) return M1ExecutionStatus.InvalidFloatConversion;
                var q = a.ToExactRational();
                var number = q.Numerator / q.Denominator;
                if (number < -M1LocalHandle.MaximumWord || number > M1LocalHandle.MaximumWord)
                    return M1ExecutionStatus.ArithmeticOverflow;
                return WriteNumeric(c, op.D, (long)number);
            case M1FloatFunction.Classify:
                bool yes = op.Mode switch
                {
                    0 => a.Kind == FloatKind.NaN,
                    1 => a.Kind is FloatKind.PositiveInfinity or FloatKind.NegativeInfinity,
                    2 => a.Kind == FloatKind.Finite,
                    3 => a.IsZero,
                    4 => a.IsNormal,
                    5 => a.IsSubnormal,
                    _ => throw new InvalidOperationException("Unreachable float class.")
                };
                return WriteNumeric(c, op.D, yes ? 1 : 0);
            default:
                throw new InvalidOperationException("Unreachable decoded float function.");
        }
    }

    /// <summary>
    /// Evaluate the requested floating-point predicate, including unordered and NaN rules, as
    /// a Boolean result.
    /// </summary>
    /// <param name="a">First decoded float operand.</param>
    /// <param name="b">Second decoded float operand.</param>
    /// <param name="mode">Predicate selector 0–7 for equality, inequality, order relations, ordered or unordered.</param>
    /// <returns>True when the selected relation holds, including the specified NaN behavior.</returns>
    private static bool FloatCompare(TernaryFloat a, TernaryFloat b, int mode)
    {
        int? cmp = a.Kind == FloatKind.NaN || b.Kind == FloatKind.NaN ? null :
            a.Kind == b.Kind && a.Kind != FloatKind.Finite ? 0 :
            a.Kind == FloatKind.NegativeInfinity || b.Kind == FloatKind.PositiveInfinity ? -1 :
            a.Kind == FloatKind.PositiveInfinity || b.Kind == FloatKind.NegativeInfinity ? 1 :
            a.ToExactRational().CompareTo(b.ToExactRational());
        return mode switch
        {
            0 => cmp == 0, 1 => cmp != 0, 2 => cmp < 0, 3 => cmp <= 0,
            4 => cmp > 0, 5 => cmp >= 0, 6 => cmp.HasValue, 7 => !cmp.HasValue,
            _ => throw new InvalidOperationException("Unreachable float predicate.")
        };
    }
}
