namespace Triad.TernaryAlu;

/// <summary>
/// Immutable fixed-width balanced-ternary digit vector, stored as signed bytes from least to
/// most significant; width is part of its identity.
/// </summary>
public sealed class TritNumber : IEquatable<TritNumber>
{
    public const int MaximumWidth = 256;

    private readonly sbyte[] digits;

    /// <summary>
    /// Validate the 1-256 trit width and all digit states, then copy the input.
    /// </summary>
    /// <param name="leastSignificantFirst">Signed balanced digits in increasing significance, copied into owned storage.</param>
    private TritNumber(ReadOnlySpan<sbyte> leastSignificantFirst)
    {
        if (leastSignificantFirst.Length is < 1 or > MaximumWidth)
            throw new ArgumentOutOfRangeException(nameof(leastSignificantFirst), $"Width must be between 1 and {MaximumWidth}.");
        if (leastSignificantFirst.ContainsAnyExcept((sbyte)-1, (sbyte)0, (sbyte)1))
            throw new ArgumentException("Every digit must be -1, 0, or +1.", nameof(leastSignificantFirst));

        digits = leastSignificantFirst.ToArray();
    }

    /// <summary>
    /// Fixed number of balanced digits, including leading zeroes.
    /// </summary>
    public int Width => digits.Length;

    /// <summary>
    /// Read a most-significant-first string of minus, zero and plus symbols into the
    /// low-first array.
    /// </summary>
    /// <param name="mostSignificantFirst">Nonempty string of minus, zero and plus trit symbols, most significant first.</param>
    /// <returns>Fixed-width ternary number preserving all supplied digits.</returns>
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

    /// <summary>
    /// Return the digit at a zero-based position from the least significant end.
    /// </summary>
    /// <param name="position">Zero-based position from the least significant trit.</param>
    /// <returns>Signed digit at that position.</returns>
    public sbyte GetDigit(int position)
    {
        if (position < 0 || position >= digits.Length)
            throw new ArgumentOutOfRangeException(nameof(position));
        return digits[position];
    }

    /// <summary>
    /// Read-only span of digits ordered from least to most significant.
    /// </summary>
    internal ReadOnlySpan<sbyte> LeastSignificantFirst => digits;

    /// <summary>Create an immutable word from validated balanced digits, low trit first.
    /// The input is copied; subsequent changes to the source cannot affect the word.</summary>
    /// <param name="values">Signed balanced trits ordered from least to most significant.</param>
    /// <returns>Fixed-width value with an owned copy of the digits.</returns>
    public static TritNumber FromLeastSignificantFirst(ReadOnlySpan<sbyte> values) => new(values);

    /// <summary>
    /// Display the exact width as a most-significant-first sequence of balanced digit
    /// symbols.
    /// </summary>
    /// <returns>String of balanced trit symbols, most significant first.</returns>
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

    /// <summary>
    /// Compare the entire digit sequence, so leading zero trits and width remain significant.
    /// </summary>
    /// <param name="other">Other fixed-width ternary value, or null.</param>
    /// <returns>True if the widths and every digit agree.</returns>
    public bool Equals(TritNumber? other) =>
        other is not null && digits.AsSpan().SequenceEqual(other.digits);

    /// <summary>
    /// Accept only another TritNumber with the same digit sequence.
    /// </summary>
    /// <param name="obj">Candidate comparison object.</param>
    /// <returns>True only for a ternary number with identical digits and width.</returns>
    public override bool Equals(object? obj) => obj is TritNumber other && Equals(other);

    /// <summary>
    /// Hash the width and every digit consistently with representation equality.
    /// </summary>
    /// <returns>Hash code derived from the fixed-width digit sequence.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Width);
        foreach (var digit in digits) hash.Add(digit);
        return hash.ToHashCode();
    }
}
