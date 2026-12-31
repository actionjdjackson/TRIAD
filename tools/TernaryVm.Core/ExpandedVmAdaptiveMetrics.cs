namespace Triad.TernaryVm;

/// <summary>Optional host diagnostics for adaptive integer pushes, schema 1.</summary>
internal sealed class ExpandedVmAdaptiveMetrics
{
    // Opt-in snapshot of the most recent growth, before any candidate is staged.
    internal bool CaptureLayout { get; set; }
    internal string? BeforeGrowthLayout { get; set; }
    internal int BeforeGrowthLargestFreeExtent { get; set; }
    public long Attempts { get; internal set; }
    public long Failures { get; internal set; }
    public long SpareSuccesses { get; internal set; }
    public long GrowthSuccesses => Initial + Triple + Double + ThreeHalves;
    public long Candidates { get; internal set; }
    public long LogicalRejects { get; internal set; }
    public long StagingRejects { get; internal set; }
    public long AppendRejects { get; internal set; }
    public long Initial { get; private set; }
    public long Triple { get; private set; }
    public long Double { get; private set; }
    public long ThreeHalves { get; private set; }
    public long LiveElementsRelocated { get; private set; }
    public long PreflightReads { get; internal set; }
    public long CopyReads { get; internal set; }
    public long NonzeroCopies { get; internal set; }
    public long AppendStores { get; internal set; }
    public int PeakStagingWords { get; private set; }
    public int PeakBeforeDetachFrames { get; private set; }
    public int PeakAfterAppendFrames { get; private set; }

    /// <summary>
    /// Record the highest number of logical payload words staged by an adaptive relocation.
    /// </summary>
    internal void ObserveStaging(int words) => PeakStagingWords = Math.Max(PeakStagingWords, words);
    /// <summary>
    /// Record the peak frame occupancy before detaching a source extent.
    /// </summary>
    internal void ObserveBeforeDetach(int frames) => PeakBeforeDetachFrames = Math.Max(PeakBeforeDetachFrames, frames);
    /// <summary>
    /// Record the peak frame occupancy after appending the incoming element.
    /// </summary>
    internal void ObserveAfterAppend(int frames) => PeakAfterAppendFrames = Math.Max(PeakAfterAppendFrames, frames);

    /// <summary>
    /// Charge relocated live elements and record the selected initial or encoded 3x, 2x or
    /// 1.5x growth factor.
    /// </summary>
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
