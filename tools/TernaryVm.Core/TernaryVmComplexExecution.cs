namespace Triad.TernaryVm;

/// <summary>Version 6 register-pair arithmetic. Prepare all results before publishing any word.</summary>
internal static class TernaryVmComplexExecution
{
    /// <summary>
    /// Decode complex operands, dispatch the selected complex ALU operation, write results
    /// and accumulate work or return a trap.
    /// </summary>
    internal static TernaryVmTrap? Execute(TernaryVmInstruction instruction,
        TritNumber[] registers, ref TernaryComplexAluMetrics metrics)
    {
        int formatId = instruction.FloatFormatId;
        var function = instruction.FloatFunction;
        TritNumber first;
        TritNumber? second = null;
        TernaryComplexAluMetrics work;
        try
        {
            // Decode in architectural operand order even for comparisons with NaN.
            TernaryComplexValue left = DecodePair(registers, instruction.SourceA, formatId);
            TernaryComplexValue? right = TernaryVmInstructionCodec.FloatBinary(function)
                ? DecodePair(registers, instruction.SourceB, formatId) : null;
            var rounding = (TernaryFloatTieMode)instruction.Mode;
            if (function == TernaryVmFloatFunction.ComplexCompare)
            {
                var compared = BalancedTernaryComplexAlu.NumericEquals(left, right!);
                work = compared.Metrics;
                first = TernaryVmInteger.FromInt64(compared.Value == (instruction.Mode == 0) ? 1 : 0);
            }
            else if (function == TernaryVmFloatFunction.ComplexAbsSquared)
            {
                var squared = BalancedTernaryComplexAlu.AbsSquared(left, rounding);
                work = squared.Metrics;
                first = TernaryVmFloatCodec.Encode(squared.Value, formatId);
            }
            else
            {
                var result = function switch
                {
                    TernaryVmFloatFunction.ComplexAdd or TernaryVmFloatFunction.ComplexSubtract or
                    TernaryVmFloatFunction.ComplexMultiply or TernaryVmFloatFunction.ComplexDivide =>
                        BalancedTernaryComplexAlu.Run(
                            (TernaryComplexAluOperation)((int)function - (int)TernaryVmFloatFunction.ComplexAdd),
                            left, right!, rounding),
                    TernaryVmFloatFunction.ComplexNegate => BalancedTernaryComplexAlu.Negate(left),
                    TernaryVmFloatFunction.ComplexConjugate => BalancedTernaryComplexAlu.Conjugate(left),
                    _ => throw new InvalidOperationException("Unvalidated complex instruction.")
                };
                work = result.Metrics;
                first = TernaryVmFloatCodec.Encode(result.Value.Real, formatId);
                second = TernaryVmFloatCodec.Encode(result.Value.Imaginary, formatId);
            }
        }
        catch (TernaryVmDecodeException exception) { return exception.Trap; }

        var next = Accumulate(metrics, work);
        registers[instruction.Destination] = first;
        if (second is not null) registers[instruction.Destination + 1] = second;
        metrics = next;
        return null;
    }

    /// <summary>
    /// Decode adjacent registers into one complex value in the requested Float27 format.
    /// </summary>
    private static TernaryComplexValue DecodePair(TritNumber[] registers, int pair, int formatId) =>
        new(TernaryVmFloatCodec.Decode(registers[pair], formatId),
            TernaryVmFloatCodec.Decode(registers[pair + 1], formatId));

    /// <summary>
    /// Combine two complex ALU measurements into cumulative execution metrics.
    /// </summary>
    private static TernaryComplexAluMetrics Accumulate(TernaryComplexAluMetrics a, TernaryComplexAluMetrics b)
    {
        var x = a.DigitWork;
        var y = b.DigitWork;
        return new(new(
            checked(x.FullAdderSteps + y.FullAdderSteps),
            checked(x.TritProducts + y.TritProducts),
            checked(x.CompareDigitChecks + y.CompareDigitChecks),
            checked(x.DigitwiseNegations + y.DigitwiseNegations),
            checked(x.DivisionSubtractions + y.DivisionSubtractions),
            checked(x.TritShiftPositions + y.TritShiftPositions),
            checked(x.ExponentOperations + y.ExponentOperations)),
            Math.Max(a.LargestProductSumCoefficientTrits, b.LargestProductSumCoefficientTrits),
            Math.Max(a.LargestVectorTrits, b.LargestVectorTrits));
    }
}
