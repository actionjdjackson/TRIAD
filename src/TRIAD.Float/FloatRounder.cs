
using System;
using System.Numerics;

namespace Triad.Float;

/// <summary>
/// Reference conversion from exact rational numbers to canonical ternary floating-point
/// encodings. Select neighboring representable magnitudes and resolve midpoint ties without
/// binary floating-point arithmetic.
/// </summary>
public static class FloatRounder
{
    /// <summary>
    /// Computes the exact rational value represented by
    /// a significand and exponent.
    /// </summary>
    /// <param name="f">Format defining the significand width.</param>
    /// <param name="e">Exponent in the ternary encoding.</param>
    /// <param name="m">Signed integer significand.</param>
    /// <returns>Exact rational equal to m times three raised to e minus (P minus one).</returns>
    private static Rational Value(
        FloatFormat f,
        int e,
        BigInteger m)
    {
        int power = checked(e - (f.P - 1));

        return power >= 0
            ? Rational.FromInteger(
                m * BigInteger.Pow(3, power))
            : new Rational(
                m, BigInteger.Pow(3, -power));
    }

    /// <summary>
    /// Handles finite results beyond the maximum
    /// representable magnitude using the proposed
    /// TRIAD v0.4.1 overflow threshold.
    /// </summary>
    /// <param name="magnitude">Positive exact magnitude exceeding the largest finite value.</param>
    /// <param name="f">Destination format.</param>
    /// <param name="sign">Sign of the original input (minus one or plus one).</param>
    /// <param name="mode">Midpoint tie policy.</param>
    /// <returns>Signed maximum finite value or signed infinity, selected at the overflow threshold.</returns>
    private static TernaryFloat RoundOverflow(
        Rational magnitude,
        FloatFormat f,
        int sign,
        TieMode mode)
    {
        // Largest finite positive value.
        Rational largest = Value(
            f, f.Emax, f.H);

        // First normalized value that would exist
        // if the exponent range were extended.
        Rational hypotheticalNext = Value(
            f, checked(f.Emax + 1), f.L);

        // Exact midpoint between the two values.
        Rational threshold =
            (largest + hypotheticalNext) /
            Rational.FromInteger(2);

        int comparison =
            magnitude.CompareTo(threshold);

        bool overflow;

        if (comparison > 0)
        {
            // Above midpoint: overflow.
            overflow = true;
        }
        else if (comparison < 0)
        {
            // Below midpoint: round to maximum finite.
            overflow = false;
        }
        else if (mode == TieMode.TowardZero)
        {
            // Exact tie: choose the smaller magnitude.
            overflow = false;
        }
        else
        {
            // Exact tie under even-rank rounding.
            //
            // Include the hypothetical next value
            // in the rank ordering.
            //
            // If the last finite rank is odd,
            // the hypothetical next rank is even.
            BigInteger lastRank =
                f.PositiveRank(f.Emax, f.H);

            overflow = !lastRank.IsEven;
        }

        if (overflow)
        {
            return sign > 0
                ? TernaryFloat.PositiveInfinity(f)
                : TernaryFloat.NegativeInfinity(f);
        }

        // Result rounds to the largest finite value.
        return TernaryFloat.Finite(
            f, sign * f.H, f.Emax);
    }

    /// <summary>
    /// Correctly rounds an exact rational number
    /// into a balanced-ternary floating-point format.
    ///
    /// Supports:
    /// - Canonical zero
    /// - Normalized finite numbers
    /// - Gradual underflow / subnormal values
    /// - Exponent-boundary rounding
    /// - Nearest-even-rank rounding
    /// - Nearest-toward-zero rounding
    /// - Correctly rounded overflow
    /// - Positive and negative infinity
    ///
    /// All numerical comparisons use exact
    /// arbitrary-precision rational arithmetic.
    /// </summary>
    /// <param name="input">Exact rational input, normalized before conversion.</param>
    /// <param name="f">Destination significand/exponent format.</param>
    /// <param name="mode">Nearest-rounding midpoint tie policy.</param>
    /// <returns>Canonical nearest representable value, including gradual underflow and overflow.</returns>
    public static TernaryFloat Round(
        Rational input,
        FloatFormat f,
        TieMode mode)
    {
        // Validate format.
        ArgumentNullException.ThrowIfNull(f);
        f.Validate();

        // Reject unsupported rounding policies.
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(mode),
                "Unsupported rounding mode.");
        }

        // Normalize the rational input.
        input = input.Normalize();

        // Canonical zero.
        if (input.Numerator.IsZero)
        {
            return TernaryFloat.Finite(
                f, 0, f.Emin);
        }

        // Preserve sign separately while rounding
        // the positive magnitude.
        int sign = input.Numerator.Sign;

        var x = new Rational(
            BigInteger.Abs(input.Numerator),
            input.Denominator);

        // Maximum representable finite magnitude.
        Rational largest = Value(
            f, f.Emax, f.H);

        // Overflow handling, including the interval
        // between maximum finite and infinity.
        if (x.CompareTo(largest) > 0)
        {
            return RoundOverflow(
                x, f, sign, mode);
        }

        // Start at the minimum finite exponent.
        // This also allows subnormal results.
        int e = f.Emin;

        // Find the greatest exponent whose minimum
        // normal magnitude does not exceed x.
        int lo = f.Emin;
        int hi = f.Emax;

        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;

            Rational minNormal = Value(
                f, mid, f.L);

            if (x.CompareTo(minNormal) >= 0)
            {
                e = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        // Scale x into integer significand units.
        //
        // x = M * 3^(e - (P - 1))
        //
        // Therefore:
        //
        // M = x * 3^((P - 1) - e)
        int scale = checked((f.P - 1) - e);

        BigInteger numerator = x.Numerator;
        BigInteger denominator = x.Denominator;

        if (scale >= 0)
        {
            numerator *= BigInteger.Pow(3, scale);
        }
        else
        {
            denominator *= BigInteger.Pow(3, -scale);
        }

        // Integer division truncates toward zero.
        // The magnitude is nonnegative, so this
        // computes the lower significand candidate.
        BigInteger m = numerator / denominator;

        // Defensive bound.
        if (m > f.H)
        {
            m = f.H;
        }

        // Exact value of the lower candidate.
        Rational lower = Value(f, e, m);

        // If already exactly representable,
        // no rounding is necessary.
        if (x.CompareTo(lower) == 0)
        {
            return TernaryFloat.Finite(
                f, sign * m, e);
        }

        // Determine the upper candidate.
        int upperE = e;
        BigInteger upperM = m + 1;

        // Crossing the maximum significand requires
        // normalization into the next exponent.
        if (upperM > f.H)
        {
            upperE = checked(e + 1);
            upperM = f.L;
        }

        Rational upper = Value(
            f, upperE, upperM);

        // Compare the exact value against
        // the exact midpoint:
        //
        // 2*x ? lower + upper
        Rational twiceX = x + x;
        Rational sum = lower + upper;

        int comparison =
            twiceX.CompareTo(sum);

        bool chooseUpper;

        if (comparison < 0)
        {
            // Closer to lower candidate.
            chooseUpper = false;
        }
        else if (comparison > 0)
        {
            // Closer to upper candidate.
            chooseUpper = true;
        }
        else if (mode == TieMode.TowardZero)
        {
            // Exact midpoint:
            // select smaller magnitude.
            chooseUpper = false;
        }
        else
        {
            // Exact midpoint:
            // select the even-ranked candidate.
            BigInteger lowerRank =
                f.PositiveRank(e, m);

            chooseUpper = !lowerRank.IsEven;
        }

        BigInteger selectedM =
            chooseUpper ? upperM : m;

        int selectedE =
            chooseUpper ? upperE : e;

        // Canonicalize rounded zero.
        if (selectedM.IsZero)
        {
            return TernaryFloat.Finite(
                f, 0, f.Emin);
        }

        // Return the validated, canonical result.
        return TernaryFloat.Finite(
            f,
            sign * selectedM,
            selectedE);
    }
}
