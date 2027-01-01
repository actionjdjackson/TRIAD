namespace Triad.TernaryVm;

/// <summary>Detached cumulative logical 27-trit metadata transfers. Shift, clearing
/// and initialization counters are subsets of the primary transfer counters.</summary>
/// <param name="GlobalReads">Logical 27-trit reads of the sixteen global words.</param>
/// <param name="GlobalWrites">Logical writes of those global words.</param>
/// <param name="DescriptorReads">Logical reads of descriptor storage, including shifts and inactive scans.</param>
/// <param name="DescriptorWrites">Logical writes of descriptor storage, including shifts, clearing and initialization.</param>
/// <param name="ShiftReads">Descriptor reads attributable to word shifts, already included in DescriptorReads.</param>
/// <param name="ShiftWrites">Descriptor writes attributable to shifts, already included in DescriptorWrites.</param>
/// <param name="ClearedWords">Descriptor words cleared on removal, already included in DescriptorWrites.</param>
/// <param name="InitializationWrites">Explicit initialization writes, already included in the primary write totals.</param>
/// <param name="ActiveWords">Current protected words occupied by global state and active descriptors.</param>
/// <param name="PeakActiveWords">Maximum active word count observed since initialization.</param>
/// <param name="ReservedWords">All reserved protected metadata words, including inactive descriptor capacity.</param>
public sealed record PackedHeapMemoryProfile(long GlobalReads, long GlobalWrites,
    long DescriptorReads, long DescriptorWrites, long ShiftReads, long ShiftWrites,
    long ClearedWords, long InitializationWrites, int ActiveWords, int PeakActiveWords,
    int ReservedWords)
{
    /// <summary>
    /// Total logical metadata reads across global and descriptor storage, without adding subset
    /// counters again.
    /// </summary>
    public long TotalReads => GlobalReads + DescriptorReads;
    /// <summary>
    /// Total logical metadata writes across global and descriptor storage, without
    /// double-counting shifts or clearing.
    /// </summary>
    public long TotalWrites => GlobalWrites + DescriptorWrites;
}
