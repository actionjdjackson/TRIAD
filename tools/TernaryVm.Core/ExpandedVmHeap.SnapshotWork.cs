namespace Triad.TernaryVm;

// D3 test observer only. Offset classification is valid for the managed
// string, array and identity objects used by the D2 workloads. No raw
// allocation, relocation, bulk mutation or deep-copy coverage is claimed.
internal sealed class SnapshotServiceWork
{
    internal long CountReads, CountWrites, HeaderReads, HeaderWrites;
    internal long PayloadReads, PayloadWrites, CopyScanReads, ReleaseScanReads, ClearWrites;
    internal long Allocations, Releases, AllocatedWords, ReleasedWords;
    internal long EagerCopies, Snapshots, Detachments, ConstructedSlots;

    internal void Read(int offset)
    {
        if (offset == 0) CountReads++;
        else if (offset < 4) HeaderReads++;
        else PayloadReads++;
    }

    internal void Write(int offset)
    {
        if (offset == 0) CountWrites++;
        else if (offset < 4) HeaderWrites++;
        else PayloadWrites++;
    }

    internal void Allocate(int words)
    {
        Allocations++;
        AllocatedWords += words;
    }

    internal void Release(int words)
    {
        Releases++;
        ReleasedWords += words;
    }
}

public sealed partial class ExpandedVmHeap
{
    internal SnapshotServiceWork? SnapshotWork { get; set; }
}
