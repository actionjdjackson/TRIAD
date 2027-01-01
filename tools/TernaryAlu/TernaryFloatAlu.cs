namespace Triad.TernaryAlu;

/// <summary>
/// Selects the four rounded binary operations exposed by the scalar digit-level float ALU.
/// </summary>
public enum TernaryFloatAluOperation
{
    Add,
    Subtract,
    Multiply,
    Divide
}

/// <summary>
/// Classifies finite and canonical exceptional float encodings independently of the reference
/// library.
/// </summary>
public enum TernaryFloatAluKind
{
    Finite,
    PositiveInfinity,
    NegativeInfinity,
    NaN
}

/// <summary>
/// Selects the nearest-rounding midpoint rule: even encoding rank or smaller magnitude.
/// </summary>
public enum TernaryFloatTieMode
{
    EvenRank,
    TowardZero
}

/// <summary>
/// Digit-level format descriptor for precision 2-256 and exponent width 2-9; computes
/// significand limits and reserves the highest exponent for specials.
/// </summary>
public sealed record TernaryFloatFormat
{
    /// <summary>
    /// Number of balanced significand trits.
    /// </summary>
    public int Precision { get; }
    /// <summary>
    /// Number of balanced exponent trits.
    /// </summary>
    public int ExponentWidth { get; }
    /// <summary>
    /// Minimum finite exponent and canonical zero exponent.
    /// </summary>
    public int MinimumExponent { get; }
    /// <summary>
    /// Maximum finite exponent, below the reserved special encoding.
    /// </summary>
    public int MaximumExponent { get; }
    /// <summary>
    /// Largest positive finite significand at the selected precision.
    /// </summary>
    public TritNumber MaximumSignificand { get; }
    /// <summary>
    /// Smallest positive normal significand.
    /// </summary>
    public TritNumber MinimumNormalSignificand { get; }

    /// <summary>
    /// Validate the supported widths and construct exponent and normalized-significand
    /// bounds.
    /// </summary>
    /// <param name="precision">Significand precision in trits.</param>
    /// <param name="exponentWidth">Exponent width in trits.</param>
    public TernaryFloatFormat(int precision, int exponentWidth)
    {
        if (precision is < 2 or > 256)
            throw new ArgumentOutOfRangeException(nameof(precision));
        if (exponentWidth is < 2 or > 9)
            throw new ArgumentOutOfRangeException(nameof(exponentWidth));

        Precision = precision;
        ExponentWidth = exponentWidth;
        int exponentLimit = (PowerOfThree(exponentWidth) - 1) / 2;
        MinimumExponent = -exponentLimit;
        MaximumExponent = exponentLimit - 1;
        MaximumSignificand = TritNumber.Parse(new string('+', precision));
        MinimumNormalSignificand = TritNumber.Parse("+" + new string('-', precision - 1));
    }

    /// <summary>
    /// Compute a small integer power of three for exponent geometry, not whole-significand
    /// arithmetic.
    /// </summary>
    /// <param name="exponent">Nonnegative exponent of three.</param>
    /// <returns>Integer power of three.</returns>
    private static int PowerOfThree(int exponent)
    {
        int value = 1;
        for (int i = 0; i < exponent; i++)
            value = checked(value * 3);
        return value;
    }

    /// <summary>
    /// Determine positive encoding-rank parity directly from exponent distance and
    /// significand parity, avoiding a large host rank calculation.
    /// </summary>
    /// <param name="exponent">Finite exponent of a canonical positive magnitude.</param>
    /// <param name="significand">Positive significand digits.</param>
    /// <returns>True if the magnitude's representable ordinal is odd.</returns>
    internal bool IsOddPositiveRank(int exponent, TritNumber significand)
    {
        if (exponent == MinimumExponent)
            return IsOdd(significand);

        // The H/L terms have equal parity, and 3^(P-1) is odd.
        int exponentDistance = exponent - MinimumExponent - 1;
        return ((exponentDistance + (IsOdd(significand) ? 1 : 0) + 1) & 1) != 0;
    }

    /// <summary>
    /// Compute the last finite encoding's rank parity for overflow midpoint decisions.
    /// </summary>
    /// <returns>True if the largest finite positive value has an odd ordinal.</returns>
    internal bool IsOddMaximumRank()
    {
        int exponentDistance = MaximumExponent - MinimumExponent - 1;
        return ((Precision + exponentDistance + 1) & 1) != 0;
    }

    /// <summary>
    /// Determine integer parity from nonzero digit count because every radix-three weight is
    /// odd.
    /// </summary>
    /// <param name="number">Balanced integer digit vector.</param>
    /// <returns>True if its integer value is odd.</returns>
    private static bool IsOdd(TritNumber number)
    {
        int nonzeroDigits = 0;
        for (int i = 0; i < number.Width; i++)
            if (number.GetDigit(i) != 0)
                nonzeroDigits++;
        return (nonzeroDigits & 1) != 0;
    }
}

/// <summary>
/// Immutable scalar with a fixed-width balanced significand, bounded host exponent and
/// canonical float classification.
/// </summary>
public sealed class TernaryFloatValue
{
    /// <summary>
    /// Format defining the value's precision and exponent widths.
    /// </summary>
    public TernaryFloatFormat Format { get; }
    /// <summary>
    /// Fixed-width signed balanced significand.
    /// </summary>
    public TritNumber Significand { get; }
    /// <summary>
    /// Encoded exponent of the finite or special value.
    /// </summary>
    public int Exponent { get; }
    /// <summary>
    /// Finite, signed infinity or NaN classification.
    /// </summary>
    public TernaryFloatAluKind Kind { get; }

    /// <summary>
    /// Store an encoding already checked by the appropriate factory.
    /// </summary>
    /// <param name="format">Validated format.</param>
    /// <param name="significand">Canonical significand digits.</param>
    /// <param name="exponent">Canonical exponent.</param>
    /// <param name="kind">Value classification.</param>
    private TernaryFloatValue(
        TernaryFloatFormat format,
        TritNumber significand,
        int exponent,
        TernaryFloatAluKind kind)
    {
        Format = format;
        Significand = significand;
        Exponent = exponent;
        Kind = kind;
    }

    /// <summary>
    /// Whether the value is the canonical finite zero.
    /// </summary>
    public bool IsZero => Kind == TernaryFloatAluKind.Finite && SignOf(Significand) == 0;

    /// <summary>
    /// Numeric sign of the value, with zero for NaN.
    /// </summary>
    public int Sign => Kind switch
    {
        TernaryFloatAluKind.PositiveInfinity => 1,
        TernaryFloatAluKind.NegativeInfinity => -1,
        _ => SignOf(Significand)
    };

    /// <summary>
    /// Validate precision and finite exponent constraints; require canonical zero and permit
    /// a subnormal significand only at the lowest exponent.
    /// </summary>
    /// <param name="format">Destination floating-point format.</param>
    /// <param name="significand">Signed significand with the required precision.</param>
    /// <param name="exponent">Canonical finite exponent.</param>
    /// <returns>Validated finite value.</returns>
    public static TernaryFloatValue Finite(
        TernaryFloatFormat format,
        TritNumber significand,
        int exponent)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(significand);
        if (significand.Width != format.Precision)
            throw new ArgumentException("Significand width must match the float precision.", nameof(significand));
        if (exponent < format.MinimumExponent || exponent > format.MaximumExponent)
            throw new ArgumentOutOfRangeException(nameof(exponent));

        int sign = SignOf(significand);
        if (sign == 0)
        {
            if (exponent != format.MinimumExponent)
                throw new ArgumentException("Zero must use the minimum exponent.", nameof(exponent));
        }
        else if (exponent != format.MinimumExponent)
        {
            for (int i = significand.Width - 1; i >= 0; i--)
            {
                int magnitudeDigit = sign < 0 ? -significand.GetDigit(i) : significand.GetDigit(i);
                int minimumDigit = format.MinimumNormalSignificand.GetDigit(i);
                if (magnitudeDigit != minimumDigit)
                {
                    if (magnitudeDigit < minimumDigit)
                        throw new ArgumentException("Non-normal significands are only valid at the minimum exponent.", nameof(significand));
                    break;
                }
            }
        }

        return new(format, significand, exponent, TernaryFloatAluKind.Finite);
    }

    /// <summary>
    /// Construct the reserved positive-infinity encoding with all-positive significand trits.
    /// </summary>
    /// <param name="format">Destination format.</param>
    /// <returns>Canonical positive infinity.</returns>
    public static TernaryFloatValue PositiveInfinity(TernaryFloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new(format, format.MaximumSignificand, format.MaximumExponent + 1, TernaryFloatAluKind.PositiveInfinity);
    }

    /// <summary>
    /// Construct the reserved negative-infinity encoding with all-negative significand trits.
    /// </summary>
    /// <param name="format">Destination format.</param>
    /// <returns>Canonical negative infinity.</returns>
    public static TernaryFloatValue NegativeInfinity(TernaryFloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        var significand = TritNumber.Parse(new string('-', format.Precision));
        return new(format, significand, format.MaximumExponent + 1, TernaryFloatAluKind.NegativeInfinity);
    }

    /// <summary>
    /// Construct the reserved NaN encoding with an all-zero significand.
    /// </summary>
    /// <param name="format">Destination format.</param>
    /// <returns>Canonical NaN.</returns>
    public static TernaryFloatValue NaN(TernaryFloatFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new(format, TritNumber.Parse(new string('0', format.Precision)), format.MaximumExponent + 1, TernaryFloatAluKind.NaN);
    }

    /// <summary>
    /// Scan high to low for the sign of the first nonzero significand digit.
    /// </summary>
    /// <param name="significand">Signed balanced significand.</param>
    /// <returns>Minus one, zero or plus one according to its highest nonzero trit.</returns>
    private static int SignOf(TritNumber significand)
    {
        for (int i = significand.Width - 1; i >= 0; i--)
            if (significand.GetDigit(i) != 0)
                return significand.GetDigit(i);
        return 0;
    }
}

/// <summary>
/// Records the scalar float algorithm's logical digit, shift and exponent work; not a count
/// of physical instructions or cycles.
/// </summary>
/// <param name="FullAdderSteps">Number of full-adder applications.</param>
/// <param name="TritProducts">Number of single-trit products.</param>
/// <param name="CompareDigitChecks">Number of digit comparisons.</param>
/// <param name="DigitwiseNegations">Number of digits negated.</param>
/// <param name="DivisionSubtractions">Number of division subtractions.</param>
/// <param name="TritShiftPositions">Number of trit shift positions processed.</param>
/// <param name="ExponentOperations">Number of exponent operations.</param>
public readonly record struct TernaryFloatAluMetrics(
    long FullAdderSteps,
    long TritProducts,
    long CompareDigitChecks,
    long DigitwiseNegations,
    long DivisionSubtractions,
    long TritShiftPositions,
    long ExponentOperations);

/// <summary>
/// Returns the canonical rounded result alongside its measured algorithm work.
/// </summary>
/// <param name="Value">Computed floating value.</param>
/// <param name="Metrics">Measured algorithm work.</param>
public sealed record TernaryFloatAluOutcome(TernaryFloatValue Value, TernaryFloatAluMetrics Metrics);

/// <summary>
/// Digit-level scalar floating-point ALU with exact intermediate significand arithmetic and
/// bounded host exponent control. The complex partial shares the private kernel.
/// </summary>
public static partial class BalancedTernaryFloatAlu
{
    private static readonly TernaryDigitInteger One = TernaryDigitInteger.FromTritNumber(TritNumber.Parse("+"));
    private static readonly TernaryDigitInteger Two = TernaryDigitInteger.FromTritNumber(TritNumber.Parse("+-"));

    /// <summary>
    /// Check both operands, equal format, operation and tie policy; run one binary scalar
    /// operation with fresh metrics.
    /// </summary>
    /// <param name="operation">Floating arithmetic operation.</param>
    /// <param name="left">Left floating operand.</param>
    /// <param name="right">Right operand in the same format.</param>
    /// <param name="rounding">Nearest-rounding midpoint tie policy.</param>
    /// <returns>Computed floating value and algorithm metrics.</returns>
    public static TernaryFloatAluOutcome Run(
        TernaryFloatAluOperation operation,
        TernaryFloatValue left,
        TernaryFloatValue right,
        TernaryFloatTieMode rounding)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Format != right.Format)
            throw new ArgumentException("Floating-point operands must have the same format.", nameof(right));
        if (!Enum.IsDefined(operation))
            throw new ArgumentOutOfRangeException(nameof(operation));
        if (!Enum.IsDefined(rounding))
            throw new ArgumentOutOfRangeException(nameof(rounding));

        var metrics = new FloatMetricsBuilder();
        TernaryFloatValue result = operation switch
        {
            TernaryFloatAluOperation.Add => AddOrSubtract(left, right, false, rounding, metrics),
            TernaryFloatAluOperation.Subtract => AddOrSubtract(left, right, true, rounding, metrics),
            TernaryFloatAluOperation.Multiply => Multiply(left, right, rounding, metrics),
            TernaryFloatAluOperation.Divide => Divide(left, right, rounding, metrics),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        return new(result, metrics.ToMetrics());
    }

    /// <summary>
    /// Round a signed exact integer digit vector to the requested float format without
    /// whole-value host conversion.
    /// </summary>
    /// <param name="value">Exact balanced integer input.</param>
    /// <param name="format">Destination floating format.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <returns>Rounded floating result and measured work.</returns>
    public static TernaryFloatAluOutcome FromInteger(TritNumber value, TernaryFloatFormat format, TernaryFloatTieMode rounding)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(format);
        if (!Enum.IsDefined(rounding)) throw new ArgumentOutOfRangeException(nameof(rounding));
        var metrics = new FloatMetricsBuilder();
        var integer = TernaryDigitInteger.FromTritNumber(value);
        var result = RoundRational(integer.Sign, integer.Sign < 0 ? integer.Negate(metrics) : integer,
            One, 0, format, rounding, metrics);
        return new(result, metrics.ToMetrics());
    }

    /// <summary>
    /// Convert a canonical value to another format, preserving specials and rounding the
    /// exact scaled finite significand once.
    /// </summary>
    /// <param name="value">Source floating value.</param>
    /// <param name="format">Destination precision and exponent format.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <returns>Converted value and measured work, preserving special classification.</returns>
    public static TernaryFloatAluOutcome ConvertFormat(TernaryFloatValue value, TernaryFloatFormat format, TernaryFloatTieMode rounding)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(format);
        if (!Enum.IsDefined(rounding)) throw new ArgumentOutOfRangeException(nameof(rounding));
        var metrics = new FloatMetricsBuilder();
        if (value.Format == format) return new(value, metrics.ToMetrics());
        if (value.Kind == TernaryFloatAluKind.NaN) return new(TernaryFloatValue.NaN(format), metrics.ToMetrics());
        if (value.Kind == TernaryFloatAluKind.PositiveInfinity) return new(TernaryFloatValue.PositiveInfinity(format), metrics.ToMetrics());
        if (value.Kind == TernaryFloatAluKind.NegativeInfinity) return new(TernaryFloatValue.NegativeInfinity(format), metrics.ToMetrics());
        var numerator = TernaryDigitInteger.FromTritNumber(value.Significand);
        int sign = numerator.Sign;
        if (sign < 0) numerator = numerator.Negate(metrics);
        int power = value.Exponent - (value.Format.Precision - 1);
        metrics.ExponentOperations++;
        return new(RoundRational(sign, numerator, One, power, format, rounding, metrics), metrics.ToMetrics());
    }

    /// <summary>
    /// Convert a finite value to a signed integer by truncating the scaled magnitude and
    /// restoring sign; return null for width overflow and reject nonfinite input.
    /// </summary>
    /// <param name="value">Finite floating value to truncate toward zero.</param>
    /// <param name="width">Destination signed trit width, from 1 through 256.</param>
    /// <returns>Truncated integer if representable, otherwise null, and measured work.</returns>
    /// <exception cref="ArgumentException">The source is NaN or infinity.</exception>
    public static (TritNumber? Value, TernaryFloatAluMetrics Metrics) ToInteger(TernaryFloatValue value, int width)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (width is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(width));
        if (value.Kind != TernaryFloatAluKind.Finite)
            throw new ArgumentException("Cannot convert NaN or infinity to integer.", nameof(value));
        var metrics = new FloatMetricsBuilder();
        var numerator = TernaryDigitInteger.FromTritNumber(value.Significand);
        int sign = numerator.Sign;
        if (sign < 0) numerator = numerator.Negate(metrics);
        int power = value.Exponent - (value.Format.Precision - 1);
        metrics.ExponentOperations++;
        var magnitude = power >= 0 ? numerator.Shift(power, metrics) :
            DividePositive(numerator, One.Shift(-power, metrics), metrics).Quotient;
        if (sign < 0) magnitude = magnitude.Negate(metrics);
        return (magnitude.Length > width ? null : magnitude.ToTritNumber(width), metrics.ToMetrics());
    }

    /// <summary>
    /// Reverse finite digits or infinity sign exactly, retaining the unique zero and NaN.
    /// </summary>
    /// <param name="value">Floating value to negate.</param>
    /// <returns>Negated value preserving canonical zero and NaN, and measured work.</returns>
    public static TernaryFloatAluOutcome Negate(TernaryFloatValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var metrics = new FloatMetricsBuilder();
        var result = value.Kind switch
        {
            TernaryFloatAluKind.NaN => TernaryFloatValue.NaN(value.Format),
            TernaryFloatAluKind.PositiveInfinity => TernaryFloatValue.NegativeInfinity(value.Format),
            TernaryFloatAluKind.NegativeInfinity => TernaryFloatValue.PositiveInfinity(value.Format),
            _ => TernaryFloatValue.Finite(value.Format,
                TernaryDigitInteger.FromTritNumber(value.Significand).Negate(metrics).ToTritNumber(value.Format.Precision),
                value.Exponent)
        };
        return new(result, metrics.ToMetrics());
    }

    /// <summary>
    /// Return null for unordered NaNs; otherwise compare infinities or finite significands
    /// aligned to a common exponent.
    /// </summary>
    /// <param name="left">Left floating operand.</param>
    /// <param name="right">Right operand in the same format.</param>
    /// <returns>Signed ordering, or null for unordered NaN, and measured work.</returns>
    public static (int? Comparison, TernaryFloatAluMetrics Metrics) Compare(TernaryFloatValue left, TernaryFloatValue right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Format != right.Format) throw new ArgumentException("Float formats differ.", nameof(right));
        var metrics = new FloatMetricsBuilder();
        if (left.Kind == TernaryFloatAluKind.NaN || right.Kind == TernaryFloatAluKind.NaN)
            return (null, metrics.ToMetrics());
        if (left.Kind == right.Kind && left.Kind != TernaryFloatAluKind.Finite)
            return (0, metrics.ToMetrics());
        if (left.Kind == TernaryFloatAluKind.NegativeInfinity || right.Kind == TernaryFloatAluKind.PositiveInfinity)
            return (-1, metrics.ToMetrics());
        if (left.Kind == TernaryFloatAluKind.PositiveInfinity || right.Kind == TernaryFloatAluKind.NegativeInfinity)
            return (1, metrics.ToMetrics());
        int common = Math.Min(left.Exponent, right.Exponent);
        metrics.ExponentOperations += 3;
        var a = TernaryDigitInteger.FromTritNumber(left.Significand).Shift(left.Exponent-common, metrics);
        var b = TernaryDigitInteger.FromTritNumber(right.Significand).Shift(right.Exponent-common, metrics);
        return (a.CompareTo(b, metrics), metrics.ToMetrics());
    }

    /// <summary>
    /// Align finite significands with radix-three shifts, add or subtract them exactly and
    /// round once, with special-value and zero shortcuts.
    /// </summary>
    /// <param name="left">Left floating operand.</param>
    /// <param name="right">Right floating operand.</param>
    /// <param name="subtract">True to subtract rather than add.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <param name="metrics">Mutable metric accumulator.</param>
    /// <returns>Rounded result after exact finite coefficient alignment or special-value handling.</returns>
    private static TernaryFloatValue AddOrSubtract(
        TernaryFloatValue left,
        TernaryFloatValue right,
        bool subtract,
        TernaryFloatTieMode rounding,
        FloatMetricsBuilder metrics)
    {
        var format = left.Format;
        if (left.Kind == TernaryFloatAluKind.NaN || right.Kind == TernaryFloatAluKind.NaN)
            return TernaryFloatValue.NaN(format);

        int leftSign = left.Sign;
        int rightSign = right.Sign * (subtract ? -1 : 1);
        if (left.Kind != TernaryFloatAluKind.Finite || right.Kind != TernaryFloatAluKind.Finite)
        {
            if (left.Kind != TernaryFloatAluKind.Finite &&
                right.Kind != TernaryFloatAluKind.Finite &&
                leftSign != rightSign)
                return TernaryFloatValue.NaN(format);
            return Infinity(format, left.Kind != TernaryFloatAluKind.Finite ? leftSign : rightSign);
        }

        int leftPower = left.Exponent - (format.Precision - 1);
        int rightPower = right.Exponent - (format.Precision - 1);
        int commonPower = Math.Min(leftPower, rightPower);
        metrics.ExponentOperations = checked(metrics.ExponentOperations + 3);
        var leftSignificand = TernaryDigitInteger.FromTritNumber(left.Significand)
            .Shift(leftPower - commonPower, metrics);
        var rightSignificand = TernaryDigitInteger.FromTritNumber(right.Significand);
        if (subtract)
            rightSignificand = rightSignificand.Negate(metrics);
        rightSignificand = rightSignificand.Shift(rightPower - commonPower, metrics);
        var sum = leftSignificand.Add(rightSignificand, metrics);
        if (sum.IsZero)
            return Zero(format);
        return RoundRational(sum.Sign, sum.Sign < 0 ? sum.Negate(metrics) : sum, One, commonPower, format, rounding, metrics);
    }

    /// <summary>
    /// Multiply finite significands with digit products and combine their radix-three
    /// exponents before rounding; classify nonfinite cases first.
    /// </summary>
    /// <param name="left">Left floating factor.</param>
    /// <param name="right">Right floating factor.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <param name="metrics">Mutable metric accumulator.</param>
    /// <returns>Rounded product or applicable special value.</returns>
    private static TernaryFloatValue Multiply(
        TernaryFloatValue left,
        TernaryFloatValue right,
        TernaryFloatTieMode rounding,
        FloatMetricsBuilder metrics)
    {
        var format = left.Format;
        if (left.Kind == TernaryFloatAluKind.NaN || right.Kind == TernaryFloatAluKind.NaN)
            return TernaryFloatValue.NaN(format);

        int sign = left.Sign * right.Sign;
        if (left.Kind != TernaryFloatAluKind.Finite || right.Kind != TernaryFloatAluKind.Finite)
        {
            if (left.IsZero || right.IsZero)
                return TernaryFloatValue.NaN(format);
            return Infinity(format, sign);
        }

        var leftSignificand = TernaryDigitInteger.FromTritNumber(left.Significand);
        var rightSignificand = TernaryDigitInteger.FromTritNumber(right.Significand);
        var product = leftSignificand.Multiply(rightSignificand, metrics);
        if (product.IsZero)
            return Zero(format);

        int power = checked(left.Exponent + right.Exponent - 2 * (format.Precision - 1));
        metrics.ExponentOperations = checked(metrics.ExponentOperations + 1);
        return RoundRational(sign, product.Sign < 0 ? product.Negate(metrics) : product, One, power, format, rounding, metrics);
    }

    /// <summary>
    /// Represent finite division as a positive digit ratio plus sign and exponent difference;
    /// delegate exact remainder rounding and handle exceptional cases separately.
    /// </summary>
    /// <param name="left">Floating dividend.</param>
    /// <param name="right">Floating divisor.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <param name="metrics">Mutable metric accumulator.</param>
    /// <returns>Rounded quotient or applicable special value.</returns>
    private static TernaryFloatValue Divide(
        TernaryFloatValue left,
        TernaryFloatValue right,
        TernaryFloatTieMode rounding,
        FloatMetricsBuilder metrics)
    {
        var format = left.Format;
        if (left.Kind == TernaryFloatAluKind.NaN || right.Kind == TernaryFloatAluKind.NaN)
            return TernaryFloatValue.NaN(format);
        if (left.Kind != TernaryFloatAluKind.Finite && right.Kind != TernaryFloatAluKind.Finite)
            return TernaryFloatValue.NaN(format);
        if (right.IsZero)
        {
            if (left.IsZero)
                return TernaryFloatValue.NaN(format);
            return Infinity(format, left.Sign);
        }

        int sign = left.Sign * right.Sign;
        if (left.Kind != TernaryFloatAluKind.Finite)
            return Infinity(format, sign);
        if (right.Kind != TernaryFloatAluKind.Finite || left.IsZero)
            return Zero(format);

        var numerator = TernaryDigitInteger.FromTritNumber(left.Significand);
        var denominator = TernaryDigitInteger.FromTritNumber(right.Significand);
        if (numerator.Sign < 0)
            numerator = numerator.Negate(metrics);
        if (denominator.Sign < 0)
            denominator = denominator.Negate(metrics);
        int power = checked(left.Exponent - right.Exponent);
        metrics.ExponentOperations = checked(metrics.ExponentOperations + 1);
        return RoundRational(sign, numerator, denominator, power, format, rounding, metrics);
    }

    /// <summary>
    /// Round a positive digit ratio times a radix-three power, applying sign after magnitude
    /// selection. Compare the overflow midpoint, locate exponent, divide exactly and choose
    /// adjacent encodings including the wider exponent-boundary gap.
    /// </summary>
    /// <param name="sign">Sign of the result.</param>
    /// <param name="numerator">Nonnegative exact numerator digits.</param>
    /// <param name="denominator">Positive exact denominator digits.</param>
    /// <param name="power">Radix-three scale applied to the ratio.</param>
    /// <param name="format">Destination floating format.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <param name="metrics">Mutable metric accumulator.</param>
    /// <returns>Canonical rounded floating value, including underflow and overflow.</returns>
    private static TernaryFloatValue RoundRational(
        int sign,
        TernaryDigitInteger numerator,
        TernaryDigitInteger denominator,
        int power,
        TernaryFloatFormat format,
        TernaryFloatTieMode rounding,
        FloatMetricsBuilder metrics)
    {
        if (numerator.IsZero)
            return Zero(format);

        var maximum = TernaryDigitInteger.FromTritNumber(format.MaximumSignificand);
        int maximumPower = format.MaximumExponent - (format.Precision - 1);
        int beyondMaximum = CompareRatioToScaledInteger(numerator, denominator, power, maximum, maximumPower, metrics);
        if (beyondMaximum > 0)
        {
            var thresholdNumerator = numerator.Multiply(Two, metrics);
            var overflowThreshold = maximum.Add(
                TernaryDigitInteger.FromTritNumber(format.MinimumNormalSignificand).Shift(1, metrics),
                metrics);
            int thresholdComparison = CompareRatioToScaledInteger(
                thresholdNumerator, denominator, power, overflowThreshold, maximumPower, metrics);
            if (thresholdComparison > 0 ||
                thresholdComparison == 0 &&
                (rounding == TernaryFloatTieMode.EvenRank && format.IsOddMaximumRank()))
                return Infinity(format, sign);
            return Finite(format, sign, maximum, format.MaximumExponent);
        }

        int exponent = FindExponent(numerator, denominator, power, format, metrics);
        int scale = checked(power + format.Precision - 1 - exponent);
        metrics.ExponentOperations = checked(metrics.ExponentOperations + 1);
        var scaledNumerator = numerator;
        var scaledDenominator = denominator;
        if (scale >= 0)
            scaledNumerator = scaledNumerator.Shift(scale, metrics);
        else
            scaledDenominator = scaledDenominator.Shift(-scale, metrics);

        var (lower, remainder) = DividePositive(scaledNumerator, scaledDenominator, metrics);
        bool crossesExponent = lower.CompareTo(maximum, metrics) > 0;
        if (crossesExponent)
        {
            // The gap from H at e to L at e+1 is two significand units.
            remainder = scaledNumerator.Subtract(maximum.Multiply(scaledDenominator, metrics), metrics);
            lower = maximum;
        }
        if (remainder.IsZero)
            return Finite(format, sign, lower, exponent);

        var upper = crossesExponent ? TernaryDigitInteger.FromTritNumber(format.MinimumNormalSignificand) : lower.Add(One, metrics);
        int upperExponent = crossesExponent ? checked(exponent + 1) : exponent;
        var minimumNormal = TernaryDigitInteger.FromTritNumber(format.MinimumNormalSignificand);
        if (!crossesExponent && upper.CompareTo(maximum, metrics) > 0)
        {
            upper = minimumNormal;
            upperExponent = checked(exponent + 1);
            crossesExponent = true;
        }

        int midpointComparison = crossesExponent
            ? remainder.CompareTo(scaledDenominator, metrics)
            : remainder.Multiply(Two, metrics).CompareTo(scaledDenominator, metrics);
        bool chooseUpper = midpointComparison > 0 ||
            midpointComparison == 0 &&
            rounding == TernaryFloatTieMode.EvenRank &&
            format.IsOddPositiveRank(exponent, lower.ToTritNumber(format.Precision));
        return chooseUpper
            ? Finite(format, sign, upper, upperExponent)
            : Finite(format, sign, lower, exponent);
    }

    /// <summary>
    /// Binary-search for the highest finite exponent whose minimum normal value does not
    /// exceed the ratio; default to the minimum exponent for subnormals.
    /// </summary>
    /// <param name="numerator">Positive numerator digits.</param>
    /// <param name="denominator">Positive denominator digits.</param>
    /// <param name="power">Radix-three scale of the ratio.</param>
    /// <param name="format">Destination format.</param>
    /// <param name="metrics">Mutable metric accumulator.</param>
    /// <returns>Exponent selected for the finite ratio within the supported exponent range.</returns>
    private static int FindExponent(
        TernaryDigitInteger numerator,
        TernaryDigitInteger denominator,
        int power,
        TernaryFloatFormat format,
        FloatMetricsBuilder metrics)
    {
        var minimumNormal = TernaryDigitInteger.FromTritNumber(format.MinimumNormalSignificand);
        int best = format.MinimumExponent;
        int low = format.MinimumExponent;
        int high = format.MaximumExponent;
        metrics.ExponentOperations = checked(metrics.ExponentOperations + 2);
        while (low <= high)
        {
            int middle = low + (high - low) / 2;
            int comparison = CompareRatioToScaledInteger(
                numerator,
                denominator,
                power,
                minimumNormal,
                middle - (format.Precision - 1),
                metrics);
            metrics.ExponentOperations = checked(metrics.ExponentOperations + 1);
            if (comparison >= 0)
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        return best;
    }

    /// <summary>
    /// Cross-multiply and shift digit vectors to compare an exact scaled ratio against an
    /// integer significand times a power of three.
    /// </summary>
    /// <param name="numerator">Nonnegative exact numerator digits.</param>
    /// <param name="denominator">Positive exact denominator digits.</param>
    /// <param name="power">Radix-three power of the ratio.</param>
    /// <param name="significand">Integer significand to compare against.</param>
    /// <param name="significandPower">Radix-three power of the comparison significand.</param>
    /// <param name="metrics">Mutable metric accumulator.</param>
    /// <returns>Signed comparison of the scaled exact magnitudes.</returns>
    private static int CompareRatioToScaledInteger(
        TernaryDigitInteger numerator,
        TernaryDigitInteger denominator,
        int power,
        TernaryDigitInteger significand,
        int significandPower,
        FloatMetricsBuilder metrics)
    {
        int shift = checked(power - significandPower);
        var left = numerator;
        var right = denominator.Multiply(significand, metrics);
        if (shift >= 0)
            left = left.Shift(shift, metrics);
        else
            right = right.Shift(-shift, metrics);
        metrics.ExponentOperations = checked(metrics.ExponentOperations + 1);
        return left.CompareTo(right, metrics);
    }

    /// <summary>
    /// Divide nonnegative digit integers using radix-three shifted subtraction, normalize raw
    /// quotient digits to balanced form and retain the exact remainder.
    /// </summary>
    /// <param name="dividend">Nonnegative dividend digits.</param>
    /// <param name="divisor">Positive divisor digits.</param>
    /// <param name="metrics">Mutable metric accumulator.</param>
    /// <returns>Exact integer quotient and remainder.</returns>
    private static (TernaryDigitInteger Quotient, TernaryDigitInteger Remainder) DividePositive(
        TernaryDigitInteger dividend,
        TernaryDigitInteger divisor,
        FloatMetricsBuilder metrics)
    {
        if (divisor.IsZero)
            throw new DivideByZeroException();
        if (dividend.CompareTo(divisor, metrics) < 0)
            return (TernaryDigitInteger.Zero, dividend);

        int highestPosition = dividend.Length - divisor.Length;
        metrics.ObserveVector(highestPosition + 1);
        var rawDigits = new sbyte[highestPosition + 1];
        var remainder = dividend;
        for (int position = highestPosition; position >= 0; position--)
        {
            var shiftedDivisor = divisor.Shift(position, metrics);
            int quotientDigit = 0;
            while (remainder.CompareTo(shiftedDivisor, metrics) >= 0)
            {
                if (quotientDigit == 2)
                    throw new InvalidOperationException("A radix-3 quotient digit required more than two subtractions.");
                remainder = remainder.Subtract(shiftedDivisor, metrics);
                quotientDigit++;
                metrics.DivisionSubtractions = checked(metrics.DivisionSubtractions + 1);
            }
            rawDigits[position] = (sbyte)quotientDigit;
        }

        metrics.ObserveVector(rawDigits.Length + 1);
        var balancedDigits = new sbyte[rawDigits.Length + 1];
        int carry = 0;
        for (int i = 0; i < rawDigits.Length; i++)
        {
            int total = rawDigits[i] + carry;
            switch (total)
            {
                case 0:
                case 1:
                    balancedDigits[i] = (sbyte)total;
                    carry = 0;
                    break;
                case 2:
                    balancedDigits[i] = -1;
                    carry = 1;
                    break;
                case 3:
                    balancedDigits[i] = 0;
                    carry = 1;
                    break;
                default:
                    throw new InvalidOperationException("A raw quotient digit could not be balanced-normalized.");
            }
        }
        balancedDigits[rawDigits.Length] = (sbyte)carry;
        return (new TernaryDigitInteger(balancedDigits), remainder);
    }

    /// <summary>
    /// Apply sign and pad a rounded magnitude to the requested significand precision,
    /// canonicalizing zero independently of exponent.
    /// </summary>
    /// <param name="format">Destination format.</param>
    /// <param name="sign">Sign to apply to the magnitude.</param>
    /// <param name="magnitude">Nonnegative significand digits.</param>
    /// <param name="exponent">Canonical finite exponent.</param>
    /// <returns>Signed canonical finite value.</returns>
    private static TernaryFloatValue Finite(
        TernaryFloatFormat format,
        int sign,
        TernaryDigitInteger magnitude,
        int exponent)
    {
        if (magnitude.IsZero)
            return Zero(format);
        var signed = sign < 0 ? magnitude.Negate(null) : magnitude;
        return TernaryFloatValue.Finite(format, signed.ToTritNumber(format.Precision), exponent);
    }

    /// <summary>
    /// Construct the sole finite zero at the minimum exponent.
    /// </summary>
    /// <param name="format">Destination format.</param>
    /// <returns>Canonical zero at the format's minimum exponent.</returns>
    private static TernaryFloatValue Zero(TernaryFloatFormat format) =>
        TernaryFloatValue.Finite(format, TritNumber.Parse(new string('0', format.Precision)), format.MinimumExponent);

    /// <summary>
    /// Select the signed infinity encoding.
    /// </summary>
    /// <param name="format">Destination format.</param>
    /// <param name="sign">Negative to select negative infinity; otherwise positive.</param>
    /// <returns>Signed infinity.</returns>
    private static TernaryFloatValue Infinity(TernaryFloatFormat format, int sign) =>
        sign < 0 ? TernaryFloatValue.NegativeInfinity(format) : TernaryFloatValue.PositiveInfinity(format);

    /// <summary>
    /// Accumulates logical float digit-work metrics and optional complex-only
    /// individual-vector bounds.
    /// </summary>
    private sealed class FloatMetricsBuilder
    {
        public long FullAdderSteps;
        public long TritProducts;
        public long CompareDigitChecks;
        public long DigitwiseNegations;
        public long DivisionSubtractions;
        public long TritShiftPositions;
        public long ExponentOperations;

        // Only the new complex API requests the single-vector workspace
        // audit. Existing scalar outcomes and counter definitions are unchanged.
        public int VectorLimit;
        public int LargestVector;
        public int LargestExactCoefficient;

        /// <summary>
        /// When the complex workspace audit is active, enforce its per-vector width limit and
        /// update the maximum; not a total allocation counter.
        /// </summary>
        /// <param name="width">Temporary digit vector width to include in peak tracking.</param>
        public void ObserveVector(int width)
        {
            if (VectorLimit == 0) return;
            if (width > VectorLimit)
                throw new InvalidOperationException("Complex digit workspace exceeded its format bound.");
            LargestVector = Math.Max(LargestVector, width);
        }

        /// <summary>
        /// Snapshot the scalar work fields without changing their definitions for complex
        /// operations.
        /// </summary>
        /// <returns>Immutable snapshot of floating algorithm-work counters.</returns>
        public TernaryFloatAluMetrics ToMetrics() => new(
            FullAdderSteps,
            TritProducts,
            CompareDigitChecks,
            DigitwiseNegations,
            DivisionSubtractions,
            TritShiftPositions,
            ExponentOperations);
    }

    /// <summary>
    /// Private variable-width exact balanced integer workspace, trimmed at the high end and
    /// not constrained to the public TritNumber width.
    /// </summary>
    private sealed class TernaryDigitInteger
    {
        private readonly sbyte[] digits;
        /// <summary>
        /// Canonical internal one-digit zero.
        /// </summary>
        public static TernaryDigitInteger Zero { get; } = new([0]);
        /// <summary>
        /// Whether the trimmed digit vector represents zero.
        /// </summary>
        public bool IsZero => digits.Length == 1 && digits[0] == 0;
        /// <summary>
        /// Whether the integer value is odd, computed from the digit parity.
        /// </summary>
        public bool IsOdd
        {
            get
            {
                int nonzeroDigits = 0;
                foreach (sbyte digit in digits)
                    if (digit != 0)
                        nonzeroDigits++;
                return (nonzeroDigits & 1) != 0;
            }
        }
        /// <summary>
        /// Signed highest balanced digit, which determines the integer sign.
        /// </summary>
        public int Sign => digits[^1];
        /// <summary>
        /// Number of digits after removing redundant high zeroes.
        /// </summary>
        public int Length => digits.Length;

        /// <summary>
        /// Copy a nonempty low-first digit vector and remove high zero trits while retaining
        /// one digit for zero; internal callers supply balanced digits.
        /// </summary>
        /// <param name="digits">Signed digits in least-significant-first order, trimmed to canonical length.</param>
        public TernaryDigitInteger(sbyte[] digits)
        {
            if (digits.Length == 0)
                throw new ArgumentException("A digit vector must contain at least one trit.", nameof(digits));
            int length = digits.Length;
            while (length > 1 && digits[length - 1] == 0)
                length--;
            this.digits = digits.AsSpan(0, length).ToArray();
        }

        /// <summary>
        /// Copy a fixed-width immutable TritNumber into the trimmed exact arithmetic
        /// workspace.
        /// </summary>
        /// <param name="value">Fixed-width balanced ternary input.</param>
        /// <returns>Internal exact integer with redundant high zeros removed.</returns>
        public static TernaryDigitInteger FromTritNumber(TritNumber value)
        {
            var result = new sbyte[value.Width];
            for (int i = 0; i < result.Length; i++)
                result[i] = value.GetDigit(i);
            return new(result);
        }

        /// <summary>
        /// Reject precision overflow and zero-extend the trimmed vector to a fixed-width
        /// TritNumber via its textual representation.
        /// </summary>
        /// <param name="width">Requested fixed output width.</param>
        /// <returns>Balanced ternary number padded to that width.</returns>
        public TritNumber ToTritNumber(int width)
        {
            if (digits.Length > width)
                throw new OverflowException("Float significand does not fit its precision.");
            var text = new char[width];
            for (int i = 0; i < width; i++)
                text[width - i - 1] = DigitAt(i) switch
                {
                    -1 => '-',
                    0 => '0',
                    1 => '+',
                    _ => throw new InvalidOperationException("Ternary integer contains an invalid trit.")
                };
            return TritNumber.Parse(new string(text));
        }

        /// <summary>
        /// Zero-extend operands to common width, add by a full-adder chain and retain a
        /// possible new high carry.
        /// </summary>
        /// <param name="other">Exact integer addend.</param>
        /// <param name="metrics">Optional mutable metric accumulator; null suppresses counting.</param>
        /// <returns>Exact balanced sum.</returns>
        public TernaryDigitInteger Add(TernaryDigitInteger other, FloatMetricsBuilder? metrics)
        {
            int width = Math.Max(digits.Length, other.digits.Length);
            metrics?.ObserveVector(width + 1);
            var sum = new sbyte[width + 1];
            sbyte carry = 0;
            for (int i = 0; i < width; i++)
            {
                (sum[i], carry) = AddTrits(DigitAt(i), other.DigitAt(i), carry);
                if (metrics is not null)
                    metrics.FullAdderSteps = checked(metrics.FullAdderSteps + 1);
            }
            sum[width] = carry;
            return new(sum);
        }

        /// <summary>
        /// Subtract exactly by negating the right operand and adding with extended width.
        /// </summary>
        /// <param name="other">Exact integer subtrahend.</param>
        /// <param name="metrics">Mutable metric accumulator.</param>
        /// <returns>Exact balanced difference.</returns>
        public TernaryDigitInteger Subtract(TernaryDigitInteger other, FloatMetricsBuilder metrics) =>
            Add(other.Negate(metrics), metrics);

        /// <summary>
        /// Accumulate schoolbook digit products and propagate carries in an extended
        /// workspace, counting each product and full-adder use.
        /// </summary>
        /// <param name="other">Exact integer factor.</param>
        /// <param name="metrics">Mutable metric accumulator.</param>
        /// <returns>Exact balanced product.</returns>
        public TernaryDigitInteger Multiply(TernaryDigitInteger other, FloatMetricsBuilder metrics)
        {
            int width = checked(digits.Length + other.digits.Length + 1);
            metrics.ObserveVector(width);
            var product = new sbyte[width];
            for (int i = 0; i < digits.Length; i++)
            for (int j = 0; j < other.digits.Length; j++)
            {
                metrics.TritProducts = checked(metrics.TritProducts + 1);
                sbyte term = MultiplyTrits(digits[i], other.digits[j]);
                if (term == 0)
                    continue;

                int position = i + j;
                sbyte carry = 0;
                (product[position], carry) = AddTrits(product[position], term, carry);
                metrics.FullAdderSteps = checked(metrics.FullAdderSteps + 1);
                position++;
                while (carry != 0)
                {
                    if (position >= product.Length)
                        throw new InvalidOperationException("Float product workspace overflowed.");
                    (product[position], carry) = AddTrits(product[position], 0, carry);
                    metrics.FullAdderSteps = checked(metrics.FullAdderSteps + 1);
                    position++;
                }
            }
            return new(product);
        }

        /// <summary>
        /// Return a digitwise sign reversal and record work when a metrics accumulator is
        /// supplied.
        /// </summary>
        /// <param name="metrics">Optional mutable metric accumulator; null suppresses counting.</param>
        /// <returns>Exact integer with each digit negated.</returns>
        public TernaryDigitInteger Negate(FloatMetricsBuilder? metrics)
        {
            metrics?.ObserveVector(digits.Length);
            var result = new sbyte[digits.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = (sbyte)-digits[i];
            if (metrics is not null)
                metrics.DigitwiseNegations = checked(metrics.DigitwiseNegations + result.Length);
            return new(result);
        }

        /// <summary>
        /// Multiply by a nonnegative power of three by inserting low zero digits, counting
        /// shifted positions and checking workspace width.
        /// </summary>
        /// <param name="positions">Number of radix-three positions to shift left.</param>
        /// <param name="metrics">Mutable metric accumulator.</param>
        /// <returns>Exact integer scaled by three to the given power.</returns>
        public TernaryDigitInteger Shift(int positions, FloatMetricsBuilder metrics)
        {
            if (positions < 0)
                throw new ArgumentOutOfRangeException(nameof(positions));
            if (positions == 0 || IsZero)
                return this;
            metrics.TritShiftPositions = checked(metrics.TritShiftPositions + positions);
            int width = checked(digits.Length + positions);
            metrics.ObserveVector(width);
            var result = new sbyte[width];
            Array.Copy(digits, 0, result, positions, digits.Length);
            return new(result);
        }

        /// <summary>
        /// Compare two trimmed signed vectors with virtual zero extension, scanning from the
        /// most significant position.
        /// </summary>
        /// <param name="other">Other exact integer.</param>
        /// <param name="metrics">Optional mutable metric accumulator; null suppresses counting.</param>
        /// <returns>Minus one, zero or plus one according to numeric ordering.</returns>
        public int CompareTo(TernaryDigitInteger other, FloatMetricsBuilder? metrics)
        {
            int width = Math.Max(digits.Length, other.digits.Length);
            for (int i = width - 1; i >= 0; i--)
            {
                if (metrics is not null)
                    metrics.CompareDigitChecks = checked(metrics.CompareDigitChecks + 1);
                if (DigitAt(i) != other.DigitAt(i))
                    return DigitAt(i) < other.DigitAt(i) ? -1 : 1;
            }
            return 0;
        }

        /// <summary>
        /// Read a digit or supply zero beyond the current trimmed width.
        /// </summary>
        /// <param name="position">Zero-based position from the least significant digit.</param>
        /// <returns>Digit at that position, or zero beyond the vector.</returns>
        private sbyte DigitAt(int position) => position < digits.Length ? digits[position] : (sbyte)0;

        /// <summary>
        /// Normalize the three-trit total into its balanced residue and carry.
        /// </summary>
        /// <param name="left">Left balanced trit.</param>
        /// <param name="right">Right balanced trit.</param>
        /// <param name="carryIn">Incoming balanced carry.</param>
        /// <returns>Balanced sum digit and outgoing carry.</returns>
        private static (sbyte Sum, sbyte Carry) AddTrits(sbyte left, sbyte right, sbyte carryIn)
        {
            int total = left + right + carryIn;
            int sum = total % 3;
            if (sum == 2) sum = -1;
            else if (sum == -2) sum = 1;
            return ((sbyte)sum, (sbyte)((total - sum) / 3));
        }

        /// <summary>
        /// Apply the single-trit product table to already valid input digits.
        /// </summary>
        /// <param name="left">Left balanced trit.</param>
        /// <param name="right">Right balanced trit.</param>
        /// <returns>Single-trit product.</returns>
        private static sbyte MultiplyTrits(sbyte left, sbyte right) => (left, right) switch
        {
            (-1, -1) or (1, 1) => 1,
            (-1, 1) or (1, -1) => -1,
            _ => 0
        };
    }
}
