using System.Globalization;
using Triad.Architecture;

namespace Triad.TernaryVm.M1;

internal enum M1ResultFormat { Raw, F27, F27Range }
internal readonly record struct M1ActivatedImage(int EntryPoint, int CodeWords, M1ResultFormat ResultFormat);

internal sealed partial class M1MemoryKernel
{
    // M1-only textual input, never fall back to the legacy/expanded loaders.
    // All parsing and staged installation precede directory publication.
    internal M1MemoryStatus TryLoad(int pid, string text, out M1ContextMemory? context)
    {
        context = null;
        if (pid <= 0) return M1MemoryStatus.InvalidSystemCall;
        if (contexts.ContainsKey(pid)) return M1MemoryStatus.ObjectBusy;
        ArgumentNullException.ThrowIfNull(text);
        using var reader = new StringReader(text);
        if (reader.ReadLine() != "TRIADVM 5" || reader.ReadLine() != "profile M1" ||
            !TryDecimal(reader.ReadLine(), "entry ", out int entry))
            return M1MemoryStatus.InvalidImage;
        string? line = reader.ReadLine();
        var format = M1ResultFormat.Raw;
        if (line is not null && line.StartsWith("result", StringComparison.Ordinal))
        {
            if (line == "result tf<21,6>") format = M1ResultFormat.F27;
            else if (line == "result tf<18,9>") format = M1ResultFormat.F27Range;
            else return M1MemoryStatus.InvalidImage;
            line = reader.ReadLine();
        }
        const int width = ExpandedMemoryGeometry.PageWords;
        const int top = ExpandedMemoryGeometry.LogicalWords;
        if (!TryDecimal(line, "words ", out int count) || count < 1 || count > top - width ||
            entry < 0 || entry >= count ||
            (long)count * (ExpandedMemoryGeometry.WordTrits + 1) - 1 > text.Length)
            return M1MemoryStatus.InvalidImage;
        // Validate rounded fit before allocating from the declared count.
        if (!CanCommit((count + width - 1) / width)) return M1MemoryStatus.MemoryLimitExceeded;
        long[] code;
        try { code = new long[count]; }
        catch (OutOfMemoryException) { return M1MemoryStatus.MemoryLimitExceeded; }
        for (int i = 0; i < count; i++)
        {
            line = reader.ReadLine();
            if (line is null || line.Length != ExpandedMemoryGeometry.WordTrits)
                return M1MemoryStatus.InvalidImage;
            long word = 0;
            foreach (char digit in line)
            {
                if (digit is not ('-' or '0' or '+')) return M1MemoryStatus.InvalidImage;
                word = 3 * word + (digit == '+' ? 1 : digit == '-' ? -1 : 0);
            }
            code[i] = word;
        }
        if (reader.ReadLine() is not null) return M1MemoryStatus.InvalidImage;

        var staged = new M1ContextMemory(this, new M1Incarnation(pid));
        var status = staged.TryInstallCode(code);
        if (status != M1MemoryStatus.Success)
        {
            staged.Close();
            return status;
        }
        staged.ActivateImage(new(entry, count, format));
        contexts.Add(pid, staged);
        context = staged;
        return M1MemoryStatus.Success;
    }

    private static bool TryDecimal(string? line, string prefix, out int value)
    {
        value = 0;
        if (line is null || !line.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var digits = line.AsSpan(prefix.Length);
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9')) return false;
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
