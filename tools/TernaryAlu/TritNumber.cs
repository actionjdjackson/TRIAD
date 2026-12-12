namespace Triad.TernaryAlu;

public sealed class TritNumber : IEquatable<TritNumber>
{
    public const int MaximumWidth = 256;

    private readonly sbyte[] digits;

    private TritNumber(ReadOnlySpan<sbyte> leastSignificantFirst)
    {
        if (leastSignificantFirst.Length is < 1 or > MaximumWidth)
            throw new ArgumentOutOfRangeException(nameof(leastSignificantFirst), $"Width must be between 1 and {MaximumWidth}.");
        if (leastSignificantFirst.ContainsAnyExcept((sbyte)-1, (sbyte)0, (sbyte)1))
            throw new ArgumentException("Every digit must be -1, 0, or +1.", nameof(leastSignificantFirst));

        digits = leastSignificantFirst.ToArray();
    }

    public int Width => digits.Length;

    public static TritNumber Parse(string mostSignificantFirst)
    {
        ArgumentNullException.ThrowIfNull(mostSignificantFirst);
        if (mostSignificantFirst.Length is < 1 or > MaximumWidth)
            throw new ArgumentOutOfRangeException(nameof(mostSignificantFirst), $"Width must be between 1 and {MaximumWidth}.");

        var parsed = new sbyte[mostSignificantFirst.Length];
        for (int i = 0; i < mostSignificantFirst.Length; i++)
        {
            parsed[mostSignificantFirst.Length - i - 1] = mostSignificantFirst[i] switch
            {
                '-' => -1,
                '0' => 0,
                '+' => 1,
                _ => throw new FormatException($"Invalid balanced-ternary digit '{mostSignificantFirst[i]}'. Use '-', '0', or '+'.")
            };
        }

        return new TritNumber(parsed);
    }

    public sbyte GetDigit(int position)
    {
        if (position < 0 || position >= digits.Length)
            throw new ArgumentOutOfRangeException(nameof(position));
        return digits[position];
    }

    internal ReadOnlySpan<sbyte> LeastSignificantFirst => digits;

    /// <summary>Create an immutable word from validated balanced digits, low trit first.
    /// The input is copied; subsequent changes to the source cannot affect the word.</summary>
    public static TritNumber FromLeastSignificantFirst(ReadOnlySpan<sbyte> values) => new(values);

    public override string ToString()
    {
        var chars = new char[digits.Length];
        for (int i = 0; i < digits.Length; i++)
        {
            chars[digits.Length - i - 1] = digits[i] switch
            {
                -1 => '-',
                0 => '0',
                1 => '+',
                _ => throw new InvalidOperationException("TritNumber contains an invalid digit.")
            };
        }
        return new string(chars);
    }

    public bool Equals(TritNumber? other) =>
        other is not null && digits.AsSpan().SequenceEqual(other.digits);

    public override bool Equals(object? obj) => obj is TritNumber other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Width);
        foreach (var digit in digits) hash.Add(digit);
        return hash.ToHashCode();
    }
}
