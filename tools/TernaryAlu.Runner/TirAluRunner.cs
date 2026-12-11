using System.Numerics;
using Triad.TernaryAlu;
using Triad.Tir;

namespace Triad.TernaryAlu.Runner;

public sealed record TirAluMetrics(
    long AluOperations,
    long InputTritConversions,
    long OutputTritConversions,
    AluMetrics AlgorithmSteps);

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
        var arithmetic = new BalancedTernaryArithmeticBackend();
        Metrics = EmptyMetrics;
        try
        {
            return new TirInterpreter(arithmetic).Run(program, maxInstructions, maxCells, maxAllocations, output);
        }
        finally
        {
            Metrics = arithmetic.ToMetrics();
        }
    }

    private sealed class BalancedTernaryArithmeticBackend : ITirArithmeticBackend
    {
        private long aluOperations;
        private long inputTritConversions;
        private long outputTritConversions;
        private AluMetrics algorithmSteps;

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

            var leftDigits = FromBigInteger(left.Number, width);
            inputTritConversions = checked(inputTritConversions + width);
            TritNumber? rightDigits = null;
            if (right is { } rightValue)
            {
                rightDigits = FromBigInteger(rightValue.Number, width);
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
                    return TirValue.Create(resultType, ToBigInteger(integer.Value));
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

        public TirAluMetrics ToMetrics() =>
            new(aluOperations, inputTritConversions, outputTritConversions, algorithmSteps);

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

        private static AluMetrics Add(AluMetrics left, AluMetrics right) => new(
            checked(left.FullAdderSteps + right.FullAdderSteps),
            checked(left.SingleTritProducts + right.SingleTritProducts),
            checked(left.ComparisonDigitChecks + right.ComparisonDigitChecks),
            checked(left.SignDigitChecks + right.SignDigitChecks),
            checked(left.DigitwiseNegations + right.DigitwiseNegations),
            checked(left.DivisionSubtractions + right.DivisionSubtractions));
    }
}
