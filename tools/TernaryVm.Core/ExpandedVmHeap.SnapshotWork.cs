namespace Triad.TernaryVm;

// D3 test observer only. Offset classification is valid for the managed
// string, array and identity objects used by the D2 workloads. No raw
// allocation, relocation, bulk mutation or deep-copy coverage is claimed.
/// <summary>
/// Host-only test observer for count, header, payload, allocation and identity work in the
/// limited snapshot workloads; not a complete VM traffic profile.
/// </summary>
internal sealed class SnapshotServiceWork
{
    internal long CountReads, CountWrites, HeaderReads, HeaderWrites;
    internal long PayloadReads, PayloadWrites, CopyScanReads, ReleaseScanReads, ClearWrites;
    internal long Allocations, Releases, AllocatedWords, ReleasedWords;
    internal long EagerCopies, Snapshots, Detachments, ConstructedSlots;

    /// <summary>
    /// Classify a sampled read as ownership-count, header or payload traffic by object
    /// offset.
    /// </summary>
    /// <param name="offset">Word offset in the observed protected extent.</param>
    internal void Read(int offset)
    {
        if (offset == 0) CountReads++;
        else if (offset < 4) HeaderReads++;
        else PayloadReads++;
    }

    /// <summary>
    /// Classify a sampled write as ownership-count, header or payload traffic by object
    /// offset.
    /// </summary>
    /// <param name="offset">Word offset in the observed protected extent.</param>
    internal void Write(int offset)
    {
        if (offset == 0) CountWrites++;
        else if (offset < 4) HeaderWrites++;
        else PayloadWrites++;
    }

    /// <summary>
    /// Count an observed allocation and the number of words it reserves.
    /// </summary>
    /// <param name="words">Logical words in the newly reserved extent.</param>
    internal void Allocate(int words)
    {
        Allocations++;
        AllocatedWords += words;
    }

    /// <summary>
    /// Count an observed release and the number of words it relinquishes.
    /// </summary>
    /// <param name="words">Logical words in the released extent.</param>
    internal void Release(int words)
    {
        Releases++;
        ReleasedWords += words;
    }
}

/// <summary>
/// Exposes optional host-only snapshot work instrumentation to the managed heap paths.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    /// <summary>
    /// Optional snapshot workload observer; null disables these diagnostic increments.
    /// </summary>
    internal SnapshotServiceWork? SnapshotWork { get; set; }
}
