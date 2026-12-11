namespace Triad.Text;

public static class UnicodeScalar
{
    public const int Maximum = 0x10FFFF;
    public static bool IsValid(int value) => value is >= 0 and <= Maximum && value is not (>= 0xD800 and <= 0xDFFF);
    public static void RequireValid(int value)
    {
        if (!IsValid(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "Not a Unicode scalar value.");
    }
}
