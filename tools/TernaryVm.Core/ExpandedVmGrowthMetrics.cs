namespace Triad.TernaryVm;

/// <summary>Optional host-side counters; not guest memory or modeled hardware cycles.</summary>
public sealed class ExpandedVmGrowthMetrics
{
    /// <summary>
    /// Terminal growth-failure diagnostic separating request size, logical extent
    /// fragmentation, ID availability and frame pressure.
    /// </summary>
    internal sealed record ArrayFailure(string Phase, string Cause, int RequestedWords,
        int FreeWords, int LargestExtent, int AvailableIdentifiers, int FreeFrames,
        int? ColdFrames, int ReclaimedFrames);
    internal ArrayFailure? TerminalArrayFailure { get; set; }

    public long Requests { get; internal set; }
    public long Failures { get; internal set; }
    public long NoOps { get; internal set; }
    public long Relocations { get; internal set; }
    public long LiveElementsRelocated { get; internal set; }
    public long PayloadWordsExamined { get; internal set; }
    public long NonzeroPayloadWordsWritten { get; internal set; }
    // Independent managed-parent diagnostics; do not fold them into the
    // existing scalar growth request/relocation/traffic schema.
    public long ManagedStringArrayParentAllocations { get; internal set; }
    public long ManagedStringArrayParentInitialWords { get; internal set; }
    public long ManagedStringArrayParentReleases { get; internal set; }
    public long ManagedStringArrayBulkRelocations { get; internal set; }
    public long ManagedStringArrayBulkReplacementWords { get; internal set; }
    public long ManagedStringArrayBulkPushSuccesses { get; internal set; }
    public long ManagedStringArrayBulkPopSuccesses { get; internal set; }
    // Separate pressure diagnostics for distinct bulk growth candidates.
    public long ManagedStringArrayBulkCandidateAttempts { get; internal set; }
    public long ManagedStringArrayBulkLogicalRejects { get; internal set; }
    public long ManagedStringArrayBulkPhysicalRejects { get; internal set; }
    public long ManagedStringArrayBulkFallbackRelocations { get; internal set; }

    public int PeakLogicalHeapWords { get; private set; }
    public int PeakAllocatedFrames { get; private set; }

    /// <summary>
    /// Observe peak logical heap words and allocated physical payload frames independently.
    /// </summary>
    internal void Observe(int logicalWords, int frames)
    {
        PeakLogicalHeapWords = Math.Max(PeakLogicalHeapWords, logicalWords);
        PeakAllocatedFrames = Math.Max(PeakAllocatedFrames, frames);
    }
}
