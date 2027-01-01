namespace Triad.Text;

/// <summary>
/// Shared Unicode scalar range checks, excluding UTF-16 surrogate code points.
/// </summary>
public static class UnicodeScalar
{
    public const int Maximum = 0x10FFFF;
    /// <summary>
    /// Accept only values from U+0000 through U+10FFFF outside the surrogate range.
    /// </summary>
    /// <param name="value">Integer code point to test.</param>
    /// <returns>True for Unicode scalar values from zero through U+10FFFF excluding surrogate code points.</returns>
    public static bool IsValid(int value) => value is >= 0 and <= Maximum && value is not (>= 0xD800 and <= 0xDFFF);
    /// <summary>
    /// Throw an argument-range error if a value is not a Unicode scalar.
    /// </summary>
    /// <param name="value">Integer code point that must be a Unicode scalar.</param>
    public static void RequireValid(int value)
    {
        if (!IsValid(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "Not a Unicode scalar value.");
    }
}
