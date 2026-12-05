
using System;
using System.Globalization;
using System.Numerics;

namespace Triad.Float;

public static class DecimalRational
{
    public static Rational Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = text.Trim();

        if (text.Length == 0)
            throw new FormatException(
                "Decimal literal cannot be empty.");

        int sign = 1;

        if (text[0] == '-' || text[0] == '+')
        {
            sign = text[0] == '-' ? -1 : 1;
            text = text[1..];
        }

        string[] parts = text.Split('.');

        if (parts.Length > 2)
            throw new FormatException(
                "Invalid decimal literal.");

        string integerPart = parts[0];
        string fractionPart =
            parts.Length == 2 ? parts[1] : "";

        if (integerPart.Length == 0 &&
            fractionPart.Length == 0)
            throw new FormatException(
                "Decimal literal needs digits.");

        string digits = integerPart + fractionPart;

        foreach (char c in digits)
        {
            if (c < '0' || c > '9')
                throw new FormatException(
                    "Invalid decimal digit.");
        }

        BigInteger numerator = BigInteger.Parse(
            digits,
            CultureInfo.InvariantCulture) * sign;

        BigInteger denominator = BigInteger.Pow(
            10, fractionPart.Length);

        return new Rational(
            numerator, denominator).Normalize();
    }
}
