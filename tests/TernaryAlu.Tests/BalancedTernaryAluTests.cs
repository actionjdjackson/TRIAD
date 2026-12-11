using System.Numerics;
using Triad.TernaryAlu;
using Triad.Tir;

namespace TernaryAlu.Tests;

[TestClass]
public sealed class BalancedTernaryAluTests
{
    private static readonly AluOperation[] BinaryOperations =
    [
        AluOperation.Add,
        AluOperation.Subtract,
        AluOperation.Multiply,
        AluOperation.Divide,
        AluOperation.Remainder,
        AluOperation.Compare
    ];

    private static readonly BooleanComparison[] BooleanComparisons =
    [
        BooleanComparison.LessThan,
        BooleanComparison.LessThanOrEqual,
        BooleanComparison.GreaterThan,
        BooleanComparison.GreaterThanOrEqual,
        BooleanComparison.Equal,
        BooleanComparison.NotEqual
    ];

    [TestMethod]
    public void FullAdderCoversAllInputCombinations()
    {
        for (sbyte left = -1; left <= 1; left++)
        for (sbyte right = -1; right <= 1; right++)
        for (sbyte carryIn = -1; carryIn <= 1; carryIn++)
        {
            var output = BalancedTernaryAlu.AddTrits(left, right, carryIn);
            Assert.IsTrue(output.Sum is >= -1 and <= 1);
            Assert.IsTrue(output.CarryOut is >= -1 and <= 1);
            Assert.AreEqual(left + right + carryIn, output.Sum + 3 * output.CarryOut);
        }
    }

    [TestMethod]
    public void ExhaustiveWidthsOneThroughFourMatchTirInterpreter()
    {
        for (int width = 1; width <= 4; width++)
        {
            var values = AllValues(width);
            foreach (var left in values)
            {
                AssertMatchesInterpreter(AluOperation.Negate, left, null, $"width={width}, left={left}");
                foreach (var right in values)
                {
                    foreach (var operation in BinaryOperations)
                        AssertMatchesInterpreter(operation, left, right, $"width={width}, left={left}, right={right}");
                    foreach (var comparison in BooleanComparisons)
                        AssertBooleanComparison(left, right, comparison, $"width={width}, left={left}, right={right}");
                }
            }
        }
    }

    [TestMethod]
    public void DeterministicGeneratedCasesCoverEverySupportedWidth()
    {
        const uint seed = 0x54414C55;
        uint state = seed;
        for (int width = 1; width <= TritNumber.MaximumWidth; width++)
        {
            var maximum = TritNumber.Parse(new string('+', width));
            var minimum = TritNumber.Parse(new string('-', width));
            var zero = TritNumber.Parse(new string('0', width));
            var pairs = new (TritNumber Left, TritNumber Right)[]
            {
                (maximum, maximum),
                (minimum, minimum),
                (maximum, minimum),
                (minimum, maximum),
                (RandomValue(width, ref state), zero),
                (RandomValue(width, ref state), RandomValue(width, ref state))
            };

            for (int sample = 0; sample < pairs.Length; sample++)
            {
                var (left, right) = pairs[sample];
                string context = $"seed={seed}, width={width}, sample={sample}, left={left}, right={right}";
                AssertMatchesInterpreter(AluOperation.Negate, left, null, context);
                foreach (var operation in BinaryOperations)
                    AssertMatchesInterpreter(operation, left, right, context);
                foreach (var comparison in BooleanComparisons)
                    AssertBooleanComparison(left, right, comparison, context);
            }
        }
    }

    [TestMethod]
    public void DigitStringsAreValidatedAndWidthMismatchesAreRejected()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritNumber.Parse(""));
        Assert.ThrowsExactly<FormatException>(() => TritNumber.Parse("+x"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritNumber.Parse(new string('0', 257)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritNumber.Parse("+").GetDigit(1));
        Assert.ThrowsExactly<ArgumentException>(() =>
            BalancedTernaryAlu.Run(AluOperation.Add, TritNumber.Parse("+"), TritNumber.Parse("00")));
        Assert.ThrowsExactly<ArgumentException>(() =>
            BalancedTernaryAlu.Run(AluOperation.Negate, TritNumber.Parse("+"), TritNumber.Parse("0")));
    }

    [TestMethod]
    public void MetricsExposeAlgorithmStepsByCategory()
    {
        var left = TritNumber.Parse("+-0");
        var zero = TritNumber.Parse("000");
        var add = (IntegerOutcome)BalancedTernaryAlu.Run(AluOperation.Add, left, zero);
        var multiply = (IntegerOutcome)BalancedTernaryAlu.Run(AluOperation.Multiply, TritNumber.Parse("+-"), TritNumber.Parse("-+"));
        var compare = (TritOutcome)BalancedTernaryAlu.Run(AluOperation.Compare, left, left);

        Assert.AreEqual(3L, add.Metrics.FullAdderSteps);
        Assert.AreEqual(4L, multiply.Metrics.SingleTritProducts);
        Assert.AreEqual(3L, compare.Metrics.ComparisonDigitChecks);
    }

    private static void AssertMatchesInterpreter(AluOperation operation, TritNumber left, TritNumber? right, string context)
    {
        var actual = BalancedTernaryAlu.Run(operation, left, right);
        var expected = RunInterpreter(operation, left, right);

        switch (actual)
        {
            case TrapOutcome trap:
                Assert.AreEqual(expected.Trap, trap.Trap, context);
                break;
            case IntegerOutcome integer:
                Assert.IsNull(expected.Trap, context);
                Assert.AreEqual(expected.Result, ToBigInteger(integer.Value), context);
                Assert.AreEqual(expected.ResultType, operation == AluOperation.Compare ? TirType.Trit : TirType.Ti(left.Width), context);
                break;
            case TritOutcome trit:
                Assert.IsNull(expected.Trap, context);
                Assert.AreEqual(TirType.Trit, expected.ResultType, context);
                Assert.AreEqual(expected.Result, new BigInteger(trit.Value), context);
                break;
            default:
                Assert.Fail($"Unexpected outcome type {actual.GetType().Name}. {context}");
                break;
        }
    }

    private static void AssertBooleanComparison(TritNumber left, TritNumber right, BooleanComparison comparison, string context)
    {
        int ordering = ToBigInteger(left).CompareTo(ToBigInteger(right));
        bool expected = comparison switch
        {
            BooleanComparison.LessThan => ordering < 0,
            BooleanComparison.LessThanOrEqual => ordering <= 0,
            BooleanComparison.GreaterThan => ordering > 0,
            BooleanComparison.GreaterThanOrEqual => ordering >= 0,
            BooleanComparison.Equal => ordering == 0,
            BooleanComparison.NotEqual => ordering != 0,
            _ => throw new ArgumentOutOfRangeException(nameof(comparison))
        };
        var actual = BalancedTernaryAlu.CompareBoolean(left, right, comparison);
        Assert.AreEqual(expected, actual.Value, $"{comparison}: {context}");
        Assert.IsGreaterThan(0L, actual.Metrics.ComparisonDigitChecks, context);
    }

    private static (BigInteger? Result, AluTrap? Trap, TirType ResultType) RunInterpreter(
        AluOperation operation,
        TritNumber left,
        TritNumber? right)
    {
        TirType inputType = TirType.Ti(left.Width);
        TirType resultType = operation == AluOperation.Compare ? TirType.Trit : inputType;
        var instructions = new List<TirInstruction>
        {
            new ConstOp("%a", TirValue.Create(inputType, ToBigInteger(left)))
        };
        if (right is not null)
            instructions.Add(new ConstOp("%b", TirValue.Create(inputType, ToBigInteger(right))));

        TirInstruction instruction = operation switch
        {
            AluOperation.Add => new AddOp("%r", inputType, "%a", "%b"),
            AluOperation.Subtract => new SubOp("%r", inputType, "%a", "%b"),
            AluOperation.Multiply => new MulOp("%r", inputType, "%a", "%b"),
            AluOperation.Divide => new DivOp("%r", inputType, "%a", "%b"),
            AluOperation.Remainder => new RemOp("%r", inputType, "%a", "%b"),
            AluOperation.Negate => new NegOp("%r", inputType, "%a"),
            AluOperation.Compare => new Cmp3Op("%r", "%a", "%b"),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        instructions.Add(instruction);
        var program = new TirProgram("entry", resultType, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], instructions, new Return("%r"))
        });

        try
        {
            var value = new TirInterpreter().Run(program);
            return (value.Number, null, value.Type);
        }
        catch (OverflowException)
        {
            return (null, AluTrap.Overflow, resultType);
        }
        catch (DivideByZeroException)
        {
            return (null, AluTrap.DivideByZero, resultType);
        }
    }

    private static TritNumber[] AllValues(int width)
    {
        int count = 1;
        for (int i = 0; i < width; i++) count = checked(count * 3);
        var values = new TritNumber[count];
        for (int value = 0; value < count; value++)
        {
            int remaining = value;
            var digits = new char[width];
            for (int position = 0; position < width; position++)
            {
                int balancedDigit = remaining % 3;
                digits[width - position - 1] = balancedDigit switch
                {
                    0 => '-',
                    1 => '0',
                    _ => '+'
                };
                remaining /= 3;
            }
            values[value] = TritNumber.Parse(new string(digits));
        }
        return values;
    }

    private static TritNumber RandomValue(int width, ref uint state)
    {
        var digits = new char[width];
        for (int i = 0; i < digits.Length; i++)
        {
            unchecked
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
            }
            int balancedDigit = (int)(state % 3);
            digits[i] = balancedDigit switch
            {
                0 => '-',
                1 => '0',
                _ => '+'
            };
        }
        return TritNumber.Parse(new string(digits));
    }

    private static BigInteger ToBigInteger(TritNumber value)
    {
        BigInteger number = BigInteger.Zero;
        for (int i = value.Width - 1; i >= 0; i--)
            number = number * 3 + value.GetDigit(i);
        return number;
    }
}
