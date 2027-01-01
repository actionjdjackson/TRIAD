namespace Triad.TernaryVm;

/// <summary>Shared v2–v5 decoded FLOAT execution, independent of VM memory and stepping.</summary>
internal static class TernaryVmFloatExecution
{
    /// <summary>
    /// Validate and execute a float-family instruction against the scalar register file,
    /// updating ALU metrics or returning a trap.
    /// </summary>
    /// <param name="instruction">Validated scalar FLOAT instruction with format, register operands and mode.</param>
    /// <param name="registers">Mutable GPR file; destination is written after decoding and calculation, except check has no result.</param>
    /// <param name="floatMetrics">Cumulative scalar ALU counters, updated with work performed even when conversion overflows.</param>
    /// <returns>Null on success, or float encoding/conversion/arithmetic trap on failure.</returns>
    internal static TernaryVmTrap? Execute(TernaryVmInstruction instruction,
        TritNumber[] registers, ref TernaryFloatAluMetrics floatMetrics)
    {
        // Capture and validate inputs before any destination update (including aliases).
        TritNumber result;
        try
        {
            var function = instruction.FloatFunction;
            int formatId = instruction.FloatFormatId;
            if (function == TernaryVmFloatFunction.FromInteger)
            {
                var converted = BalancedTernaryFloatAlu.FromInteger(registers[instruction.SourceA],
                    TernaryVmFloatCodec.GetFormat(formatId), (TernaryFloatTieMode)instruction.Mode);
                AddFloatMetrics(ref floatMetrics, converted.Metrics);
                result = TernaryVmFloatCodec.Encode(converted.Value, formatId);
            }
            else
            {
                var left = TernaryVmFloatCodec.Decode(registers[instruction.SourceA],
                    function == TernaryVmFloatFunction.ConvertFormat ? 1 - formatId : formatId);
                if (function == TernaryVmFloatFunction.Check) return null;
                if (function is TernaryVmFloatFunction.Add or TernaryVmFloatFunction.Subtract or
                    TernaryVmFloatFunction.Multiply or TernaryVmFloatFunction.Divide or TernaryVmFloatFunction.Compare)
                {
                    var right = TernaryVmFloatCodec.Decode(registers[instruction.SourceB], formatId);
                    if (function == TernaryVmFloatFunction.Compare)
                    {
                        var comparison = BalancedTernaryFloatAlu.Compare(left, right);
                        AddFloatMetrics(ref floatMetrics, comparison.Metrics);
                        int? c = comparison.Comparison;
                        bool yes = instruction.Mode switch
                        {
                            0 => c == 0, 1 => c != 0, 2 => c < 0, 3 => c <= 0,
                            4 => c > 0, 5 => c >= 0, 6 => c.HasValue, 7 => !c.HasValue,
                            _ => throw new InvalidOperationException()
                        };
                        result = TernaryVmInteger.FromInt64(yes ? 1 : 0);
                    }
                    else
                    {
                        var outcome = BalancedTernaryFloatAlu.Run(
                            (TernaryFloatAluOperation)((int)function - 1), left, right,
                            (TernaryFloatTieMode)instruction.Mode);
                        AddFloatMetrics(ref floatMetrics, outcome.Metrics);
                        result = TernaryVmFloatCodec.Encode(outcome.Value, formatId);
                    }
                }
                else if (function == TernaryVmFloatFunction.Negate)
                {
                    var outcome = BalancedTernaryFloatAlu.Negate(left);
                    AddFloatMetrics(ref floatMetrics, outcome.Metrics);
                    result = TernaryVmFloatCodec.Encode(outcome.Value, formatId);
                }
                else if (function == TernaryVmFloatFunction.ConvertFormat)
                {
                    var outcome = BalancedTernaryFloatAlu.ConvertFormat(left, TernaryVmFloatCodec.GetFormat(formatId), (TernaryFloatTieMode)instruction.Mode);
                    AddFloatMetrics(ref floatMetrics, outcome.Metrics);
                    result = TernaryVmFloatCodec.Encode(outcome.Value, formatId);
                }
                else if (function == TernaryVmFloatFunction.ToInteger)
                {
                    if (left.Kind != TernaryFloatAluKind.Finite)
                        return TernaryVmTrap.InvalidFloatConversion;
                    var converted = BalancedTernaryFloatAlu.ToInteger(left, 27);
                    AddFloatMetrics(ref floatMetrics, converted.Metrics);
                    if (converted.Value is null) return TernaryVmTrap.ArithmeticOverflow;
                    result = converted.Value;
                }
                else if (function == TernaryVmFloatFunction.Classify)
                {
                    bool normal = false;
                    if (left.Kind == TernaryFloatAluKind.Finite && !left.IsZero)
                    {
                        var magnitude = left.Sign < 0 ? BalancedTernaryFloatAlu.Negate(left) :
                            new TernaryFloatAluOutcome(left, default);
                        AddFloatMetrics(ref floatMetrics, magnitude.Metrics);
                        var minimum = TernaryFloatValue.Finite(left.Format, left.Format.MinimumNormalSignificand, left.Exponent);
                        var compared = BalancedTernaryFloatAlu.Compare(magnitude.Value, minimum);
                        AddFloatMetrics(ref floatMetrics, compared.Metrics);
                        normal = compared.Comparison >= 0;
                    }
                    bool yes = instruction.Mode switch
                    {
                        0 => left.Kind == TernaryFloatAluKind.NaN,
                        1 => left.Kind is TernaryFloatAluKind.PositiveInfinity or TernaryFloatAluKind.NegativeInfinity,
                        2 => left.Kind == TernaryFloatAluKind.Finite,
                        3 => left.IsZero, 4 => normal,
                        5 => left.Kind == TernaryFloatAluKind.Finite && !left.IsZero && !normal,
                        _ => throw new InvalidOperationException()
                    };
                    result = TernaryVmInteger.FromInt64(yes ? 1 : 0);
                }
                else throw new InvalidOperationException("Unvalidated float instruction.");
            }
        }
        catch (TernaryVmDecodeException exception) { return exception.Trap; }
        registers[instruction.Destination] = result;
        return null;
    }

    /// <summary>
    /// Accumulate the per-instruction floating-point ALU work into execution totals.
    /// </summary>
    /// <param name="floatMetrics">Existing accumulated counters, replaced with checked component totals.</param>
    /// <param name="m">Measured work for the current operation.</param>
    /// <exception cref="OverflowException">An accumulated counter exceeds its host range.</exception>
    private static void AddFloatMetrics(ref TernaryFloatAluMetrics floatMetrics, TernaryFloatAluMetrics m) => floatMetrics = new(
        checked(floatMetrics.FullAdderSteps + m.FullAdderSteps),
        checked(floatMetrics.TritProducts + m.TritProducts),
        checked(floatMetrics.CompareDigitChecks + m.CompareDigitChecks),
        checked(floatMetrics.DigitwiseNegations + m.DigitwiseNegations),
        checked(floatMetrics.DivisionSubtractions + m.DivisionSubtractions),
        checked(floatMetrics.TritShiftPositions + m.TritShiftPositions),
        checked(floatMetrics.ExponentOperations + m.ExponentOperations));
}
