using Triad.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements comparison, concatenation and Unicode-scalar slicing of protected UTF-9T
/// strings.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // All traversals below occur only after the complete immutable source
    // descriptor, payload and canonical padding have been validated.
    private TernaryVmTrap? ValidatedString(TritNumber reference, out StringDescriptor descriptor)
    {
        if (DescribeString(reference, out descriptor) is { } fault) return fault;
        return ScanString(descriptor, -1, out _);
    }

    /// <summary>
    /// Extract a UTF-9T code unit from the descriptor's packed payload.
    /// </summary>
    private Utf9TCodeUnit StringUnit(StringDescriptor descriptor, int unit)
    {
        var word = new Utf9TWord(ToInt64(Read(descriptor.Handle, descriptor.HeaderWords + unit / 3)));
        return word.GetUnit(unit % 3);
    }

    /// <summary>
    /// Decode the next Unicode scalar and advance the code-unit cursor.
    /// </summary>
    private int NextStringScalar(StringDescriptor descriptor, ref int unit)
    {
        Span<Utf9TCodeUnit> pair = stackalloc Utf9TCodeUnit[2];
        pair[0] = StringUnit(descriptor, unit++);
        int width = pair[0].Control == Utf9TControl.Start ? 2 : 1;
        if (width == 2) pair[1] = StringUnit(descriptor, unit++);
        return Utf9TEncoding.DecodeScalar(pair[..width], out _);
    }

    /// <summary>
    /// Compare two validated strings by Unicode scalar order.
    /// </summary>
    internal TernaryVmTrap? StringCompare(TritNumber left, TritNumber right, out int comparison)
    {
        comparison = 0;
        if (ValidatedString(left, out var a) is { } leftFault) return leftFault;
        if (ValidatedString(right, out var b) is { } rightFault) return rightFault;
        int au = 0, bu = 0;
        for (int i = 0; i < Math.Min(a.Scalars, b.Scalars); i++)
        {
            int x = NextStringScalar(a, ref au), y = NextStringScalar(b, ref bu);
            if (x == y) continue;
            comparison = x < y ? -1 : 1;
            return null;
        }
        comparison = a.Scalars.CompareTo(b.Scalars);
        return null;
    }

    // Repack arbitrary unit-aligned source spans into canonical three-lane
    // words, zero-padding only the final word. No guest-sized host array.
    private static long RepackedWord(int units, int word, Func<int, Utf9TCodeUnit> readUnit)
    {
        int first = 3 * word;
        int occupied = Math.Min(3, units - first);
        Span<Utf9TCodeUnit> lanes = stackalloc Utf9TCodeUnit[3];
        for (int i = 0; i < occupied; i++) lanes[i] = readUnit(first + i);
        return Utf9TWord.Pack(lanes[..occupied]).Value;
    }

    /// <summary>
    /// Validate both inputs and build a new string from their combined scalar and code-unit
    /// sequences.
    /// </summary>
    internal TernaryVmTrap? StringConcat(TritNumber left, TritNumber right, out TritNumber reference)
    {
        reference = Zero;
        if (ValidatedString(left, out var a) is { } leftFault) return leftFault;
        if (ValidatedString(right, out var b) is { } rightFault) return rightFault;
        long scalarCount = (long)a.Scalars + b.Scalars;
        long unitCount = (long)a.Units + b.Units;
        long words = (unitCount + 2) / 3;
        if (scalarCount > int.MaxValue || unitCount > int.MaxValue ||
            words > ExpandedVmMemoryProfile.LogicalWords - StringPhysicalHeader)
            return TernaryVmTrap.MemoryLimitExceeded;
        int units = (int)unitCount;
        Func<int, Utf9TCodeUnit> readUnit = i => i < a.Units ? StringUnit(a, i) : StringUnit(b, i - a.Units);
        // CreateValidatedString preflights the complete destination before
        // mutating any allocation state. Original handles remain untouched.
        return CreateValidatedString((int)scalarCount, units, (int)words,
            w => RepackedWord(units, w, readUnit), out reference);
    }

    /// <summary>
    /// Advance the code-unit position over a specified number of Unicode scalars.
    /// </summary>
    private int AdvanceStringUnits(StringDescriptor descriptor, int unit, int scalars)
    {
        for (int i = 0; i < scalars; i++)
            unit += StringUnit(descriptor, unit).Control == Utf9TControl.Start ? 2 : 1;
        return unit;
    }

    /// <summary>
    /// Validate a scalar-indexed range and construct a new string from its encoded units.
    /// </summary>
    internal TernaryVmTrap? StringSlice(TritNumber source, long start, long count, out TritNumber reference)
    {
        reference = Zero;
        if (ValidatedString(source, out var descriptor) is { } fault) return fault;
        // Compare complete signed operands before narrowing. Avoid adding
        // attacker-controlled bounds, even though VM operands are 27 trits.
        if (start < 0 || start > descriptor.Scalars || count < 0 || count > descriptor.Scalars - start)
            return TernaryVmTrap.IndexOutOfBounds;
        if (count == 0) return null;
        int first = AdvanceStringUnits(descriptor, 0, (int)start);
        int end = AdvanceStringUnits(descriptor, first, (int)count);
        int units = end - first;
        int words = (int)(((long)units + 2) / 3);
        Func<int, Utf9TCodeUnit> readUnit = i => StringUnit(descriptor, first + i);
        return CreateValidatedString((int)count, units, words,
            w => RepackedWord(units, w, readUnit), out reference);
    }
}
