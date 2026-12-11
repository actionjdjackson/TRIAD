namespace Triad.TernaryVm;

public sealed class TernaryVmImage
{
    private readonly TritNumber[] words;

    public TernaryVmImage(IEnumerable<TritNumber> words, int entryPoint = 0, int version = 1)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (version is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(version), "Supported image versions are 1 and 2.");
        Version = version;
        this.words = words.ToArray();
        if (this.words.Length is < 1 or > TernaryVmMachine.RamWordCount)
            throw new ArgumentOutOfRangeException(nameof(words), $"Image must contain between 1 and {TernaryVmMachine.RamWordCount} words.");
        if (this.words.Any(word => word is null || word.Width != TernaryVmInteger.WordWidth))
            throw new ArgumentException("Every image word must contain exactly 27 trits.", nameof(words));
        if (entryPoint < 0 || entryPoint >= this.words.Length)
            throw new ArgumentOutOfRangeException(nameof(entryPoint), "Entry point must be inside the image.");

        EntryPoint = entryPoint;
        Words = Array.AsReadOnly(this.words);
    }

    public int Version { get; }
    public int EntryPoint { get; }
    public IReadOnlyList<TritNumber> Words { get; }
}
