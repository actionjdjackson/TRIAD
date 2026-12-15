using System.Numerics;
using Triad.Float;
using Triad.TernaryAlu;
using Triad.Tir;

namespace Triad.TernaryAlu.Runner;

public sealed record TirAluMetrics(
    long AluOperations,
    long InputTritConversions,
    long OutputTritConversions,
    AluMetrics AlgorithmSteps)
{
    public long FloatAluOperations { get; init; }
    public long FloatInputTritConversions { get; init; }
    public long FloatOutputTritConversions { get; init; }
    public TernaryFloatAluMetrics FloatAlgorithmSteps { get; init; }
}

public sealed class TirAluRunner
{
    private static readonly TirAluMetrics EmptyMetrics = new(0, 0, 0, new(0, 0, 0, 0, 0, 0));

    public TirAluMetrics Metrics { get; private set; } = EmptyMetrics;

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

    private static BigInteger ToBigInteger(TritNumber value)
    {
        BigInteger result = BigInteger.Zero;
        for (int index = value.Width - 1; index >= 0; index--)
            result = result * 3 + value.GetDigit(index);
        return result;
    }

    private sealed class BalancedTernaryArithmeticBackend : ITirArithmeticBackend
    {
        private long aluOperations;
        private long inputTritConversions;
        private long outputTritConversions;
        private AluMetrics algorithmSteps;

        public long AluOperations => aluOperations;
        public long InputTritConversions => inputTritConversions;
        public long OutputTritConversions => outputTritConversions;
        public AluMetrics AlgorithmSteps => algorithmSteps;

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

        private static AluMetrics Add(AluMetrics left, AluMetrics right) => new(
            checked(left.FullAdderSteps + right.FullAdderSteps),
            checked(left.SingleTritProducts + right.SingleTritProducts),
            checked(left.ComparisonDigitChecks + right.ComparisonDigitChecks),
            checked(left.SignDigitChecks + right.SignDigitChecks),
            checked(left.DigitwiseNegations + right.DigitwiseNegations),
            checked(left.DivisionSubtractions + right.DivisionSubtractions));
    }

    private sealed class BalancedTernaryFloatArithmeticBackend : ITirFloatArithmeticBackend
    {
        private long aluOperations;
        private long inputTritConversions;
        private long outputTritConversions;
        private TernaryFloatAluMetrics algorithmSteps;

        public long AluOperations => aluOperations;
        public long InputTritConversions => inputTritConversions;
        public long OutputTritConversions => outputTritConversions;
        public TernaryFloatAluMetrics AlgorithmSteps => algorithmSteps;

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

        private static TernaryFloatAluOperation ToAluOperation(FloatBinaryKind operation) => operation switch
        {
            FloatBinaryKind.Add => TernaryFloatAluOperation.Add,
            FloatBinaryKind.Subtract => TernaryFloatAluOperation.Subtract,
            FloatBinaryKind.Multiply => TernaryFloatAluOperation.Multiply,
            FloatBinaryKind.Divide => TernaryFloatAluOperation.Divide,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        private static TernaryFloatTieMode ToAluRounding(TieMode rounding) => rounding switch
        {
            TieMode.EvenRank => TernaryFloatTieMode.EvenRank,
            TieMode.TowardZero => TernaryFloatTieMode.TowardZero,
            _ => throw new ArgumentOutOfRangeException(nameof(rounding))
        };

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
