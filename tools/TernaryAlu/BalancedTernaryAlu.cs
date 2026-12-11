namespace Triad.TernaryAlu;

public enum AluOperation
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Negate,
    Compare
}

public enum BooleanComparison
{
    LessThan,
    LessThanOrEqual,
    GreaterThan,
    GreaterThanOrEqual,
    Equal,
    NotEqual
}

public enum AluTrap
{
    Overflow,
    DivideByZero
}

public readonly record struct FullAdderOutput(sbyte Sum, sbyte CarryOut);

public readonly record struct AluMetrics(
    long FullAdderSteps,
    long SingleTritProducts,
    long ComparisonDigitChecks,
    long SignDigitChecks,
    long DigitwiseNegations,
    long DivisionSubtractions);

public abstract record AluOutcome(AluMetrics Metrics);

public sealed record IntegerOutcome(TritNumber Value, AluMetrics Metrics) : AluOutcome(Metrics);

public sealed record TritOutcome(sbyte Value, AluMetrics Metrics) : AluOutcome(Metrics);

public sealed record BooleanOutcome(bool Value, AluMetrics Metrics) : AluOutcome(Metrics);

public sealed record TrapOutcome(AluTrap Trap, AluMetrics Metrics) : AluOutcome(Metrics);

public static class BalancedTernaryAlu
{
    public static FullAdderOutput AddTrits(sbyte left, sbyte right, sbyte carryIn)
    {
        ValidateTrit(left, nameof(left));
        ValidateTrit(right, nameof(right));
        ValidateTrit(carryIn, nameof(carryIn));
        return ApplyFullAdder(left, right, carryIn);
    }

    public static AluOutcome Run(AluOperation operation, TritNumber left, TritNumber? right = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (!Enum.IsDefined(operation))
            throw new ArgumentOutOfRangeException(nameof(operation));

        bool requiresRight = operation != AluOperation.Negate;
        if (requiresRight != (right is not null))
            throw new ArgumentException(requiresRight ? "This operation requires a right operand." : "Negation does not accept a right operand.", nameof(right));
        if (right is not null && right.Width != left.Width)
            throw new ArgumentException("Both operands must have the same width.", nameof(right));

        var steps = new StepCounter();
        return operation switch
        {
            AluOperation.Add => Add(left, right!, steps),
            AluOperation.Subtract => Subtract(left, right!, steps),
            AluOperation.Multiply => Multiply(left, right!, steps),
            AluOperation.Divide => DivideOrRemainder(left, right!, false, steps),
            AluOperation.Remainder => DivideOrRemainder(left, right!, true, steps),
            AluOperation.Negate => Negate(left, steps),
            AluOperation.Compare => Compare(left.LeastSignificantFirst, right!.LeastSignificantFirst, steps),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    public static BooleanOutcome CompareBoolean(TritNumber left, TritNumber right, BooleanComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Width != right.Width)
            throw new ArgumentException("Both operands must have the same width.", nameof(right));
        if (!Enum.IsDefined(comparison))
            throw new ArgumentOutOfRangeException(nameof(comparison));

        var steps = new StepCounter();
        int ordering = CompareDigits(left.LeastSignificantFirst, right.LeastSignificantFirst, steps);
        bool value = comparison switch
        {
            BooleanComparison.LessThan => ordering < 0,
            BooleanComparison.LessThanOrEqual => ordering <= 0,
            BooleanComparison.GreaterThan => ordering > 0,
            BooleanComparison.GreaterThanOrEqual => ordering >= 0,
            BooleanComparison.Equal => ordering == 0,
            BooleanComparison.NotEqual => ordering != 0,
            _ => throw new ArgumentOutOfRangeException(nameof(comparison))
        };
        return new BooleanOutcome(value, steps.ToMetrics());
    }

    private static AluOutcome Add(TritNumber left, TritNumber right, StepCounter steps)
    {
        var digits = AddDigits(left.LeastSignificantFirst, right.LeastSignificantFirst, steps, out var carry);
        return carry == 0
            ? new IntegerOutcome(TritNumber.FromLeastSignificantFirst(digits), steps.ToMetrics())
            : new TrapOutcome(AluTrap.Overflow, steps.ToMetrics());
    }

    private static AluOutcome Subtract(TritNumber left, TritNumber right, StepCounter steps)
    {
        var negatedRight = NegateDigits(right.LeastSignificantFirst, steps);
        var digits = AddDigits(left.LeastSignificantFirst, negatedRight, steps, out var carry);
        return carry == 0
            ? new IntegerOutcome(TritNumber.FromLeastSignificantFirst(digits), steps.ToMetrics())
            : new TrapOutcome(AluTrap.Overflow, steps.ToMetrics());
    }

    private static AluOutcome Negate(TritNumber value, StepCounter steps) =>
        new IntegerOutcome(TritNumber.FromLeastSignificantFirst(NegateDigits(value.LeastSignificantFirst, steps)), steps.ToMetrics());

    private static AluOutcome Multiply(TritNumber left, TritNumber right, StepCounter steps)
    {
        int width = left.Width;
        var product = new sbyte[checked(width * 2)];
        var leftDigits = left.LeastSignificantFirst;
        var rightDigits = right.LeastSignificantFirst;

        for (int i = 0; i < width; i++)
        for (int j = 0; j < width; j++)
        {
            steps.SingleTritProducts++;
            sbyte term = MultiplyTrits(leftDigits[i], rightDigits[j]);
            if (term == 0) continue;

            sbyte carry = 0;
            for (int position = i + j; position < product.Length; position++)
            {
                (product[position], carry) = ApplyFullAdder(product[position], position == i + j ? term : (sbyte)0, carry);
                steps.FullAdderSteps++;
                if (carry == 0) break;
            }
            if (carry != 0)
                throw new InvalidOperationException("The 2N-trit product workspace overflowed.");
        }

        for (int i = width; i < product.Length; i++)
            if (product[i] != 0)
                return new TrapOutcome(AluTrap.Overflow, steps.ToMetrics());

        return new IntegerOutcome(TritNumber.FromLeastSignificantFirst(product.AsSpan(0, width)), steps.ToMetrics());
    }

    private static AluOutcome DivideOrRemainder(TritNumber left, TritNumber right, bool returnRemainder, StepCounter steps)
    {
        var leftDigits = left.LeastSignificantFirst;
        var rightDigits = right.LeastSignificantFirst;
        if (IsZero(rightDigits)) return new TrapOutcome(AluTrap.DivideByZero, steps.ToMetrics());

        int leftSign = Sign(leftDigits, steps);
        int rightSign = Sign(rightDigits, steps);
        var dividendMagnitude = Magnitude(leftDigits, leftSign, steps);
        var divisorMagnitude = Magnitude(rightDigits, rightSign, steps);
        int width = left.Width;
        var remainder = new sbyte[checked(width * 2)];
        Array.Copy(dividendMagnitude, remainder, width);
        var rawQuotient = new sbyte[width];

        for (int k = width - 1; k >= 0; k--)
        {
            var shiftedDivisor = new sbyte[remainder.Length];
            Array.Copy(divisorMagnitude, 0, shiftedDivisor, k, width);
            int subtractions = 0;
            while (CompareDigits(remainder, shiftedDivisor, steps) >= 0)
            {
                if (subtractions == 2)
                    throw new InvalidOperationException("A radix-3 quotient digit required more than two subtractions.");
                remainder = SubtractNonnegative(remainder, shiftedDivisor, steps);
                subtractions++;
                steps.DivisionSubtractions++;
            }
            rawQuotient[k] = (sbyte)subtractions;
        }

        var quotient = NormalizeQuotient(rawQuotient);
        if (leftSign != 0 && rightSign != 0 && leftSign != rightSign)
            NegateDigitsInPlace(quotient, steps);

        for (int i = width; i < remainder.Length; i++)
            if (remainder[i] != 0)
                throw new InvalidOperationException("The normalized remainder exceeded its N-trit result width.");
        var remainderDigits = remainder.AsSpan(0, width).ToArray();
        if (leftSign < 0) NegateDigitsInPlace(remainderDigits, steps);

        var resultDigits = returnRemainder ? remainderDigits : quotient;
        return new IntegerOutcome(TritNumber.FromLeastSignificantFirst(resultDigits), steps.ToMetrics());
    }

    private static AluOutcome Compare(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right, StepCounter steps) =>
        new TritOutcome((sbyte)CompareDigits(left, right, steps), steps.ToMetrics());

    private static sbyte[] AddDigits(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right, StepCounter steps, out sbyte finalCarry)
    {
        var result = new sbyte[left.Length];
        sbyte carry = 0;
        for (int i = 0; i < left.Length; i++)
        {
            (result[i], carry) = ApplyFullAdder(left[i], right[i], carry);
            steps.FullAdderSteps++;
        }
        finalCarry = carry;
        return result;
    }

    private static sbyte[] NegateDigits(ReadOnlySpan<sbyte> digits, StepCounter steps)
    {
        var result = new sbyte[digits.Length];
        for (int i = 0; i < digits.Length; i++)
            result[i] = (sbyte)-digits[i];
        steps.DigitwiseNegations += digits.Length;
        return result;
    }

    private static void NegateDigitsInPlace(sbyte[] digits, StepCounter steps)
    {
        for (int i = 0; i < digits.Length; i++)
            digits[i] = (sbyte)-digits[i];
        steps.DigitwiseNegations += digits.Length;
    }

    private static int CompareDigits(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right, StepCounter steps)
    {
        if (left.Length != right.Length)
            throw new ArgumentException("Digit vectors must have the same width.");
        for (int i = left.Length - 1; i >= 0; i--)
        {
            steps.ComparisonDigitChecks++;
            if (left[i] != right[i]) return left[i] < right[i] ? -1 : 1;
        }
        return 0;
    }

    private static sbyte[] SubtractNonnegative(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right, StepCounter steps)
    {
        var result = new sbyte[left.Length];
        sbyte carry = 0;
        for (int i = 0; i < left.Length; i++)
        {
            steps.DigitwiseNegations++;
            (result[i], carry) = ApplyFullAdder(left[i], (sbyte)-right[i], carry);
            steps.FullAdderSteps++;
        }
        if (carry != 0)
            throw new InvalidOperationException("Nonnegative shifted subtraction produced an unexpected carry.");
        return result;
    }

    private static sbyte[] Magnitude(ReadOnlySpan<sbyte> digits, int sign, StepCounter steps)
    {
        var result = digits.ToArray();
        if (sign < 0) NegateDigitsInPlace(result, steps);
        return result;
    }

    private static int Sign(ReadOnlySpan<sbyte> digits, StepCounter steps)
    {
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            steps.SignDigitChecks++;
            if (digits[i] != 0) return digits[i];
        }
        return 0;
    }

    private static bool IsZero(ReadOnlySpan<sbyte> digits)
    {
        foreach (var digit in digits)
            if (digit != 0) return false;
        return true;
    }

    private static sbyte[] NormalizeQuotient(ReadOnlySpan<sbyte> rawQuotient)
    {
        var balanced = new sbyte[rawQuotient.Length];
        int carry = 0;
        for (int i = 0; i < rawQuotient.Length; i++)
        {
            int total = rawQuotient[i] + carry;
            switch (total)
            {
                case 0:
                case 1:
                    balanced[i] = (sbyte)total;
                    carry = 0;
                    break;
                case 2:
                    balanced[i] = -1;
                    carry = 1;
                    break;
                case 3:
                    balanced[i] = 0;
                    carry = 1;
                    break;
                default:
                    throw new InvalidOperationException("A raw quotient digit could not be balanced-normalized.");
            }
        }
        if (carry != 0)
            throw new InvalidOperationException("The quotient exceeded its N-trit result width.");
        return balanced;
    }

    private static FullAdderOutput ApplyFullAdder(sbyte left, sbyte right, sbyte carryIn)
    {
        int total = left + right + carryIn;
        int sum = total % 3;
        if (sum == 2) sum = -1;
        else if (sum == -2) sum = 1;
        int carryOut = (total - sum) / 3;
        return new FullAdderOutput((sbyte)sum, (sbyte)carryOut);
    }

    private static sbyte MultiplyTrits(sbyte left, sbyte right) => (left, right) switch
    {
        (-1, -1) => 1,
        (-1, 0) => 0,
        (-1, 1) => -1,
        (0, _) => 0,
        (1, -1) => -1,
        (1, 0) => 0,
        (1, 1) => 1,
        _ => throw new InvalidOperationException("Trit multiplication received an invalid digit.")
    };

    private static void ValidateTrit(sbyte value, string parameterName)
    {
        if (value is not (-1 or 0 or 1))
            throw new ArgumentOutOfRangeException(parameterName, "A trit must be -1, 0, or +1.");
    }

    private sealed class StepCounter
    {
        public long FullAdderSteps { get; set; }
        public long SingleTritProducts { get; set; }
        public long ComparisonDigitChecks { get; set; }
        public long SignDigitChecks { get; set; }
        public long DigitwiseNegations { get; set; }
        public long DivisionSubtractions { get; set; }

        public AluMetrics ToMetrics() => new(
            FullAdderSteps,
            SingleTritProducts,
            ComparisonDigitChecks,
            SignDigitChecks,
            DigitwiseNegations,
            DivisionSubtractions);
    }
}
