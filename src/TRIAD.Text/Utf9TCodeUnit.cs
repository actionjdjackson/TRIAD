namespace Triad.Text;

/// <summary>
/// Defines the leading balanced trit of a nine-trit unit: continuation, standalone scalar or
/// start of a two-unit scalar.
/// </summary>
public enum Utf9TControl { Continuation = -1, Single = 0, Start = 1 }

/// <summary>A nine-trit pattern represented by its signed balanced numeric value.</summary>
public readonly record struct Utf9TCodeUnit
{
    public const int Radix = 19683;
    public const int PayloadRadix = 6561;
    public const int PayloadBias = 3280;
    public const int Maximum = 9841;
    public int Value { get; }
    /// <summary>
    /// Validate that a signed host value fits exactly nine balanced trits.
    /// </summary>
    public Utf9TCodeUnit(int value)
    {
        if (value is < -Maximum or > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
        Value = value;
    }
    public Utf9TControl Control => (Utf9TControl)((Value + Maximum) / PayloadRadix - 1);
    public int Payload => Value - (int)Control * PayloadRadix + PayloadBias;
    /// <summary>
    /// Combine a valid control trit with an unsigned eight-trit payload by subtracting the
    /// payload bias.
    /// </summary>
    public static Utf9TCodeUnit Create(Utf9TControl control, int payload)
    {
        if ((int)control is < -1 or > 1) throw new ArgumentOutOfRangeException(nameof(control));
        if (payload is < 0 or >= PayloadRadix) throw new ArgumentOutOfRangeException(nameof(payload));
        return new((int)control * PayloadRadix + payload - PayloadBias);
    }
}
