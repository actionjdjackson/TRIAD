namespace Triad.Text;

/// <summary>Three nine-trit lanes, lane zero at the least significant end.</summary>
public readonly record struct Utf9TWord
{
    public const int UnitsPerWord = 3;
    public const long Maximum = 3812798742493L;
    public long Value { get; }
    /// <summary>
    /// Reject host values outside the signed 27-trit word range.
    /// </summary>
    public Utf9TWord(long value)
    {
        if (value is < -Maximum or > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
        Value = value;
    }
    /// <summary>
    /// Pack up to three units in increasing significance, leaving omitted lanes all-zero.
    /// </summary>
    public static Utf9TWord Pack(ReadOnlySpan<Utf9TCodeUnit> units)
    {
        if (units.Length > UnitsPerWord) throw new ArgumentOutOfRangeException(nameof(units));
        long value = 0, weight = 1;
        foreach (var unit in units) { value += weight * unit.Value; weight *= Utf9TCodeUnit.Radix; }
        return new(value);
    }
    /// <summary>
    /// Recover a signed nine-trit lane by centered radix-19683 residue extraction with carry
    /// correction, including negative words.
    /// </summary>
    public Utf9TCodeUnit GetUnit(int index)
    {
        if ((uint)index >= UnitsPerWord) throw new ArgumentOutOfRangeException(nameof(index));
        long value = Value;
        for (int i = 0; i <= index; i++)
        {
            long digit = value % Utf9TCodeUnit.Radix;
            value /= Utf9TCodeUnit.Radix;
            if (digit > Utf9TCodeUnit.Maximum) { digit -= Utf9TCodeUnit.Radix; value++; }
            else if (digit < -Utf9TCodeUnit.Maximum) { digit += Utf9TCodeUnit.Radix; value--; }
            if (i == index) return new((int)digit);
        }
        throw new InvalidOperationException();
    }
    // Mask bit i is 1 for a scalar beginning. Not a validity check.
    public int ScalarStartMask(int occupiedUnits = UnitsPerWord)
    {
        if ((uint)occupiedUnits > UnitsPerWord) throw new ArgumentOutOfRangeException(nameof(occupiedUnits));
        int mask = 0;
        for (int i = 0; i < occupiedUnits; i++)
            if (GetUnit(i).Control != Utf9TControl.Continuation) mask |= 1 << i;
        return mask;
    }
    /// <summary>
    /// Count scalar-start controls only in occupied lanes; this does not validate sequence
    /// structure.
    /// </summary>
    public int CountScalarStarts(int occupiedUnits = UnitsPerWord) => System.Numerics.BitOperations.PopCount((uint)ScalarStartMask(occupiedUnits));
}
