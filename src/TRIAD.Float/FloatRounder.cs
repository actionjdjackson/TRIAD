
using System;
using System.Numerics;

namespace Triad.Float;

public static class FloatRounder
{
    private static Rational Value(
        FloatFormat f, int e, BigInteger m)
    {
        int power = e - (f.P - 1);

        return power >= 0
            ? Rational.FromInteger(
                m * BigInteger.Pow(3, power))
            : new Rational(m, BigInteger.Pow(3, -power));
    }

    public static TernaryFloat Round(
        Rational input,
        FloatFormat f,
        TieMode mode)
    {
        f.Validate();
        input = input.Normalize();

        if (input.Numerator.IsZero)
            return new(f, 0, f.Emin);

        int sign = input.Numerator.Sign;

        var x = new Rational(
            BigInteger.Abs(input.Numerator),
            input.Denominator);

        var largest = Value(f, f.Emax, f.H);

        if (x.CompareTo(largest) > 0)
            return new(f, 0, 0,
                sign > 0 ? FloatKind.PositiveInfinity
                         : FloatKind.NegativeInfinity);

        int e = f.Emin;

        // Find the greatest exponent whose minimum
        // normal value does not exceed x.
        int lo = f.Emin;
        int hi = f.Emax;

        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;

            if (x.CompareTo(Value(f, mid, f.L)) >= 0)
            {
                e = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        // Scale x by the exponent's unit.
        int scale = (f.P - 1) - e;

        BigInteger numerator = x.Numerator;
        BigInteger denominator = x.Denominator;

        if (scale >= 0)
            numerator *= BigInteger.Pow(3, scale);
        else
            denominator *= BigInteger.Pow(3, -scale);

        BigInteger m = numerator / denominator;

        if (m > f.H)
            m = f.H;

        var lower = Value(f, e, m);

        if (x.CompareTo(lower) == 0)
            return new(f, sign * m, e);

        int upperE = e;
        BigInteger upperM = m + 1;

        if (upperM > f.H)
        {
            upperE = e + 1;
            upperM = f.L;
        }

        var upper = Value(f, upperE, upperM);

        // Compare x with exact midpoint.
        var twiceX = x + x;
        var sum = lower + upper;

        int comparison = twiceX.CompareTo(sum);

        bool chooseUpper;

        if (comparison < 0)
            chooseUpper = false;
        else if (comparison > 0)
            chooseUpper = true;
        else if (mode == TieMode.TowardZero)
            chooseUpper = false;
        else
            chooseUpper =
                !f.PositiveRank(e, m).IsEven;

        BigInteger selectedM =
            chooseUpper ? upperM : m;

        int selectedE =
            chooseUpper ? upperE : e;

        if (selectedM.IsZero)
            return new(f, 0, f.Emin);

        return new(f, sign * selectedM, selectedE);
    }
}
