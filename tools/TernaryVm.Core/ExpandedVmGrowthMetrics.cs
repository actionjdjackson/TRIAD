namespace Triad.TernaryVm;

/// <summary>Optional host-side counters; not guest memory or modeled hardware cycles.</summary>
public sealed class ExpandedVmGrowthMetrics
{
    public long Requests { get; internal set; }
    public long Failures { get; internal set; }
    public long NoOps { get; internal set; }
    public long Relocations { get; internal set; }
    public long LiveElementsRelocated { get; internal set; }
    public long PayloadWordsExamined { get; internal set; }
    public long NonzeroPayloadWordsWritten { get; internal set; }
    public int PeakLogicalHeapWords { get; private set; }
    public int PeakAllocatedFrames { get; private set; }

    internal void Observe(int logicalWords, int frames)
    {
        PeakLogicalHeapWords = Math.Max(PeakLogicalHeapWords, logicalWords);
        PeakAllocatedFrames = Math.Max(PeakAllocatedFrames, frames);
    }
}
