
using System;
using System.Globalization;
using System.Numerics;

namespace Triad.Float;

/// <summary>
/// Converts decimal source or input text into exact arbitrary-precision rational values
/// without binary floating-point arithmetic.
/// </summary>
public static class DecimalRational
{
    /// <summary>
    /// Parse an optionally signed decimal with at most one point and no exponent notation;
    /// construct a power-of-ten denominator and reduce the fraction.
    /// </summary>
    /// <param name="text">Decimal text with optional sign and point, trimmed before parsing.</param>
    /// <returns>Reduced exact rational with positive denominator.</returns>
    /// <exception cref="ArgumentNullException">Text is null.</exception>
    /// <exception cref="FormatException">Text is empty or contains invalid decimal syntax.</exception>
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
