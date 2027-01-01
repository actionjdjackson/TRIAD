using System.Numerics;
using Triad.Float;
using Triad.TernaryAlu;
using Triad.Tir;

namespace Triad.TernaryAlu.Runner;

/// <summary>
/// Aggregates integer and float ALU calls, trit conversions at the interpreter boundary and
/// logical algorithm steps for one hybrid execution.
/// </summary>
/// <param name="AluOperations">Number of integer ALU operations executed.</param>
/// <param name="InputTritConversions">Number of integer operand conversions to trit representation.</param>
/// <param name="OutputTritConversions">Number of integer result conversions from trit representation.</param>
/// <param name="AlgorithmSteps">Aggregate integer algorithm-step counts.</param>
public sealed record TirAluMetrics(
    long AluOperations,
    long InputTritConversions,
    long OutputTritConversions,
    AluMetrics AlgorithmSteps)
{
    /// <summary>
    /// Number of floating-point ALU operations executed.
    /// </summary>
    public long FloatAluOperations { get; init; }
    /// <summary>
    /// Number of conversions of floating operands to the ALU representation.
    /// </summary>
    public long FloatInputTritConversions { get; init; }
    /// <summary>
    /// Number of conversions of floating results from the ALU representation.
    /// </summary>
    public long FloatOutputTritConversions { get; init; }
    /// <summary>
    /// Aggregate floating-point algorithm-step counts.
    /// </summary>
    public TernaryFloatAluMetrics FloatAlgorithmSteps { get; init; }
}

/// <summary>
/// Runs validated parameterless TIR through the reference interpreter with injected integer
/// and scalar float arithmetic adapters; other operations retain interpreter behavior.
/// </summary>
public sealed class TirAluRunner
{
    private static readonly TirAluMetrics EmptyMetrics = new(0, 0, 0, new(0, 0, 0, 0, 0, 0));

    /// <summary>
    /// Metrics from the most recent execution attempt.
    /// </summary>
    public TirAluMetrics Metrics { get; private set; } = EmptyMetrics;

    /// <summary>
    /// Create fresh adapters, execute with the requested interpreter budgets, and snapshot
    /// both metrics even when execution traps.
    /// </summary>
    /// <param name="program">Validated TIR module with parameterless entry.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <param name="output">Optional destination for guest textual output.</param>
    /// <returns>Typed TIR result of the execution.</returns>
    /// <exception cref="NotSupportedException">Runtime entry arguments are not supported.</exception>
    public TirValue Run(
        ValidatedProgram program,
        long maxInstructions = 100_000,
        long maxCells = 1_000_000,
        long maxAllocations = 10_000,
        TextWriter? output = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (program.EntryParameters.Count != 0)
            throw new NotSupportedException("UnsupportedEntryTarget: TernaryAlu.Runner does not yet expose runtime entry arguments.");
        var arithmetic = new BalancedTernaryArithmeticBackend();
        var floatArithmetic = new BalancedTernaryFloatArithmeticBackend();
        Metrics = EmptyMetrics;
        try
        {
            return new TirInterpreter(arithmetic, floatArithmetic).Run(program, maxInstructions, maxCells, maxAllocations, output);
        }
        finally
        {
            Metrics = new(
                arithmetic.AluOperations,
                arithmetic.InputTritConversions,
                arithmetic.OutputTritConversions,
                arithmetic.AlgorithmSteps)
            {
                FloatAluOperations = floatArithmetic.AluOperations,
                FloatInputTritConversions = floatArithmetic.InputTritConversions,
                FloatOutputTritConversions = floatArithmetic.OutputTritConversions,
                FloatAlgorithmSteps = floatArithmetic.AlgorithmSteps
            };
        }
    }

    /// <summary>
    /// Convert a host integer to the requested balanced width by centered radix-three
    /// division; reject any leftover quotient.
    /// </summary>
    /// <param name="value">Signed integer to convert.</param>
    /// <param name="width">Required balanced trit width.</param>
    /// <returns>Fixed-width balanced ternary value.</returns>
    private static TritNumber FromBigInteger(BigInteger value, int width)
    {
        var digits = new char[width];
        for (int position = 0; position < width; position++)
        {
            BigInteger quotient = BigInteger.DivRem(value, 3, out BigInteger remainder);
            if (remainder > 1)
            {
                remainder -= 3;
                quotient += 1;
            }
            else if (remainder < -1)
            {
                remainder += 3;
                quotient -= 1;
            }

            digits[width - position - 1] = remainder == -1
                ? '-'
                : remainder.IsZero
                    ? '0'
                    : remainder.IsOne
                        ? '+'
                        : throw new InvalidOperationException("Balanced conversion produced an invalid trit.");
            value = quotient;
        }
        if (!value.IsZero)
            throw new OverflowException("TIR value does not fit the ALU digit width.");
        return TritNumber.Parse(new string(digits));
    }

    /// <summary>
    /// Evaluate a balanced digit vector as an exact host integer using high-to-low
    /// radix-three accumulation.
    /// </summary>
    /// <param name="value">Fixed-width balanced ternary number.</param>
    /// <returns>Exact signed integer encoded by its digits.</returns>
    private static BigInteger ToBigInteger(TritNumber value)
    {
        BigInteger result = BigInteger.Zero;
        for (int index = value.Width - 1; index >= 0; index--)
            result = result * 3 + value.GetDigit(index);
        return result;
    }

    /// <summary>
    /// Adapts the interpreter's checked ti arithmetic and numerical comparison to the
    /// standalone integer digit ALU.
    /// </summary>
    private sealed class BalancedTernaryArithmeticBackend : ITirArithmeticBackend
    {
        private long aluOperations;
        private long inputTritConversions;
        private long outputTritConversions;
        private AluMetrics algorithmSteps;

        /// <summary>
        /// Number of integer arithmetic operations sent to the ALU.
        /// </summary>
        public long AluOperations => aluOperations;
        /// <summary>
        /// Integer operand conversions performed.
        /// </summary>
        public long InputTritConversions => inputTritConversions;
        /// <summary>
        /// Integer result conversions performed.
        /// </summary>
        public long OutputTritConversions => outputTritConversions;
        /// <summary>
        /// Aggregate integer algorithm-work counters.
        /// </summary>
        public AluMetrics AlgorithmSteps => algorithmSteps;

        /// <summary>
        /// Validate operand and result types, convert operands, execute and count digit work,
        /// then convert the typed result or map ALU failures to interpreter exceptions.
        /// </summary>
        /// <param name="operation">TIR arithmetic operation to execute.</param>
        /// <param name="resultType">Declared result type.</param>
        /// <param name="left">Left typed operand.</param>
        /// <param name="right">Optional right typed operand.</param>
        /// <returns>Typed result, or a TIR trap if the ALU reports failure.</returns>
        public TirValue Execute(
            TirArithmeticOperation operation,
            TirType resultType,
            TirValue left,
            TirValue? right)
        {
            ArgumentNullException.ThrowIfNull(resultType);
            int width = left.Type.Kind == "ti"
                ? left.Type.Width
                : throw new InvalidOperationException($"The ALU runner only accepts ti<N> arithmetic, not {left.Type}.");
            bool unary = operation == TirArithmeticOperation.Negate;
            if (unary != (right is null))
                throw new InvalidOperationException($"{operation} received an invalid right operand.");
            if (!unary && right!.Value.Type != left.Type)
                throw new InvalidOperationException($"{operation} operands must have the same ti<N> type.");
            if ((operation == TirArithmeticOperation.Compare && resultType != TirType.Trit) ||
                (operation != TirArithmeticOperation.Compare && resultType != left.Type))
                throw new InvalidOperationException($"{operation} received an invalid result type {resultType}.");

            var leftDigits = TirAluRunner.FromBigInteger(left.Number, width);
            inputTritConversions = checked(inputTritConversions + width);
            TritNumber? rightDigits = null;
            if (right is { } rightValue)
            {
                rightDigits = TirAluRunner.FromBigInteger(rightValue.Number, width);
                inputTritConversions = checked(inputTritConversions + width);
            }

            AluOutcome outcome = BalancedTernaryAlu.Run(
                ToAluOperation(operation),
                leftDigits,
                rightDigits);
            aluOperations = checked(aluOperations + 1);
            algorithmSteps = Add(algorithmSteps, outcome.Metrics);

            switch (outcome)
            {
                case IntegerOutcome integer:
                    outputTritConversions = checked(outputTritConversions + integer.Value.Width);
                    return TirValue.Create(resultType, TirAluRunner.ToBigInteger(integer.Value));
                case TritOutcome trit:
                    outputTritConversions = checked(outputTritConversions + 1);
                    return TirValue.Create(TirType.Trit, new BigInteger(trit.Value));
                case TrapOutcome { Trap: AluTrap.Overflow }:
                    throw new OverflowException();
                case TrapOutcome { Trap: AluTrap.DivideByZero }:
                    throw new DivideByZeroException();
                default:
                    throw new InvalidOperationException($"Unsupported ALU outcome {outcome.GetType().Name}.");
            }
        }

        /// <summary>
        /// Translate the interpreter arithmetic selector to the standalone integer ALU
        /// selector.
        /// </summary>
        /// <param name="operation">TIR arithmetic operation.</param>
        /// <returns>Corresponding integer ALU operation.</returns>
        private static AluOperation ToAluOperation(TirArithmeticOperation operation) => operation switch
        {
            TirArithmeticOperation.Add => AluOperation.Add,
            TirArithmeticOperation.Subtract => AluOperation.Subtract,
            TirArithmeticOperation.Multiply => AluOperation.Multiply,
            TirArithmeticOperation.Divide => AluOperation.Divide,
            TirArithmeticOperation.Remainder => AluOperation.Remainder,
            TirArithmeticOperation.Negate => AluOperation.Negate,
            TirArithmeticOperation.Compare => AluOperation.Compare,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        /// <summary>
        /// Checked component-wise accumulation of integer algorithm work across calls.
        /// </summary>
        /// <param name="left">First set of integer work counters.</param>
        /// <param name="right">Second set of integer work counters.</param>
        /// <returns>Componentwise checked sum of the counters.</returns>
        private static AluMetrics Add(AluMetrics left, AluMetrics right) => new(
            checked(left.FullAdderSteps + right.FullAdderSteps),
            checked(left.SingleTritProducts + right.SingleTritProducts),
            checked(left.ComparisonDigitChecks + right.ComparisonDigitChecks),
            checked(left.SignDigitChecks + right.SignDigitChecks),
            checked(left.DigitwiseNegations + right.DigitwiseNegations),
            checked(left.DivisionSubtractions + right.DivisionSubtractions));
    }

    /// <summary>
    /// Adapts the interpreter's scalar float binary operations to the digit-level float
    /// model, retaining the interpreter's exact value representation outside the call.
    /// </summary>
    private sealed class BalancedTernaryFloatArithmeticBackend : ITirFloatArithmeticBackend
    {
        private long aluOperations;
        private long inputTritConversions;
        private long outputTritConversions;
        private TernaryFloatAluMetrics algorithmSteps;

        /// <summary>
        /// Number of floating ALU operations executed.
        /// </summary>
        public long AluOperations => aluOperations;
        /// <summary>
        /// Conversions of floating operands to the digit representation.
        /// </summary>
        public long InputTritConversions => inputTritConversions;
        /// <summary>
        /// Conversions of floating results back to TIR.
        /// </summary>
        public long OutputTritConversions => outputTritConversions;
        /// <summary>
        /// Aggregate floating-point ALU work counters.
        /// </summary>
        public TernaryFloatAluMetrics AlgorithmSteps => algorithmSteps;

        /// <summary>
        /// Check typed operands, map canonical float encodings and rounding policy, execute
        /// and convert the result back. Conversion volume counts finite significand trits.
        /// </summary>
        /// <param name="instruction">Floating binary instruction including the rounding mode.</param>
        /// <param name="left">Left typed float operand.</param>
        /// <param name="right">Right typed float operand.</param>
        /// <returns>Typed TIR float result.</returns>
        public TirValue Execute(FloatBinaryOp instruction, TirValue left, TirValue right)
        {
            ArgumentNullException.ThrowIfNull(instruction);
            if (left.Type != instruction.ResultType || right.Type != instruction.ResultType ||
                !instruction.ResultType.IsFloat)
                throw new InvalidOperationException("Float ALU operands must match the instruction format.");

            TernaryFloat leftFloat = left.Float
                ?? throw new InvalidOperationException("Float ALU received a non-float left operand.");
            TernaryFloat rightFloat = right.Float
                ?? throw new InvalidOperationException("Float ALU received a non-float right operand.");
            var format = new TernaryFloatFormat(instruction.ResultType.Width, instruction.ResultType.ExponentWidth);
            var aluLeft = FromTernaryFloat(leftFloat, format);
            var aluRight = FromTernaryFloat(rightFloat, format);
            if (leftFloat.Kind == FloatKind.Finite)
                inputTritConversions = checked(inputTritConversions + format.Precision);
            if (rightFloat.Kind == FloatKind.Finite)
                inputTritConversions = checked(inputTritConversions + format.Precision);

            var outcome = BalancedTernaryFloatAlu.Run(
                ToAluOperation(instruction.Operation),
                aluLeft,
                aluRight,
                ToAluRounding(instruction.Rounding));
            aluOperations = checked(aluOperations + 1);
            algorithmSteps = Add(algorithmSteps, outcome.Metrics);

            var result = ToTernaryFloat(outcome.Value, instruction.ResultType.FloatFormat);
            if (outcome.Value.Kind == TernaryFloatAluKind.Finite)
                outputTritConversions = checked(outputTritConversions + format.Precision);
            return TirValue.FromFloat(instruction.ResultType, result);
        }

        /// <summary>
        /// Translate a reference scalar encoding into the digit ALU representation,
        /// preserving exponent and classification without rerounding.
        /// </summary>
        /// <param name="value">Reference floating-point operand.</param>
        /// <param name="format">Matching ALU format.</param>
        /// <returns>Digit-oriented representation preserving finite or special classification.</returns>
        private static TernaryFloatValue FromTernaryFloat(TernaryFloat value, TernaryFloatFormat format) =>
            value.Kind switch
            {
                FloatKind.Finite => TernaryFloatValue.Finite(
                    format,
                    FromBigInteger(value.Significand, format.Precision),
                    value.Exponent),
                FloatKind.PositiveInfinity => TernaryFloatValue.PositiveInfinity(format),
                FloatKind.NegativeInfinity => TernaryFloatValue.NegativeInfinity(format),
                FloatKind.NaN => TernaryFloatValue.NaN(format),
                _ => throw new ArgumentOutOfRangeException(nameof(value))
            };

        /// <summary>
        /// Translate a canonical digit ALU encoding back into the corresponding reference
        /// scalar without rerounding.
        /// </summary>
        /// <param name="value">Digit-oriented ALU result.</param>
        /// <param name="format">Matching reference floating-point format.</param>
        /// <returns>Reference floating value preserving finite or special classification.</returns>
        private static TernaryFloat ToTernaryFloat(TernaryFloatValue value, FloatFormat format) =>
            value.Kind switch
            {
                TernaryFloatAluKind.Finite => TernaryFloat.Finite(
                    format,
                    TirAluRunner.ToBigInteger(value.Significand),
                    value.Exponent),
                TernaryFloatAluKind.PositiveInfinity => TernaryFloat.PositiveInfinity(format),
                TernaryFloatAluKind.NegativeInfinity => TernaryFloat.NegativeInfinity(format),
                TernaryFloatAluKind.NaN => TernaryFloat.NaN(format),
                _ => throw new ArgumentOutOfRangeException(nameof(value))
            };

        /// <summary>
        /// Map the four supported TIR scalar float arithmetic kinds to the ALU operation
        /// enum.
        /// </summary>
        /// <param name="operation">TIR floating binary operation kind.</param>
        /// <returns>Corresponding floating ALU operation.</returns>
        private static TernaryFloatAluOperation ToAluOperation(FloatBinaryKind operation) => operation switch
        {
            FloatBinaryKind.Add => TernaryFloatAluOperation.Add,
            FloatBinaryKind.Subtract => TernaryFloatAluOperation.Subtract,
            FloatBinaryKind.Multiply => TernaryFloatAluOperation.Multiply,
            FloatBinaryKind.Divide => TernaryFloatAluOperation.Divide,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        /// <summary>
        /// Map the reference tie policy to its matching digit ALU policy.
        /// </summary>
        /// <param name="rounding">Reference midpoint tie policy.</param>
        /// <returns>Matching ALU rounding policy.</returns>
        private static TernaryFloatTieMode ToAluRounding(TieMode rounding) => rounding switch
        {
            TieMode.EvenRank => TernaryFloatTieMode.EvenRank,
            TieMode.TowardZero => TernaryFloatTieMode.TowardZero,
            _ => throw new ArgumentOutOfRangeException(nameof(rounding))
        };

        /// <summary>
        /// Checked component-wise accumulation of scalar float algorithm work across calls.
        /// </summary>
        /// <param name="left">First set of floating work counters.</param>
        /// <param name="right">Second set of floating work counters.</param>
        /// <returns>Componentwise checked sum of counters.</returns>
        private static TernaryFloatAluMetrics Add(
            TernaryFloatAluMetrics left,
            TernaryFloatAluMetrics right) => new(
                checked(left.FullAdderSteps + right.FullAdderSteps),
                checked(left.TritProducts + right.TritProducts),
                checked(left.CompareDigitChecks + right.CompareDigitChecks),
                checked(left.DigitwiseNegations + right.DigitwiseNegations),
                checked(left.DivisionSubtractions + right.DivisionSubtractions),
                checked(left.TritShiftPositions + right.TritShiftPositions),
                checked(left.ExponentOperations + right.ExponentOperations));
    }
}
