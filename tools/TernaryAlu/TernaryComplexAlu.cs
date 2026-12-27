namespace Triad.TernaryAlu;

/// <summary>Immutable pair of canonical F27 components; not a guest handle or register ABI.</summary>
public sealed class TernaryComplexValue
{
    public TernaryFloatValue Real { get; }
    public TernaryFloatValue Imaginary { get; }
    public TernaryFloatFormat Format => Real.Format;

    public TernaryComplexValue(TernaryFloatValue real, TernaryFloatValue imaginary)
    {
        ArgumentNullException.ThrowIfNull(real);
        ArgumentNullException.ThrowIfNull(imaginary);
        if (real.Format != imaginary.Format)
            throw new ArgumentException("Complex components must have the same format.", nameof(imaginary));
        if (real.Format is not ({ Precision: 18, ExponentWidth: 9 } or { Precision: 21, ExponentWidth: 6 }))
            throw new NotSupportedException("Complex ALU requires tf<18,9> or tf<21,6>.");
        Real = real;
        Imaginary = imaginary;
    }
}

public enum TernaryComplexAluOperation { Add, Subtract, Multiply, Divide }

/// <summary>Digit work and largest individual dense vectors, not total live storage or hardware cycles.
/// Vector width includes the component width even when no scratch is needed.
/// Product/sum width counts only exact product-form coefficients, or zero if none.
/// </summary>
public readonly record struct TernaryComplexAluMetrics(
    TernaryFloatAluMetrics DigitWork,
    int LargestProductSumCoefficientTrits,
    int LargestVectorTrits);

public sealed record TernaryComplexAluOutcome(TernaryComplexValue Value, TernaryComplexAluMetrics Metrics);

/// <summary>Standalone, once-rounded digit-level complex arithmetic (CX5B1).</summary>
public static class BalancedTernaryComplexAlu
{
    public static TernaryComplexAluOutcome Run(TernaryComplexAluOperation operation,
        TernaryComplexValue left, TernaryComplexValue right, TernaryFloatTieMode rounding) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.Run(operation, left, right, rounding);

    public static TernaryComplexAluOutcome Negate(TernaryComplexValue value) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.Negate(value, conjugate: false);

    public static TernaryComplexAluOutcome Conjugate(TernaryComplexValue value) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.Negate(value, conjugate: true);

    public static (TernaryFloatValue Value, TernaryComplexAluMetrics Metrics) AbsSquared(
        TernaryComplexValue value, TernaryFloatTieMode rounding) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.AbsSquared(value, rounding);

    public static (bool Value, TernaryComplexAluMetrics Metrics) NumericEquals(
        TernaryComplexValue left, TernaryComplexValue right) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.NumericEquals(left, right);
}

// Keep the exact digit primitives, quotient/remainder and scalar rounder private
// to the ALU. Complex operations have access to the same kernel, not the
// reference floating-point library or a cascade of rounded scalar products.
public static partial class BalancedTernaryFloatAlu
{
    internal static class ComplexArithmetic
    {
        private readonly record struct ScaledInteger(TernaryDigitInteger Coefficient, int Power);

        private static FloatMetricsBuilder CreateMetrics(TernaryFloatFormat format)
        {
            int span = format.MaximumExponent - format.MinimumExponent;
            // Conservative bound for two aligned products, ratio comparisons,
            // scaling to a target exponent, and quotient/remainder work.
            // The two allowed formats both have a finite, bounded span.
            int exponentMagnitude = Math.Max(-format.MinimumExponent, format.MaximumExponent);
            var metrics = new FloatMetricsBuilder
            {
                VectorLimit = checked(4 * span + 5 * format.Precision + 2 * exponentMagnitude + 32),
                LargestVector = format.Precision
            };
            return metrics;
        }

        private static TernaryComplexAluMetrics Metrics(FloatMetricsBuilder metrics) =>
            new(metrics.ToMetrics(), metrics.LargestExactCoefficient, metrics.LargestVector);

        private static void ValidatePair(TernaryComplexValue left, TernaryComplexValue right)
        {
            ArgumentNullException.ThrowIfNull(left);
            ArgumentNullException.ThrowIfNull(right);
            if (left.Format != right.Format)
                throw new ArgumentException("Complex operands must have the same format.", nameof(right));
        }

        private static void ValidateRounding(TernaryFloatTieMode rounding)
        {
            if (!Enum.IsDefined(rounding))
                throw new ArgumentOutOfRangeException(nameof(rounding));
        }

        internal static TernaryComplexAluOutcome Run(TernaryComplexAluOperation operation,
            TernaryComplexValue left, TernaryComplexValue right, TernaryFloatTieMode rounding)
        {
            ValidatePair(left, right);
            if (!Enum.IsDefined(operation))
                throw new ArgumentOutOfRangeException(nameof(operation));
            ValidateRounding(rounding);
            var metrics = CreateMetrics(left.Format);
            var (a, b, c, d) = (left.Real, left.Imaginary, right.Real, right.Imaginary);
            var result = operation switch
            {
                TernaryComplexAluOperation.Add => new TernaryComplexValue(
                    AddOrSubtract(a, c, false, rounding, metrics),
                    AddOrSubtract(b, d, false, rounding, metrics)),
                TernaryComplexAluOperation.Subtract => new TernaryComplexValue(
                    AddOrSubtract(a, c, true, rounding, metrics),
                    AddOrSubtract(b, d, true, rounding, metrics)),
                TernaryComplexAluOperation.Multiply => new TernaryComplexValue(
                    Combine(a, c, b, d, true, rounding, metrics),
                    Combine(a, d, b, c, false, rounding, metrics)),
                TernaryComplexAluOperation.Divide => DividePair(left, right, rounding, metrics),
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
            return new(result, Metrics(metrics));
        }

        private static bool IsFinite(TernaryFloatValue value) => value.Kind == TernaryFloatAluKind.Finite;
        private static bool IsFinite(TernaryComplexValue value) => IsFinite(value.Real) && IsFinite(value.Imaginary);

        private static TernaryComplexValue DividePair(TernaryComplexValue left, TernaryComplexValue right,
            TernaryFloatTieMode rounding, FloatMetricsBuilder metrics)
        {
            var (a, b, c, d) = (left.Real, left.Imaginary, right.Real, right.Imaginary);
            if (!IsFinite(right) || (c.IsZero && d.IsZero))
            {
                bool infiniteDivisor = !IsFinite(right) && c.Kind != TernaryFloatAluKind.NaN &&
                    d.Kind != TernaryFloatAluKind.NaN;
                var result = infiniteDivisor && IsFinite(left) ? Zero(left.Format) : TernaryFloatValue.NaN(left.Format);
                return new(result, result);
            }

            // A special numerator cannot produce a finite component here; its
            // terms are classified independently without rounding a finite one.
            ScaledInteger? norm = IsFinite(left)
                ? SumProducts(c, c, d, d, false, metrics)
                : null;
            if (norm is { } denominator && denominator.Coefficient.Sign <= 0)
                throw new InvalidOperationException("Nonzero finite divisor must have a positive exact squared norm.");
            return new(
                Combine(a, c, b, d, false, rounding, metrics, norm),
                Combine(b, c, a, d, true, rounding, metrics, norm));
        }

        private static TernaryFloatValue Combine(TernaryFloatValue a, TernaryFloatValue b,
            TernaryFloatValue c, TernaryFloatValue d, bool subtract, TernaryFloatTieMode rounding,
            FloatMetricsBuilder metrics, ScaledInteger? denominator = null)
        {
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c) || !IsFinite(d))
            {
                // A mathematically finite companion cannot affect an infinity
                // or NaN term, even if individually rounding it would overflow.
                TernaryFloatValue SpecialTerm(TernaryFloatValue u, TernaryFloatValue v) =>
                    IsFinite(u) && IsFinite(v) ? Zero(u.Format) : Multiply(u, v, rounding, metrics);
                return AddOrSubtract(SpecialTerm(a, b), SpecialTerm(c, d), subtract, rounding, metrics);
            }

            var sum = SumProducts(a, b, c, d, subtract, metrics);
            var numerator = sum.Coefficient;
            if (numerator.IsZero)
                return Zero(a.Format);
            int sign = numerator.Sign;
            if (sign < 0)
                numerator = numerator.Negate(metrics);
            int power = sum.Power;
            if (denominator is { } scale)
            {
                power = checked(power - scale.Power);
                metrics.ExponentOperations++;
            }
            return RoundRational(sign, numerator, denominator?.Coefficient ?? One,
                power, a.Format, rounding, metrics);
        }

        private static ScaledInteger Product(TernaryFloatValue a, TernaryFloatValue b, FloatMetricsBuilder metrics)
        {
            var coefficient = TernaryDigitInteger.FromTritNumber(a.Significand)
                .Multiply(TernaryDigitInteger.FromTritNumber(b.Significand), metrics);
            int power = checked(a.Exponent + b.Exponent - 2 * (a.Format.Precision - 1));
            metrics.ExponentOperations++;
            ObserveExact(coefficient, metrics);
            return new(coefficient, power);
        }

        private static ScaledInteger SumProducts(TernaryFloatValue a, TernaryFloatValue b,
            TernaryFloatValue c, TernaryFloatValue d, bool subtract, FloatMetricsBuilder metrics)
        {
            var left = Product(a, b, metrics);
            var right = Product(c, d, metrics);
            var r = subtract ? right.Coefficient.Negate(metrics) : right.Coefficient;
            // Zero products have no scale requirement. Avoid materializing
            // large leading-zero alignments associated with canonical zero.
            if (r.IsZero) return left;
            if (left.Coefficient.IsZero) return new(r, right.Power);

            int commonPower = Math.Min(left.Power, right.Power);
            metrics.ExponentOperations += 3;
            var l = left.Coefficient.Shift(left.Power - commonPower, metrics);
            r = r.Shift(right.Power - commonPower, metrics);
            ObserveExact(l, metrics);
            ObserveExact(r, metrics);
            var sum = l.Add(r, metrics);
            ObserveExact(sum, metrics);
            return new(sum, commonPower);
        }

        private static void ObserveExact(TernaryDigitInteger coefficient, FloatMetricsBuilder metrics) =>
            metrics.LargestExactCoefficient = Math.Max(metrics.LargestExactCoefficient, coefficient.Length);

        internal static TernaryComplexAluOutcome Negate(TernaryComplexValue value, bool conjugate)
        {
            ArgumentNullException.ThrowIfNull(value);
            var metrics = CreateMetrics(value.Format);
            TernaryFloatValue NegateComponent(TernaryFloatValue v) => v.Kind switch
            {
                TernaryFloatAluKind.NaN => v,
                TernaryFloatAluKind.PositiveInfinity => TernaryFloatValue.NegativeInfinity(v.Format),
                TernaryFloatAluKind.NegativeInfinity => TernaryFloatValue.PositiveInfinity(v.Format),
                _ => TernaryFloatValue.Finite(v.Format,
                    TernaryDigitInteger.FromTritNumber(v.Significand).Negate(metrics).ToTritNumber(v.Format.Precision),
                    v.Exponent)
            };
            return new(new(conjugate ? value.Real : NegateComponent(value.Real),
                NegateComponent(value.Imaginary)), Metrics(metrics));
        }

        internal static (TernaryFloatValue Value, TernaryComplexAluMetrics Metrics) AbsSquared(
            TernaryComplexValue value, TernaryFloatTieMode rounding)
        {
            ArgumentNullException.ThrowIfNull(value);
            ValidateRounding(rounding);
            var metrics = CreateMetrics(value.Format);
            var result = Combine(value.Real, value.Real, value.Imaginary, value.Imaginary, false, rounding, metrics);
            return (result, Metrics(metrics));
        }

        internal static (bool Value, TernaryComplexAluMetrics Metrics) NumericEquals(
            TernaryComplexValue left, TernaryComplexValue right)
        {
            ValidatePair(left, right);
            var metrics = CreateMetrics(left.Format);
            bool Same(TernaryFloatValue a, TernaryFloatValue b)
            {
                if (a.Kind == TernaryFloatAluKind.NaN || a.Kind != b.Kind) return false;
                if (a.Kind != TernaryFloatAluKind.Finite) return true;
                metrics.ExponentOperations++;
                if (a.Exponent != b.Exponent) return false;
                // Validated finite encodings are canonical, including zero.
                for (int i = a.Format.Precision - 1; i >= 0; i--)
                {
                    metrics.CompareDigitChecks++;
                    if (a.Significand.GetDigit(i) != b.Significand.GetDigit(i)) return false;
                }
                return true;
            }
            return (Same(left.Real, right.Real) && Same(left.Imaginary, right.Imaginary), Metrics(metrics));
        }
    }
}
