using Triad.Text;

namespace Triad.TernaryVm;

/// <summary>Experimental digit-level UTF-9T traversal over actual VM words.
/// No conversion of entire payload words to binary numbers. Host integer
/// counters and scalar reconstruction remain; this is not hardware timing.</summary>
public static class Utf9TTritTraversal
{
    public static int ScalarStartMask(TritNumber word, int occupied = 3)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Width != 27 || occupied is < 0 or > 3) throw new ArgumentException("Invalid word or occupancy.");
        int mask = 0;
        for (int lane = 0; lane < occupied; lane++)
            if (word.GetDigit(9 * lane + 8) >= 0) mask |= 1 << lane;
        return mask;
    }

    private static int Payload(TritNumber word, int lane)
    {
        int result = 0;
        for (int i = 7; i >= 0; i--) result = result * 3 + word.GetDigit(9 * lane + i) + 1;
        return result;
    }

    // Strict validation scans the entire input, even if the desired index is
    // found early. No allocation or host string construction is needed.
    public static int ValidateAndCount(ReadOnlySpan<TritNumber> words, int scalarCount, int unitCount)
    {
        if (scalarCount < 0 || unitCount < 0 || scalarCount > unitCount || (long)unitCount > 2L * scalarCount ||
            words.Length != ((long)unitCount + 2) / 3) throw new FormatException("Invalid UTF-9T descriptor counts.");
        int count = 0, pending = -1;
        for (int w = 0; w < words.Length; w++)
        {
            var word = words[w];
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

    public static int GetScalar(ReadOnlySpan<TritNumber> words, int scalarCount, int unitCount, int index)
    {
        ValidateAndCount(words, scalarCount, unitCount);
        if (index < 0 || index >= scalarCount) throw new ArgumentOutOfRangeException(nameof(index));
        for (int w = 0; w < words.Length; w++)
        {
            int occupied = Math.Min(3, unitCount - 3 * w);
            int mask = ScalarStartMask(words[w], occupied);
            int starts = System.Numerics.BitOperations.PopCount((uint)mask);
            if (index >= starts) { index -= starts; continue; }
            for (int lane = 0; lane < occupied; lane++)
            {
                if ((mask & (1 << lane)) == 0 || index-- != 0) continue;
                int payload = Payload(words[w], lane);
                if (words[w].GetDigit(lane * 9 + 8) == 0) return payload;
                int next = w * 3 + lane + 1;
                return payload * 6561 + Payload(words[next / 3], next % 3);
            }
        }
        throw new InvalidOperationException("Validated scalar not found.");
    }
}
