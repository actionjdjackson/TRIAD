namespace Triad.TernaryAlu;

/// <summary>Immutable pair of canonical F27 components; not a guest handle or register ABI.</summary>
public sealed class TernaryComplexValue
{
    /// <summary>
    /// Digit-oriented floating-point real component.
    /// </summary>
    public TernaryFloatValue Real { get; }
    /// <summary>
    /// Digit-oriented floating-point imaginary coefficient.
    /// </summary>
    public TernaryFloatValue Imaginary { get; }
    /// <summary>
    /// Shared format of the components.
    /// </summary>
    public TernaryFloatFormat Format => Real.Format;

    /// <summary>
    /// Validate matching canonical components and admit only the two supported F27 formats.
    /// </summary>
    /// <param name="real">Real floating value.</param>
    /// <param name="imaginary">Imaginary floating value of the same format.</param>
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

/// <summary>
/// Selects the four binary operations of the standalone complex digit ALU.
/// </summary>
public enum TernaryComplexAluOperation { Add, Subtract, Multiply, Divide }

/// <summary>Digit work and largest individual dense vectors, not total live storage or hardware cycles.
/// Vector width includes the component width even when no scratch is needed.
/// Product/sum width counts only exact product-form coefficients, or zero if none.
/// </summary>
/// <param name="DigitWork">Aggregate digit arithmetic work.</param>
/// <param name="LargestProductSumCoefficientTrits">Largest exact product-sum coefficient width observed.</param>
/// <param name="LargestVectorTrits">Largest temporary digit vector width observed.</param>
public readonly record struct TernaryComplexAluMetrics(
    TernaryFloatAluMetrics DigitWork,
    int LargestProductSumCoefficientTrits,
    int LargestVectorTrits);

/// <summary>
/// Contains a canonical complex result and its digit-work and individual-vector metrics.
/// </summary>
/// <param name="Value">Computed complex value.</param>
/// <param name="Metrics">Measured complex arithmetic work.</param>
public sealed record TernaryComplexAluOutcome(TernaryComplexValue Value, TernaryComplexAluMetrics Metrics);

/// <summary>Standalone, once-rounded digit-level complex arithmetic (CX5B1).</summary>
public static class BalancedTernaryComplexAlu
{
    /// <summary>
    /// Dispatch to the shared digit kernel for checked-format, once-rounded complex
    /// arithmetic.
    /// </summary>
    /// <param name="operation">Complex arithmetic operation.</param>
    /// <param name="left">Left complex operand.</param>
    /// <param name="right">Right operand in the same format.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <returns>Complex result and measured digit work.</returns>
    public static TernaryComplexAluOutcome Run(TernaryComplexAluOperation operation,
        TernaryComplexValue left, TernaryComplexValue right, TernaryFloatTieMode rounding) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.Run(operation, left, right, rounding);

    /// <summary>
    /// Negate both components using exact sign reversal.
    /// </summary>
    /// <param name="value">Complex value to negate.</param>
    /// <returns>Value with both components negated and measured work.</returns>
    public static TernaryComplexAluOutcome Negate(TernaryComplexValue value) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.Negate(value, conjugate: false);

    /// <summary>
    /// Preserve the real component and negate the imaginary component.
    /// </summary>
    /// <param name="value">Complex value to conjugate.</param>
    /// <returns>Value with only the imaginary component negated and measured work.</returns>
    public static TernaryComplexAluOutcome Conjugate(TernaryComplexValue value) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.Negate(value, conjugate: true);

    /// <summary>
    /// Return the once-rounded sum of squared components, with metrics.
    /// </summary>
    /// <param name="value">Complex operand.</param>
    /// <param name="rounding">Midpoint tie policy.</param>
    /// <returns>Rounded squared magnitude and measured work.</returns>
    public static (TernaryFloatValue Value, TernaryComplexAluMetrics Metrics) AbsSquared(
        TernaryComplexValue value, TernaryFloatTieMode rounding) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.AbsSquared(value, rounding);

    /// <summary>
    /// Compare components numerically, returning false on NaN and reporting the comparison
    /// work.
    /// </summary>
    /// <param name="left">Left complex operand.</param>
    /// <param name="right">Right complex operand of matching format.</param>
    /// <returns>Numeric equality result and measured work; NaN is unequal.</returns>
    public static (bool Value, TernaryComplexAluMetrics Metrics) NumericEquals(
        TernaryComplexValue left, TernaryComplexValue right) =>
        BalancedTernaryFloatAlu.ComplexArithmetic.NumericEquals(left, right);
}

// Keep the exact digit primitives, quotient/remainder and scalar rounder private
// to the ALU. Complex operations have access to the same kernel, not the
// reference floating-point library or a cascade of rounded scalar products.
/// <summary>
/// Digit-oriented ternary floating ALU, extended with exact complex product-sum arithmetic.
/// </summary>
public static partial class BalancedTernaryFloatAlu
{
    /// <summary>
    /// Implements the complex operations within the scalar digit kernel, keeping exact
    /// products and norms unrounded until the result components are chosen.
    /// </summary>
    internal static class ComplexArithmetic
    {
        /// <summary>
        /// Represents an exact signed digit integer multiplied by three raised to a host
        /// integer power.
        /// </summary>
        /// <param name="Coefficient">Exact signed balanced integer coefficient.</param>
        /// <param name="Power">Radix-three power scaling the coefficient.</param>
        private readonly record struct ScaledInteger(TernaryDigitInteger Coefficient, int Power);

        /// <summary>
        /// Set a conservative individual-vector width bound for the allowed formats and
        /// initialize maximum width to component precision.
        /// </summary>
        /// <param name="format">Format controlling the initial metric vector size.</param>
        /// <returns>Fresh metric accumulator for complex arithmetic.</returns>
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

        /// <summary>
        /// Snapshot shared digit-work counts and the largest exact product/sum coefficient
        /// and audited vector.
        /// </summary>
        /// <param name="metrics">Mutable floating arithmetic metric accumulator.</param>
        /// <returns>Complex metrics snapshot including peak coefficient and vector widths.</returns>
        private static TernaryComplexAluMetrics Metrics(FloatMetricsBuilder metrics) =>
            new(metrics.ToMetrics(), metrics.LargestExactCoefficient, metrics.LargestVector);

        /// <summary>
        /// Reject null or mismatched-format complex operands before any special-value
        /// shortcut.
        /// </summary>
        /// <param name="left">First complex operand.</param>
        /// <param name="right">Second operand required to have the same format.</param>
        private static void ValidatePair(TernaryComplexValue left, TernaryComplexValue right)
        {
            ArgumentNullException.ThrowIfNull(left);
            ArgumentNullException.ThrowIfNull(right);
            if (left.Format != right.Format)
                throw new ArgumentException("Complex operands must have the same format.", nameof(right));
        }

        /// <summary>
        /// Reject unrecognized nearest-rounding tie policies.
        /// </summary>
        /// <param name="rounding">Candidate midpoint tie policy to validate.</param>
        private static void ValidateRounding(TernaryFloatTieMode rounding)
        {
            if (!Enum.IsDefined(rounding))
                throw new ArgumentOutOfRangeException(nameof(rounding));
        }

        /// <summary>
        /// Validate and dispatch the requested operation, sharing one metrics accumulator
        /// across both components.
        /// </summary>
        /// <param name="operation">Complex binary operation.</param>
        /// <param name="left">Left complex operand.</param>
        /// <param name="right">Right operand of matching format.</param>
        /// <param name="rounding">Midpoint tie policy.</param>
        /// <returns>Computed complex value and measured work.</returns>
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

        /// <summary>
        /// Test whether a scalar component admits exact finite digit arithmetic.
        /// </summary>
        /// <param name="value">Digit-oriented float operand.</param>
        /// <returns>True for finite values, including zero.</returns>
        private static bool IsFinite(TernaryFloatValue value) => value.Kind == TernaryFloatAluKind.Finite;
        /// <summary>
        /// Test whether both components are finite.
        /// </summary>
        /// <param name="value">Complex operand.</param>
        /// <returns>True if both components are finite.</returns>
        private static bool IsFinite(TernaryComplexValue value) => IsFinite(value.Real) && IsFinite(value.Imaginary);

        /// <summary>
        /// Handle zero, infinite and NaN divisors first. For finite pairs use the exact
        /// squared norm and unrounded product sums; nonfinite numerators are classified per
        /// term.
        /// </summary>
        /// <param name="left">Complex dividend.</param>
        /// <param name="right">Complex divisor.</param>
        /// <param name="rounding">Midpoint tie policy.</param>
        /// <param name="metrics">Mutable metric accumulator.</param>
        /// <returns>Complex quotient according to finite and special-value rules.</returns>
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

        /// <summary>
        /// Combine two products with the requested sign and optional exact positive
        /// denominator, resolving exceptional terms separately and rounding each finite
        /// component only once.
        /// </summary>
        /// <param name="a">First factor of the left product.</param>
        /// <param name="b">Second factor of the left product.</param>
        /// <param name="c">First factor of the right product.</param>
        /// <param name="d">Second factor of the right product.</param>
        /// <param name="subtract">True to subtract, false to add the right product.</param>
        /// <param name="rounding">Midpoint tie policy.</param>
        /// <param name="metrics">Mutable metric accumulator.</param>
        /// <param name="denominator">Optional exact scaled divisor.</param>
        /// <returns>Rounded component, combining exact finite products before rounding.</returns>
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

        /// <summary>
        /// Compute the signed exact product coefficient and its combined radix-three power;
        /// observe the coefficient width.
        /// </summary>
        /// <param name="a">First finite floating factor.</param>
        /// <param name="b">Second finite floating factor.</param>
        /// <param name="metrics">Mutable metric accumulator.</param>
        /// <returns>Exact scaled product before rounding.</returns>
        private static ScaledInteger Product(TernaryFloatValue a, TernaryFloatValue b, FloatMetricsBuilder metrics)
        {
            var coefficient = TernaryDigitInteger.FromTritNumber(a.Significand)
                .Multiply(TernaryDigitInteger.FromTritNumber(b.Significand), metrics);
            int power = checked(a.Exponent + b.Exponent - 2 * (a.Format.Precision - 1));
            metrics.ExponentOperations++;
            ObserveExact(coefficient, metrics);
            return new(coefficient, power);
        }

        /// <summary>
        /// Align nonzero products to a common radix-three power and add or subtract
        /// coefficients exactly, bypassing unnecessary zero alignments.
        /// </summary>
        /// <param name="a">First factor of the left product.</param>
        /// <param name="b">Second factor of the left product.</param>
        /// <param name="c">First factor of the right product.</param>
        /// <param name="d">Second factor of the right product.</param>
        /// <param name="subtract">True to subtract the second product.</param>
        /// <param name="metrics">Mutable metric accumulator.</param>
        /// <returns>Exact scaled sum or difference of the products.</returns>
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

        /// <summary>
        /// Record the largest trimmed exact product or sum coefficient observed, separate
        /// from scratch vector width.
        /// </summary>
        /// <param name="coefficient">Exact intermediate coefficient being observed.</param>
        /// <param name="metrics">Metric accumulator whose peak coefficient width is updated.</param>
        private static void ObserveExact(TernaryDigitInteger coefficient, FloatMetricsBuilder metrics) =>
            metrics.LargestExactCoefficient = Math.Max(metrics.LargestExactCoefficient, coefficient.Length);

        /// <summary>
        /// Apply exact component sign changes with one complex metrics accumulator, leaving
        /// the real component intact for conjugation.
        /// </summary>
        /// <param name="value">Complex operand.</param>
        /// <param name="conjugate">True to negate only the imaginary component; false to negate both.</param>
        /// <returns>Transformed value and measured work.</returns>
        internal static TernaryComplexAluOutcome Negate(TernaryComplexValue value, bool conjugate)
        {
            ArgumentNullException.ThrowIfNull(value);
            var metrics = CreateMetrics(value.Format);
            // Reverse the finite digit vector or infinity sign of one component; preserve
            // NaN.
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

        /// <summary>
        /// Validate rounding and combine the two squares through the exact product-sum
        /// kernel.
        /// </summary>
        /// <param name="value">Complex operand.</param>
        /// <param name="rounding">Midpoint tie policy.</param>
        /// <returns>Squared magnitude and measured digit work.</returns>
        internal static (TernaryFloatValue Value, TernaryComplexAluMetrics Metrics) AbsSquared(
            TernaryComplexValue value, TernaryFloatTieMode rounding)
        {
            ArgumentNullException.ThrowIfNull(value);
            ValidateRounding(rounding);
            var metrics = CreateMetrics(value.Format);
            var result = Combine(value.Real, value.Real, value.Imaginary, value.Imaginary, false, rounding, metrics);
            return (result, Metrics(metrics));
        }

        /// <summary>
        /// Validate the pair and compare canonical component encodings using the same
        /// classification and digit-work rules.
        /// </summary>
        /// <param name="left">Left complex operand.</param>
        /// <param name="right">Right complex operand.</param>
        /// <returns>Componentwise numeric equality and measured work.</returns>
        internal static (bool Value, TernaryComplexAluMetrics Metrics) NumericEquals(
            TernaryComplexValue left, TernaryComplexValue right)
        {
            ValidatePair(left, right);
            var metrics = CreateMetrics(left.Format);
            // Reject NaN or differing classifications; compare canonical finite exponents and
            // digits while counting inspections.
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
