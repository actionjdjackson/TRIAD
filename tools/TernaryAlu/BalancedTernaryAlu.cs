namespace Triad.TernaryAlu;

/// <summary>
/// Identifies the fixed-width integer operations of the standalone digit-level ALU.
/// </summary>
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

/// <summary>
/// Boolean predicates derived from the ALU's one three-way numerical comparison.
/// </summary>
public enum BooleanComparison
{
    LessThan,
    LessThanOrEqual,
    GreaterThan,
    GreaterThanOrEqual,
    Equal,
    NotEqual
}

/// <summary>
/// Guest arithmetic failures modeled as outcomes rather than host argument-validation
/// exceptions.
/// </summary>
public enum AluTrap
{
    Overflow,
    DivideByZero
}

/// <summary>
/// The balanced full-adder result: total input equals Sum plus three times CarryOut.
/// </summary>
/// <param name="Sum">Balanced result digit at the current position.</param>
/// <param name="CarryOut">Balanced carry digit for the next higher position.</param>
public readonly record struct FullAdderOutput(sbyte Sum, sbyte CarryOut);

/// <summary>
/// Counts logical digit operations performed by an integer ALU call; not a cycle, power or
/// timing model.
/// </summary>
/// <param name="FullAdderSteps">Number of single-trit full-adder applications.</param>
/// <param name="SingleTritProducts">Number of single-trit products.</param>
/// <param name="ComparisonDigitChecks">Number of digit comparisons for ordering.</param>
/// <param name="SignDigitChecks">Number of digit checks for sign determination.</param>
/// <param name="DigitwiseNegations">Number of digits negated.</param>
/// <param name="DivisionSubtractions">Number of nonnegative division subtraction steps.</param>
public readonly record struct AluMetrics(
    long FullAdderSteps,
    long SingleTritProducts,
    long ComparisonDigitChecks,
    long SignDigitChecks,
    long DigitwiseNegations,
    long DivisionSubtractions);

/// <summary>
/// Common base for successful typed results and arithmetic traps, each retaining work counts.
/// </summary>
/// <param name="Metrics">Algorithm work measured for this outcome, including traps.</param>
public abstract record AluOutcome(AluMetrics Metrics);

/// <summary>
/// A successful same-width balanced integer result and its digit-work metrics.
/// </summary>
/// <param name="Value">Fixed-width integer result.</param>
/// <param name="Metrics">Algorithm work measured for the operation.</param>
public sealed record IntegerOutcome(TritNumber Value, AluMetrics Metrics) : AluOutcome(Metrics);

/// <summary>
/// A numerical comparison result in -1, 0 or +1, distinct from a Boolean or ti&lt;1&gt;.
/// </summary>
/// <param name="Value">Signed comparison trit.</param>
/// <param name="Metrics">Algorithm work measured for the operation.</param>
public sealed record TritOutcome(sbyte Value, AluMetrics Metrics) : AluOutcome(Metrics);

/// <summary>
/// A Boolean comparison result derived from the numerical ordering.
/// </summary>
/// <param name="Value">Boolean result.</param>
/// <param name="Metrics">Algorithm work measured for the comparison.</param>
public sealed record BooleanOutcome(bool Value, AluMetrics Metrics) : AluOutcome(Metrics);

/// <summary>
/// A checked arithmetic failure with the algorithm work performed prior to the trap.
/// </summary>
/// <param name="Trap">ALU trap classification.</param>
/// <param name="Metrics">Algorithm work accumulated before the trap.</param>
public sealed record TrapOutcome(AluTrap Trap, AluMetrics Metrics) : AluOutcome(Metrics);

/// <summary>
/// Correctness-first balanced integer ALU using explicit trit vectors and carries,
/// independent of the TIR interpreter and arbitrary-precision host arithmetic.
/// </summary>
public static class BalancedTernaryAlu
{
    /// <summary>
    /// Validate three balanced input digits and compute one full-adder sum and carry.
    /// </summary>
    /// <param name="left">Left balanced trit.</param>
    /// <param name="right">Right balanced trit.</param>
    /// <param name="carryIn">Incoming balanced carry.</param>
    /// <returns>Result trit and outgoing carry.</returns>
    public static FullAdderOutput AddTrits(sbyte left, sbyte right, sbyte carryIn)
    {
        ValidateTrit(left, nameof(left));
        ValidateTrit(right, nameof(right));
        ValidateTrit(carryIn, nameof(carryIn));
        return ApplyFullAdder(left, right, carryIn);
    }

    /// <summary>
    /// Validate operation, operand arity and equal width; dispatch with an independent
    /// counter for this invocation.
    /// </summary>
    /// <param name="operation">ALU operation to execute.</param>
    /// <param name="left">Left fixed-width operand.</param>
    /// <param name="right">Right operand of matching width for binary operations; null for unary operations.</param>
    /// <returns>Typed value or trap with algorithm metrics.</returns>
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

    /// <summary>
    /// Compare equal-width digit vectors once and map the ordering to the requested Boolean
    /// predicate.
    /// </summary>
    /// <param name="left">Left fixed-width comparison operand.</param>
    /// <param name="right">Right operand of matching width.</param>
    /// <param name="comparison">Boolean predicate to evaluate.</param>
    /// <returns>Boolean result and comparison metrics.</returns>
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

    /// <summary>
    /// Add with a low-to-high carry chain; nonzero carry beyond the fixed width is overflow.
    /// </summary>
    /// <param name="left">Left fixed-width addend.</param>
    /// <param name="right">Right fixed-width addend.</param>
    /// <param name="steps">Mutable accumulator of algorithm work.</param>
    /// <returns>Fixed-width sum or overflow trap with metrics.</returns>
    private static AluOutcome Add(TritNumber left, TritNumber right, StepCounter steps)
    {
        var digits = AddDigits(left.LeastSignificantFirst, right.LeastSignificantFirst, steps, out var carry);
        return carry == 0
            ? new IntegerOutcome(TritNumber.FromLeastSignificantFirst(digits), steps.ToMetrics())
            : new TrapOutcome(AluTrap.Overflow, steps.ToMetrics());
    }

    /// <summary>
    /// Subtract by digitwise negating the right operand and adding, with the same fixed-width
    /// overflow check.
    /// </summary>
    /// <param name="left">Fixed-width minuend.</param>
    /// <param name="right">Fixed-width subtrahend.</param>
    /// <param name="steps">Mutable accumulator of algorithm work.</param>
    /// <returns>Fixed-width difference or overflow trap with metrics.</returns>
    private static AluOutcome Subtract(TritNumber left, TritNumber right, StepCounter steps)
    {
        var negatedRight = NegateDigits(right.LeastSignificantFirst, steps);
        var digits = AddDigits(left.LeastSignificantFirst, negatedRight, steps, out var carry);
        return carry == 0
            ? new IntegerOutcome(TritNumber.FromLeastSignificantFirst(digits), steps.ToMetrics())
            : new TrapOutcome(AluTrap.Overflow, steps.ToMetrics());
    }

    /// <summary>
    /// Negate each digit exactly; the symmetric signed range permits negation of every word.
    /// </summary>
    /// <param name="value">Fixed-width value to negate.</param>
    /// <param name="steps">Mutable accumulator of algorithm work.</param>
    /// <returns>Negated fixed-width result and metrics.</returns>
    private static AluOutcome Negate(TritNumber value, StepCounter steps) =>
        new IntegerOutcome(TritNumber.FromLeastSignificantFirst(NegateDigits(value.LeastSignificantFirst, steps)), steps.ToMetrics());

    /// <summary>
    /// Accumulate schoolbook single-trit products in a 2N-trit carry-propagating workspace;
    /// reject any nonzero high digits outside N.
    /// </summary>
    /// <param name="left">First fixed-width factor.</param>
    /// <param name="right">Second fixed-width factor.</param>
    /// <param name="steps">Mutable accumulator of algorithm work.</param>
    /// <returns>Fixed-width product or overflow trap with metrics.</returns>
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

    /// <summary>
    /// Divide magnitudes by shifted subtraction (at most twice per radix-three quotient
    /// digit), balance the quotient and restore signs for truncation toward zero and
    /// dividend-signed remainder.
    /// </summary>
    /// <param name="left">Signed dividend.</param>
    /// <param name="right">Signed divisor of matching width.</param>
    /// <param name="returnRemainder">True for remainder, false for quotient.</param>
    /// <param name="steps">Mutable accumulator of algorithm work.</param>
    /// <returns>Selected signed result or division-by-zero trap with metrics.</returns>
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

    /// <summary>
    /// Wrap the digit ordering as a numerical trit result and snapshot the measured work.
    /// </summary>
    /// <param name="left">Left digits in increasing significance.</param>
    /// <param name="right">Right digits in increasing significance.</param>
    /// <param name="steps">Mutable accumulator of algorithm work.</param>
    /// <returns>Comparison trit with metrics.</returns>
    private static AluOutcome Compare(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right, StepCounter steps) =>
        new TritOutcome((sbyte)CompareDigits(left, right, steps), steps.ToMetrics());

    /// <summary>
    /// Apply one balanced full-adder per digit from least to most significant, returning the
    /// final carry separately.
    /// </summary>
    /// <param name="left">Left digit vector, least significant first.</param>
    /// <param name="right">Right digit vector of matching length.</param>
    /// <param name="steps">Mutable accumulator of full-adder work.</param>
    /// <param name="finalCarry">Final carry beyond the vector width.</param>
    /// <returns>Fixed-width sum digits before overflow handling.</returns>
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

    /// <summary>
    /// Produce a negated vector without mutating the input and count the digit negations.
    /// </summary>
    /// <param name="digits">Digit vector ordered least significant first.</param>
    /// <param name="steps">Mutable accumulator of digit-negation work.</param>
    /// <returns>New vector with each digit negated.</returns>
    private static sbyte[] NegateDigits(ReadOnlySpan<sbyte> digits, StepCounter steps)
    {
        var result = new sbyte[digits.Length];
        for (int i = 0; i < digits.Length; i++)
            result[i] = (sbyte)-digits[i];
        steps.DigitwiseNegations += digits.Length;
        return result;
    }

    /// <summary>
    /// Flip the signs in an owned work vector and record the digit count.
    /// </summary>
    /// <param name="digits">Writable digit vector negated in place.</param>
    /// <param name="steps">Mutable accumulator of digit-negation work.</param>
    private static void NegateDigitsInPlace(sbyte[] digits, StepCounter steps)
    {
        for (int i = 0; i < digits.Length; i++)
            digits[i] = (sbyte)-digits[i];
        steps.DigitwiseNegations += digits.Length;
    }

    /// <summary>
    /// Compare equal-width vectors from high to low; the first differing trit outweighs all
    /// lower digits.
    /// </summary>
    /// <param name="left">Left digits in increasing significance.</param>
    /// <param name="right">Right digits in increasing significance.</param>
    /// <param name="steps">Mutable accumulator of comparison work.</param>
    /// <returns>Minus one, zero or plus one according to signed ordering.</returns>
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

    /// <summary>
    /// Subtract the shifted divisor from a nonnegative remainder using the full-adder and
    /// reject an unexpected final carry.
    /// </summary>
    /// <param name="left">Nonnegative minuend digits.</param>
    /// <param name="right">Nonnegative subtrahend digits not exceeding the minuend.</param>
    /// <param name="steps">Mutable accumulator of algorithm work.</param>
    /// <returns>Balanced digits of the nonnegative difference.</returns>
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

    /// <summary>
    /// Copy a signed digit vector, negating only when necessary to obtain its magnitude.
    /// </summary>
    /// <param name="digits">Signed balanced digit vector.</param>
    /// <param name="sign">Previously determined sign of the vector.</param>
    /// <param name="steps">Mutable accumulator of digit-negation work.</param>
    /// <returns>Digit vector representing the absolute value.</returns>
    private static sbyte[] Magnitude(ReadOnlySpan<sbyte> digits, int sign, StepCounter steps)
    {
        var result = digits.ToArray();
        if (sign < 0) NegateDigitsInPlace(result, steps);
        return result;
    }

    /// <summary>
    /// Find the sign from the highest nonzero trit and count each inspected digit.
    /// </summary>
    /// <param name="digits">Balanced digits in increasing significance.</param>
    /// <param name="steps">Mutable accumulator of sign-digit checks.</param>
    /// <returns>Minus one, zero or plus one according to the highest nonzero digit.</returns>
    private static int Sign(ReadOnlySpan<sbyte> digits, StepCounter steps)
    {
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            steps.SignDigitChecks++;
            if (digits[i] != 0) return digits[i];
        }
        return 0;
    }

    /// <summary>
    /// Test whether every trit is zero.
    /// </summary>
    /// <param name="digits">Balanced digits to inspect.</param>
    /// <returns>True if all digits are zero.</returns>
    private static bool IsZero(ReadOnlySpan<sbyte> digits)
    {
        foreach (var digit in digits)
            if (digit != 0) return false;
        return true;
    }

    /// <summary>
    /// Convert raw quotient digits 0, 1 and 2 into balanced digits by propagating a positive
    /// carry; require the result to fit its original width.
    /// </summary>
    /// <param name="rawQuotient">Ordinary radix-three quotient digits, least significant first.</param>
    /// <returns>Balanced quotient digits after propagating carries.</returns>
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

    /// <summary>
    /// Compute the unique balanced sum congruent to the three-input total modulo three, and
    /// the corresponding carry.
    /// </summary>
    /// <param name="left">Valid left balanced trit.</param>
    /// <param name="right">Valid right balanced trit.</param>
    /// <param name="carryIn">Valid incoming carry.</param>
    /// <returns>Balanced sum and carry.</returns>
    private static FullAdderOutput ApplyFullAdder(sbyte left, sbyte right, sbyte carryIn)
    {
        int total = left + right + carryIn;
        int sum = total % 3;
        if (sum == 2) sum = -1;
        else if (sum == -2) sum = 1;
        int carryOut = (total - sum) / 3;
        return new FullAdderOutput((sbyte)sum, (sbyte)carryOut);
    }

    /// <summary>
    /// Apply the single-trit product truth table without multiplying represented whole
    /// integers.
    /// </summary>
    /// <param name="left">Valid left balanced trit.</param>
    /// <param name="right">Valid right balanced trit.</param>
    /// <returns>Single-trit product.</returns>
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

    /// <summary>
    /// Reject an input outside the three valid balanced states.
    /// </summary>
    /// <param name="value">Candidate digit.</param>
    /// <param name="parameterName">Argument name used for the exception if the digit is invalid.</param>
    private static void ValidateTrit(sbyte value, string parameterName)
    {
        if (value is not (-1 or 0 or 1))
            throw new ArgumentOutOfRangeException(parameterName, "A trit must be -1, 0, or +1.");
    }

    /// <summary>
    /// Mutable per-operation accumulator for the integer ALU's logical work counters.
    /// </summary>
    private sealed class StepCounter
    {
        /// <summary>
        /// Running count of full-adder applications.
        /// </summary>
        public long FullAdderSteps { get; set; }
        /// <summary>
        /// Running count of single-trit products.
        /// </summary>
        public long SingleTritProducts { get; set; }
        /// <summary>
        /// Running count of ordering digit checks.
        /// </summary>
        public long ComparisonDigitChecks { get; set; }
        /// <summary>
        /// Running count of sign digit checks.
        /// </summary>
        public long SignDigitChecks { get; set; }
        /// <summary>
        /// Running count of digitwise negations.
        /// </summary>
        public long DigitwiseNegations { get; set; }
        /// <summary>
        /// Running count of division subtractions.
        /// </summary>
        public long DivisionSubtractions { get; set; }

        /// <summary>
        /// Snapshot the accumulated integer work as an immutable metrics record.
        /// </summary>
        /// <returns>Immutable snapshot of the accumulated algorithm-work counters.</returns>
        public AluMetrics ToMetrics() => new(
            FullAdderSteps,
            SingleTritProducts,
            ComparisonDigitChecks,
            SignDigitChecks,
            DigitwiseNegations,
            DivisionSubtractions);
    }
}
