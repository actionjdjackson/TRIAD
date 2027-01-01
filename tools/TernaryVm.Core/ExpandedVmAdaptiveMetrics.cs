namespace Triad.TernaryVm;

/// <summary>Optional host diagnostics for adaptive integer pushes, schema 1.</summary>
internal sealed class ExpandedVmAdaptiveMetrics
{
    // Opt-in snapshot of the most recent growth, before any candidate is staged.
    /// <summary>
    /// Whether to capture the heap layout immediately before attempting growth.
    /// </summary>
    internal bool CaptureLayout { get; set; }
    /// <summary>
    /// Optional textual snapshot of the most recent pre-growth logical extents and page states.
    /// </summary>
    internal string? BeforeGrowthLayout { get; set; }
    /// <summary>
    /// Largest available contiguous logical extent in words at the captured growth boundary.
    /// </summary>
    internal int BeforeGrowthLargestFreeExtent { get; set; }
    /// <summary>
    /// Number of attempted adaptive pushes.
    /// </summary>
    public long Attempts { get; internal set; }
    /// <summary>
    /// Number of attempted pushes returning a trap.
    /// </summary>
    public long Failures { get; internal set; }
    /// <summary>
    /// Number of successful pushes using existing spare capacity.
    /// </summary>
    public long SpareSuccesses { get; internal set; }
    /// <summary>
    /// Number of successful growth selections, summed across all four factor categories.
    /// </summary>
    public long GrowthSuccesses => Initial + Triple + Double + ThreeHalves;
    /// <summary>
    /// Number of growth candidates attempted.
    /// </summary>
    public long Candidates { get; internal set; }
    /// <summary>
    /// Candidates rejected before staging because logical relocation could not be reserved.
    /// </summary>
    public long LogicalRejects { get; internal set; }
    /// <summary>
    /// Candidates rejected by the destination frame preflight.
    /// </summary>
    public long StagingRejects { get; internal set; }
    /// <summary>
    /// Candidates rejected because the append would lack backing after staging and detaching.
    /// </summary>
    public long AppendRejects { get; internal set; }
    /// <summary>
    /// Number of successful initial allocations selected from zero capacity.
    /// </summary>
    public long Initial { get; private set; }
    /// <summary>
    /// Number of successful selections of the encoded triple-capacity factor.
    /// </summary>
    public long Triple { get; private set; }
    /// <summary>
    /// Number of successful selections of the encoded double-capacity factor.
    /// </summary>
    public long Double { get; private set; }
    /// <summary>
    /// Number of successful selections of the encoded three-halves factor.
    /// </summary>
    public long ThreeHalves { get; private set; }
    /// <summary>
    /// Cumulative live elements moved by successful growth selections.
    /// </summary>
    public long LiveElementsRelocated { get; private set; }
    /// <summary>
    /// Resident payload words examined during adaptive preflight scans.
    /// </summary>
    public long PreflightReads { get; internal set; }
    /// <summary>
    /// Resident payload words read during the committed relocation copy pass.
    /// </summary>
    public long CopyReads { get; internal set; }
    /// <summary>
    /// Nonzero payload words copied during committed relocation passes.
    /// </summary>
    public long NonzeroCopies { get; internal set; }
    /// <summary>
    /// Number of successful append operations, not individual metadata stores.
    /// </summary>
    public long AppendStores { get; internal set; }
    /// <summary>
    /// Maximum sampled logical heap words including the staged replacement.
    /// </summary>
    public int PeakStagingWords { get; private set; }
    /// <summary>
    /// Maximum sampled allocated frames after destination staging but before source detachment.
    /// </summary>
    public int PeakBeforeDetachFrames { get; private set; }
    /// <summary>
    /// Maximum sampled allocated frames after a successful append.
    /// </summary>
    public int PeakAfterAppendFrames { get; private set; }

    /// <summary>
    /// Record the highest number of logical payload words staged by an adaptive relocation.
    /// </summary>
    /// <param name="words">Current logical heap occupancy in words, including the staged extent.</param>
    internal void ObserveStaging(int words) => PeakStagingWords = Math.Max(PeakStagingWords, words);
    /// <summary>
    /// Record the peak frame occupancy before detaching a source extent.
    /// </summary>
    /// <param name="frames">Current allocated frame count for the shared memory pool.</param>
    internal void ObserveBeforeDetach(int frames) => PeakBeforeDetachFrames = Math.Max(PeakBeforeDetachFrames, frames);
    /// <summary>
    /// Record the peak frame occupancy after appending the incoming element.
    /// </summary>
    /// <param name="frames">Current allocated frame count for the shared memory pool.</param>
    internal void ObserveAfterAppend(int frames) => PeakAfterAppendFrames = Math.Max(PeakAfterAppendFrames, frames);

    /// <summary>
    /// Charge relocated live elements and record the selected initial or encoded 3x, 2x or
    /// 1.5x growth factor.
    /// </summary>
    /// <param name="factor">Encoded selection category: 0 for initial, 6 for triple, 4 for double, 3 for three-halves.</param>
    /// <param name="length">Old live element count moved by this selection.</param>
    /// <exception cref="InvalidOperationException">An unrecognized factor identifier is supplied.</exception>
    internal void Selected(int factor, int length)
    {
        LiveElementsRelocated += length;
        switch (factor)
        {
            case 0: Initial++; break;
            case 6: Triple++; break;
            case 4: Double++; break;
            case 3: ThreeHalves++; break;
            default: throw new InvalidOperationException("Unexpected growth factor.");
        }
    }
}
