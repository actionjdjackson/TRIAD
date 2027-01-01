using System.Globalization;
using System.Text;

namespace Triad.TernaryVm;

/// <summary>
/// Serializes and parses the versioned TRIADVM textual image format.
/// </summary>
public static class TernaryVmImageCodec
{
    /// <summary>
    /// Write the image header, entry, optional typed result metadata and exact trit words.
    /// </summary>
    /// <param name="image">Non-null validated legacy or expanded image.</param>
    /// <returns>Complete header and exact textual word lines with the image's result metadata.</returns>
    public static string Serialize(TernaryVmImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var output = new StringBuilder();
        output.Append("TRIADVM ").AppendLine(image.Version.ToString(CultureInfo.InvariantCulture));
        output.Append("entry ").AppendLine(image.EntryPoint.ToString(CultureInfo.InvariantCulture));
        if (image.ResultFormat == TernaryVmResultFormat.F27) output.AppendLine("result tf<21,6>");
        if (image.ResultFormat == TernaryVmResultFormat.F27Range) output.AppendLine("result tf<18,9>");
        if (image.ResultFormat == TernaryVmResultFormat.Complex) output.AppendLine("result complex");
        if (image.ResultFormat == TernaryVmResultFormat.ComplexP) output.AppendLine("result complexp");
        output.Append("words ").AppendLine(image.Words.Count.ToString(CultureInfo.InvariantCulture));
        foreach (TritNumber word in image.Words)
            output.AppendLine(word.ToString());
        return output.ToString();
    }

    /// <summary>
    /// Parse a complete image, validating version, result metadata, word widths, count and
    /// branch targets.
    /// </summary>
    /// <param name="text">Complete TRIADVM 1 through 6 text container, not an M1-profile image.</param>
    /// <returns>Validated image object with entry, version, result format and exact word encodings.</returns>
    /// <exception cref="FormatException">Header, metadata, count, word encoding, entry or branch target is invalid.</exception>
    public static TernaryVmImage Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        using var reader = new StringReader(text);
        int version = reader.ReadLine() switch
        {
            "TRIADVM 1" => 1,
            "TRIADVM 2" => 2,
            "TRIADVM 3" => 3,
            "TRIADVM 4" => 4,
            "TRIADVM 5" => 5,
            "TRIADVM 6" => 6,
            _ => throw new FormatException("Image header must be 'TRIADVM 1', 'TRIADVM 2', 'TRIADVM 3', 'TRIADVM 4', 'TRIADVM 5' or 'TRIADVM 6'.")
        };

        string? entryLine = reader.ReadLine();
        if (entryLine is null || !entryLine.StartsWith("entry ", StringComparison.Ordinal) ||
            !int.TryParse(entryLine.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int entryPoint))
            throw new FormatException("Image must contain a decimal 'entry' line.");

        string? wordsLine = reader.ReadLine();
        var resultFormat = TernaryVmResultFormat.Raw;
        if (wordsLine is not null && wordsLine.StartsWith("result", StringComparison.Ordinal))
        {
            resultFormat = wordsLine switch
            {
                "result tf<21,6>" when version >= 2 => TernaryVmResultFormat.F27,
                "result tf<18,9>" when version >= 4 => TernaryVmResultFormat.F27Range,
                "result complex" when version == 6 => TernaryVmResultFormat.Complex,
                "result complexp" when version == 6 => TernaryVmResultFormat.ComplexP,
                _ => throw new FormatException("Unsupported float result metadata for this image version.")
            };
            wordsLine = reader.ReadLine();
        }
        int maximumWords = TernaryVmImage.MaximumWords(version);
        if (wordsLine is null || !wordsLine.StartsWith("words ", StringComparison.Ordinal) ||
            !int.TryParse(wordsLine.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int count) ||
            count < 1 || count > maximumWords)
            throw new FormatException($"Image word count must be between 1 and {maximumWords}.");

        var words = new TritNumber[count];
        for (int i = 0; i < count; i++)
        {
            string? line = reader.ReadLine();
            if (line is null || line.Length != TernaryVmInteger.WordWidth)
                throw new FormatException($"Image word {i} must contain exactly 27 trits.");
            try
            {
                words[i] = TritNumber.Parse(line);
            }
            catch (FormatException exception)
            {
                throw new FormatException($"Image word {i} contains an invalid trit.", exception);
            }
        }

        if (reader.ReadLine() is not null)
            throw new FormatException("Image contains extra lines after its declared words.");

        ValidateBranchTargets(words, version);
        try
        {
            return new TernaryVmImage(words, entryPoint, version, resultFormat);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new FormatException("Image entry point is outside the declared words.", exception);
        }
    }

    /// <summary>
    /// Check the in-image targets of decodable branch instructions without treating
    /// undecodable data words as instructions.
    /// </summary>
    /// <param name="words">Ordered image words at addresses starting from zero.</param>
    /// <param name="version">Container version governing decoded branch interpretation; version five uses version four encodings.</param>
    /// <exception cref="FormatException">A decodable branch targets an address outside the image.</exception>
    internal static void ValidateBranchTargets(IReadOnlyList<TritNumber> words, int version = 1)
    {
        for (int address = 0; address < words.Count; address++)
        {
            TernaryVmInstruction instruction;
            try
            {
                instruction = TernaryVmInstructionCodec.Decode(words[address], version == 5 ? 4 : version);
            }
            catch (TernaryVmDecodeException)
            {
                continue;
            }

            if (instruction.Opcode is not (
                TernaryVmOpcode.Branch or
                TernaryVmOpcode.BranchZero or
                TernaryVmOpcode.BranchNegative or
                TernaryVmOpcode.BranchPositive))
                continue;

            long target = address + 1L + instruction.Immediate;
            if (target < 0 || target >= words.Count)
                throw new FormatException($"Branch at image address {address} targets outside the image.");
        }
    }
}
