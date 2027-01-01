namespace Triad.TernaryVm;

/// <summary>Optional host-side counters; not guest memory or modeled hardware cycles.</summary>
public sealed class ExpandedVmGrowthMetrics
{
    /// <summary>
    /// Terminal growth-failure diagnostic separating request size, logical extent
    /// fragmentation, ID availability and frame pressure.
    /// </summary>
    /// <param name="Phase">Name of the failing allocation or mutation phase.</param>
    /// <param name="Cause">Diagnostic reason for rejection.</param>
    /// <param name="RequestedWords">Requested logical extent size in words.</param>
    /// <param name="FreeWords">Available logical words at failure.</param>
    /// <param name="LargestExtent">Largest contiguous free extent in words.</param>
    /// <param name="AvailableIdentifiers">Available handle identifiers.</param>
    /// <param name="FreeFrames">Available physical frames.</param>
    /// <param name="ColdFrames">Cold frames required, or null when not determined.</param>
    /// <param name="ReclaimedFrames">Frames reclaimable from the prior extent in the diagnosed operation.</param>
    internal sealed record ArrayFailure(string Phase, string Cause, int RequestedWords,
        int FreeWords, int LargestExtent, int AvailableIdentifiers, int FreeFrames,
        int? ColdFrames, int ReclaimedFrames);
    /// <summary>
    /// Optional most recently recorded terminal array failure diagnostic.
    /// </summary>
    internal ArrayFailure? TerminalArrayFailure { get; set; }

    /// <summary>
    /// Number of raw, managed-string parent and classified string-identity reserve requests
    /// charged by machine dispatch.
    /// </summary>
    public long Requests { get; internal set; }
    /// <summary>
    /// Number of charged reserve requests returning a trap.
    /// </summary>
    public long Failures { get; internal set; }
    /// <summary>
    /// Number of raw or managed-string reserve operations already satisfied by current
    /// capacity.
    /// </summary>
    public long NoOps { get; internal set; }
    /// <summary>
    /// Number of committed relocations through the nonadaptive array staging path.
    /// </summary>
    public long Relocations { get; internal set; }
    /// <summary>
    /// Cumulative live single-word elements moved through the nonadaptive staging path.
    /// </summary>
    public long LiveElementsRelocated { get; internal set; }
    /// <summary>
    /// Resident payload words examined across nonadaptive relocation preflight and copy passes.
    /// </summary>
    public long PayloadWordsExamined { get; internal set; }
    /// <summary>
    /// Nonzero payload words written during successful nonadaptive relocations.
    /// </summary>
    public long NonzeroPayloadWordsWritten { get; internal set; }
    // Independent managed-parent diagnostics; do not fold them into the
    // existing scalar growth request/relocation/traffic schema.
    /// <summary>
    /// Number of string-array parent or identity-backing allocations through the common
    /// allocation helper.
    /// </summary>
    public long ManagedStringArrayParentAllocations { get; internal set; }
    /// <summary>
    /// Cumulative initial logical words reserved by recorded parent or backing allocations.
    /// </summary>
    public long ManagedStringArrayParentInitialWords { get; internal set; }
    /// <summary>
    /// Number of releases of direct registered managed string-array parents; excludes identity
    /// backing releases.
    /// </summary>
    public long ManagedStringArrayParentReleases { get; internal set; }
    /// <summary>
    /// Number of successful managed string-array bulk relocations.
    /// </summary>
    public long ManagedStringArrayBulkRelocations { get; internal set; }
    /// <summary>
    /// Cumulative replacement extent words allocated by successful managed string-array bulk
    /// relocations.
    /// </summary>
    public long ManagedStringArrayBulkReplacementWords { get; internal set; }
    /// <summary>
    /// Number of successful bulk appends through the managed parent bulk path, including an
    /// empty incoming array.
    /// </summary>
    public long ManagedStringArrayBulkPushSuccesses { get; internal set; }
    /// <summary>
    /// Number of successful direct managed parent bulk pop operations, including zero count.
    /// </summary>
    public long ManagedStringArrayBulkPopSuccesses { get; internal set; }
    // Separate pressure diagnostics for distinct bulk growth candidates.
    /// <summary>
    /// Number of distinct managed string-array bulk growth candidates attempted.
    /// </summary>
    public long ManagedStringArrayBulkCandidateAttempts { get; internal set; }
    /// <summary>
    /// Bulk candidates rejected before entering physical staging.
    /// </summary>
    public long ManagedStringArrayBulkLogicalRejects { get; internal set; }
    /// <summary>
    /// Bulk candidates rejected after entering staging.
    /// </summary>
    public long ManagedStringArrayBulkPhysicalRejects { get; internal set; }
    /// <summary>
    /// Number of successful bulk relocations selected after an earlier candidate rejection.
    /// </summary>
    public long ManagedStringArrayBulkFallbackRelocations { get; internal set; }

    /// <summary>
    /// Maximum sampled logical heap occupancy in words.
    /// </summary>
    public int PeakLogicalHeapWords { get; private set; }
    /// <summary>
    /// Maximum sampled allocated frame count in shared memory.
    /// </summary>
    public int PeakAllocatedFrames { get; private set; }

    /// <summary>
    /// Observe peak logical heap words and allocated physical payload frames independently.
    /// </summary>
    /// <param name="logicalWords">Current logical heap words, including transient allocations when sampled.</param>
    /// <param name="frames">Current allocated physical frames, across the shared memory pool.</param>
    internal void Observe(int logicalWords, int frames)
    {
        PeakLogicalHeapWords = Math.Max(PeakLogicalHeapWords, logicalWords);
        PeakAllocatedFrames = Math.Max(PeakAllocatedFrames, frames);
    }
}
