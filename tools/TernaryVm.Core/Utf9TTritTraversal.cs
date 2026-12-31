using Triad.Text;

namespace Triad.TernaryVm;

/// <summary>Experimental digit-level UTF-9T traversal over actual VM words.
/// No conversion of entire payload words to binary numbers. Host integer
/// counters and scalar reconstruction remain; this is not hardware timing.</summary>
public static class Utf9TTritTraversal
{
    /// <summary>
    /// Identify the UTF-9T code-unit lanes that begin a scalar within a packed word.
    /// </summary>
    public static int ScalarStartMask(TritNumber word, int occupied = 3)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Width != 27 || occupied is < 0 or > 3) throw new ArgumentException("Invalid word or occupancy.");
        int mask = 0;
        for (int lane = 0; lane < occupied; lane++)
            if (word.GetDigit(9 * lane + 8) >= 0) mask |= 1 << lane;
        return mask;
    }

    /// <summary>
    /// Read a packed word and notify the optional work counter.
    /// </summary>
    private static TritNumber ReadWord(ReadOnlySpan<TritNumber> words, int index, Action? onRead)
    {
        var word = words[index];
        onRead?.Invoke();
        return word;
    }

    /// <summary>
    /// Extract the payload field for the specified UTF-9T lane.
    /// </summary>
    private static int Payload(TritNumber word, int lane)
    {
        int result = 0;
        for (int i = 7; i >= 0; i--) result = result * 3 + word.GetDigit(9 * lane + i) + 1;
        return result;
    }

    // Strict validation scans the entire input, even if the desired index is
    // found early. No allocation or host string construction is needed.
    public static int ValidateAndCount(ReadOnlySpan<TritNumber> words, int scalarCount, int unitCount)
        => ValidateAndCount(words, scalarCount, unitCount, null);

    /// <summary>
    /// Validate the packed representation and declared counts and return the scalar count,
    /// charging optional word reads.
    /// </summary>
    internal static int ValidateAndCount(ReadOnlySpan<TritNumber> words, int scalarCount, int unitCount, Action? onRead)
    {
        if (scalarCount < 0 || unitCount < 0 || scalarCount > unitCount || (long)unitCount > 2L * scalarCount ||
            words.Length != ((long)unitCount + 2) / 3) throw new FormatException("Invalid UTF-9T descriptor counts.");
        int count = 0, pending = -1;
        for (int w = 0; w < words.Length; w++)
        {
            var word = ReadWord(words, w, onRead);
            if (word is null || word.Width != 27) throw new FormatException("Invalid UTF-9T word.");
            int occupied = Math.Min(3, unitCount - 3 * w);
            for (int lane = 0; lane < occupied; lane++)
            {
                int control = word.GetDigit(9 * lane + 8), payload = Payload(word, lane);
                if (pending >= 0)
                {
                    if (control != -1) throw new FormatException("Expected continuation.");
                    int scalar = pending * 6561 + payload;
                    if (scalar < 6561 || !UnicodeScalar.IsValid(scalar)) throw new FormatException("Invalid or overlong scalar.");
                    pending = -1;
                }
                else if (control == 1) pending = payload;
                else if (control == -1) throw new FormatException("Unexpected continuation.");
                else if (!UnicodeScalar.IsValid(payload)) throw new FormatException("Invalid scalar.");
            }
            count += System.Numerics.BitOperations.PopCount((uint)ScalarStartMask(word, occupied));
            for (int digit = occupied * 9; digit < 27; digit++)
                if (word.GetDigit(digit) != 0) throw new FormatException("Nonzero padding.");
        }
        if (pending >= 0 || count != scalarCount) throw new FormatException("Incomplete sequence or wrong scalar count.");
        return count;
    }

    // Both inputs must have been validated by the caller before using this helper.
    private static int NextScalar(ReadOnlySpan<TritNumber> words, ref int unit, Action? onRead)
    {
        int w = unit / 3, lane = unit % 3;
        int value = Payload(ReadWord(words, w, onRead), lane);
        unit++;
        if (ReadWord(words, w, onRead).GetDigit(lane * 9 + 8) == 0) return value;
        value = value * 6561 + Payload(ReadWord(words, unit / 3, onRead), unit % 3);
        unit++;
        return value;
    }

    /// <summary>Strict ordinal Unicode scalar comparison; returns -1, 0 or +1.</summary>
    public static int Compare(ReadOnlySpan<TritNumber> left, int leftScalars, int leftUnits,
        ReadOnlySpan<TritNumber> right, int rightScalars, int rightUnits)
        => Compare(left, leftScalars, leftUnits, right, rightScalars, rightUnits, null);

    /// <summary>
    /// Compare two validated packed strings in Unicode scalar order and count reads when
    /// requested.
    /// </summary>
    internal static int Compare(ReadOnlySpan<TritNumber> left, int leftScalars, int leftUnits,
        ReadOnlySpan<TritNumber> right, int rightScalars, int rightUnits, Action? onRead)
    {
        ValidateAndCount(left, leftScalars, leftUnits, onRead);
        ValidateAndCount(right, rightScalars, rightUnits, onRead);
        int a = 0, b = 0;
        while (a < leftUnits && b < rightUnits)
        {
            int result = NextScalar(left, ref a, onRead).CompareTo(NextScalar(right, ref b, onRead));
            if (result != 0) return Math.Sign(result);
        }
        return (leftUnits - a).CompareTo(rightUnits - b);
    }

    /// <summary>Validate and copy occupied lanes directly, with canonical zero padding.</summary>
    public static TritNumber[] Concat(ReadOnlySpan<TritNumber> left, int leftScalars, int leftUnits,
        ReadOnlySpan<TritNumber> right, int rightScalars, int rightUnits)
        => Concat(left, leftScalars, leftUnits, right, rightScalars, rightUnits, null);

    /// <summary>
    /// Validate and concatenate both packed strings into a newly packed word sequence.
    /// </summary>
    internal static TritNumber[] Concat(ReadOnlySpan<TritNumber> left, int leftScalars, int leftUnits,
        ReadOnlySpan<TritNumber> right, int rightScalars, int rightUnits, Action? onRead)
    {
        ValidateAndCount(left, leftScalars, leftUnits, onRead);
        ValidateAndCount(right, rightScalars, rightUnits, onRead);
        int total = checked(leftUnits + rightUnits);
        var result = new TritNumber[total / 3 + (total % 3 == 0 ? 0 : 1)];
        Span<char> digits = stackalloc char[27];
        for (int w = 0; w < result.Length; w++)
        {
            digits.Fill('0');
            for (int lane = 0; lane < 3 && 3 * w + lane < total; lane++)
            {
                int index = 3 * w + lane;
                bool fromLeft = index < leftUnits;
                int sourceIndex = fromLeft ? index : index - leftUnits;
                TritNumber source = fromLeft ? ReadWord(left, sourceIndex / 3, onRead) : ReadWord(right, sourceIndex / 3, onRead);
                for (int d = 0; d < 9; d++)
                {
                    int trit = source.GetDigit(9 * (sourceIndex % 3) + d);
                    digits[26 - (9 * lane + d)] = trit == -1 ? '-' : trit == 1 ? '+' : '0';
                }
            }
            result[w] = TritNumber.Parse(new string(digits));
        }
        return result;
    }

    // Copy a scalar range as occupied nine-trit lanes, not host Unicode text.
    public static TritNumber[] Slice(ReadOnlySpan<TritNumber> words,int scalars,int units,long start,long count,out int resultUnits)
        => Slice(words, scalars, units, start, count, out resultUnits, null);

    /// <summary>
    /// Validate the requested scalar range, copy its encoded code units and return the new
    /// unit count.
    /// </summary>
    internal static TritNumber[] Slice(ReadOnlySpan<TritNumber> words,int scalars,int units,long start,long count,out int resultUnits, Action? onRead)
    {
        ValidateAndCount(words,scalars,units,onRead);
        if(start<0||count<0||start>scalars||count>scalars-start)throw new ArgumentOutOfRangeException(nameof(start));
        int first=0,last=0;
        for(int i=0;i<start;i++) { first+=ReadWord(words, first/3, onRead).GetDigit(9*(first%3)+8)==1?2:1; }
        last=first;
        for(int i=0;i<count;i++) { last+=ReadWord(words, last/3, onRead).GetDigit(9*(last%3)+8)==1?2:1; }
        resultUnits=last-first;
        var result=new TritNumber[(resultUnits+2)/3];
        Span<char> digits=stackalloc char[27];
        for(int w=0;w<result.Length;w++)
        {
            digits.Fill('0');
            for(int lane=0;lane<3&&3*w+lane<resultUnits;lane++)
            {
                int source=first+3*w+lane;
                for(int d=0;d<9;d++)
                {
                    int t=ReadWord(words, source/3, onRead).GetDigit(9*(source%3)+d);
                    digits[26-(9*lane+d)]=t==-1?'-':t==1?'+':'0';
                }
            }
            result[w]=TritNumber.Parse(new string(digits));
        }
        return result;
    }

    /// <summary>
    /// Read one Unicode scalar at a checked index without an instrumentation callback.
    /// </summary>
    public static int GetScalar(ReadOnlySpan<TritNumber> words, int scalarCount, int unitCount, int index)
        => GetScalar(words, scalarCount, unitCount, index, null);

    /// <summary>
    /// Validate the packed string and return the requested scalar while reporting word reads.
    /// </summary>
    internal static int GetScalar(ReadOnlySpan<TritNumber> words, int scalarCount, int unitCount, int index, Action? onRead)
    {
        ValidateAndCount(words, scalarCount, unitCount, onRead);
        if (index < 0 || index >= scalarCount) throw new ArgumentOutOfRangeException(nameof(index));
        for (int w = 0; w < words.Length; w++)
        {
            int occupied = Math.Min(3, unitCount - 3 * w);
            int mask = ScalarStartMask(ReadWord(words, w, onRead), occupied);
            int starts = System.Numerics.BitOperations.PopCount((uint)mask);
            if (index >= starts) { index -= starts; continue; }
            for (int lane = 0; lane < occupied; lane++)
            {
                if ((mask & (1 << lane)) == 0 || index-- != 0) continue;
                int payload = Payload(ReadWord(words, w, onRead), lane);
                if (ReadWord(words, w, onRead).GetDigit(lane * 9 + 8) == 0) return payload;
                int next = w * 3 + lane + 1;
                return payload * 6561 + Payload(ReadWord(words, next / 3, onRead), next % 3);
            }
        }
        throw new InvalidOperationException("Validated scalar not found.");
    }
}
