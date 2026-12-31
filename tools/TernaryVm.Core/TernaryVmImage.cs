namespace Triad.TernaryVm;

/// <summary>
/// Identifies how the image's returned register value should be interpreted and formatted.
/// </summary>
public enum TernaryVmResultFormat { Raw, F27, F27Range, Complex, ComplexP }

/// <summary>
/// Represents immutable versioned VM instruction words, entry point and result-format
/// metadata.
/// </summary>
public sealed class TernaryVmImage
{
    private readonly TritNumber[] words;

    /// <summary>
    /// Validate and capture image words, entry point and the version's supported result
    /// representation.
    /// </summary>
    public TernaryVmImage(IEnumerable<TritNumber> words, int entryPoint = 0, int version = 1,
        TernaryVmResultFormat resultFormat = TernaryVmResultFormat.Raw)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (version is not (1 or 2 or 3 or 4 or 5 or 6))
            throw new ArgumentOutOfRangeException(nameof(version), "Supported image versions are 1, 2, 3, 4, 5 and 6.");
        if (!Enum.IsDefined(resultFormat) || (resultFormat == TernaryVmResultFormat.F27 && version < 2) ||
            (resultFormat == TernaryVmResultFormat.F27Range && version < 4) ||
            (resultFormat is TernaryVmResultFormat.Complex or TernaryVmResultFormat.ComplexP && version < 6))
            throw new ArgumentOutOfRangeException(nameof(resultFormat), "Float result display requires a compatible image version.");
        ResultFormat = resultFormat;
        Version = version;
        this.words = words.ToArray();
        int maximumWords = MaximumWords(version);
        if (this.words.Length < 1 || this.words.Length > maximumWords)
            throw new ArgumentOutOfRangeException(nameof(words), $"Image must contain between 1 and {maximumWords} words.");
        if (this.words.Any(word => word is null || word.Width != TernaryVmInteger.WordWidth))
            throw new ArgumentException("Every image word must contain exactly 27 trits.", nameof(words));
        if (entryPoint < 0 || entryPoint >= this.words.Length)
            throw new ArgumentOutOfRangeException(nameof(entryPoint), "Entry point must be inside the image.");

        EntryPoint = entryPoint;
        Words = Array.AsReadOnly(this.words);
    }

    /// <summary>
    /// Return the maximum image word count permitted by the specified supported version.
    /// </summary>
    internal static int MaximumWords(int version) => version is 5 or 6
        ? ExpandedVmMemoryProfile.InstalledWords : TernaryVmMachine.RamWordCount;

    public TernaryVmResultFormat ResultFormat { get; }
    public int Version { get; }
    public int EntryPoint { get; }
    public IReadOnlyList<TritNumber> Words { get; }
}
