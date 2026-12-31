namespace Triad.TernaryVm;

/// <summary>
/// Centralizes conversion and width limits for balanced-ternary VM integer words.
/// </summary>
internal static class TernaryVmInteger
{
    public const int WordWidth = 27;

    /// <summary>
    /// Encode a signed host integer as a balanced-ternary word of the specified width.
    /// </summary>
    public static TritNumber FromInt64(long value, int width = WordWidth)
    {
        if (width is < 1 or > WordWidth)
            throw new ArgumentOutOfRangeException(nameof(width));

        var digits = new char[width];
        for (int position = width - 1; position >= 0; position--)
        {
            long quotient = value / 3;
            long remainder = value % 3;
            if (remainder > 1)
            {
                remainder -= 3;
                quotient++;
            }
            else if (remainder < -1)
            {
                remainder += 3;
                quotient--;
            }

            digits[position] = remainder switch
            {
                -1 => '-',
                0 => '0',
                1 => '+',
                _ => throw new InvalidOperationException("Balanced conversion produced an invalid trit.")
            };
            value = quotient;
        }

        if (value != 0)
            throw new OverflowException($"Value does not fit in ti<{width}>.");
        return TritNumber.Parse(new string(digits));
    }

    /// <summary>
    /// Decode a balanced-ternary value into a signed host integer.
    /// </summary>
    public static long ToInt64(TritNumber value)
    {
        ArgumentNullException.ThrowIfNull(value);
        long result = 0;
        for (int position = value.Width - 1; position >= 0; position--)
            result = checked(result * 3 + value.GetDigit(position));
        return result;
    }

    /// <summary>
    /// Compute the maximum positive value representable at the specified balanced width.
    /// </summary>
    public static long MaximumForWidth(int width)
    {
        if (width is < 1 or > WordWidth)
            throw new ArgumentOutOfRangeException(nameof(width));

        long power = 1;
        for (int i = 0; i < width; i++)
            power = checked(power * 3);
        return (power - 1) / 2;
    }
}
