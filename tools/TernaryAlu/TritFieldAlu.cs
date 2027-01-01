namespace Triad.TernaryAlu;

/// <summary>Digit routing only; positions are zero-based from the least significant trit.
/// No numerical conversion, carry propagation, or string construction is required.</summary>
public static class TritFieldAlu
{
    /// <summary>Extract a field, right aligned in a result of the original width.
    /// All higher digits are zero; balanced digits retain their signs.</summary>
    /// <param name="word">Source fixed-width word.</param>
    /// <param name="start">Zero-based start from the least significant trit.</param>
    /// <param name="width">Positive field width.</param>
    /// <returns>Original-width result containing the extracted field right-aligned with high zero trits.</returns>
    public static TritNumber Extract(TritNumber word, int start, int width)
    {
        ArgumentNullException.ThrowIfNull(word);
        ValidateRange(word.Width, start, width);
        var result = new sbyte[word.Width];
        word.LeastSignificantFirst.Slice(start, width).CopyTo(result);
        return TritNumber.FromLeastSignificantFirst(result);
    }

    /// <summary>Replace a field with the low digits of value. Nonzero digits
    /// above the field are rejected rather than silently truncated.</summary>
    /// <param name="word">Original fixed-width word.</param>
    /// <param name="value">Replacement trit field.</param>
    /// <param name="start">Zero-based start from the least significant trit.</param>
    /// <param name="width">Width of the replacement field.</param>
    /// <returns>New word with only the selected digits replaced.</returns>
    public static TritNumber Insert(TritNumber word, TritNumber value, int start, int width)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(value);
        ValidateRange(word.Width, start, width);
        var source = value.LeastSignificantFirst;
        for (int i = width; i < source.Length; i++)
            if (source[i] != 0)
                throw new ArgumentException("Value does not fit in the selected field.", nameof(value));
        var result = word.LeastSignificantFirst.ToArray();
        var field = result.AsSpan(start, width);
        field.Clear();
        source[..Math.Min(width, source.Length)].CopyTo(field);
        return TritNumber.FromLeastSignificantFirst(result);
    }

    /// <summary>Concatenate exact-width fields, low first, without arithmetic.
    /// The output width is the sum of the input widths.</summary>
    /// <param name="low">Least significant field.</param>
    /// <param name="high">Most significant field.</param>
    /// <returns>Concatenated word with the original low and high field widths.</returns>
    public static TritNumber Pack(TritNumber low, TritNumber high)
    {
        ArgumentNullException.ThrowIfNull(low);
        ArgumentNullException.ThrowIfNull(high);
        int width = low.Width + high.Width;
        if (width > TritNumber.MaximumWidth)
            throw new ArgumentOutOfRangeException(nameof(high), "Combined fields exceed the maximum width.");
        var result = new sbyte[width];
        low.LeastSignificantFirst.CopyTo(result);
        high.LeastSignificantFirst.CopyTo(result.AsSpan(low.Width));
        return TritNumber.FromLeastSignificantFirst(result);
    }

    /// <summary>Split a word into two exact-width nonempty fields, low first.</summary>
    /// <param name="word">Packed word.</param>
    /// <param name="lowWidth">Width of the low field, leaving a nonempty high field.</param>
    /// <returns>Pair of low and high fixed-width fields.</returns>
    public static (TritNumber Low, TritNumber High) Unpack(TritNumber word, int lowWidth)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (lowWidth <= 0 || lowWidth >= word.Width)
            throw new ArgumentOutOfRangeException(nameof(lowWidth));
        var source = word.LeastSignificantFirst;
        return (TritNumber.FromLeastSignificantFirst(source[..lowWidth]),
            TritNumber.FromLeastSignificantFirst(source[lowWidth..]));
    }

    /// <summary>
    /// Reject empty or out-of-bounds fields, using subtraction rather than a potentially
    /// overflowing start-plus-width check.
    /// </summary>
    /// <param name="wordWidth">Total width of the containing word.</param>
    /// <param name="start">Zero-based start from the least significant trit.</param>
    /// <param name="width">Positive width that must fit inside the word.</param>
    private static void ValidateRange(int wordWidth, int start, int width)
    {
        if (start < 0 || start >= wordWidth)
            throw new ArgumentOutOfRangeException(nameof(start));
        // Subtraction avoids overflow for arbitrary caller-supplied widths.
        if (width <= 0 || width > wordWidth - start)
            throw new ArgumentOutOfRangeException(nameof(width));
    }
}
