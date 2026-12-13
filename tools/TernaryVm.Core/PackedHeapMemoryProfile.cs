namespace Triad.TernaryVm;

/// <summary>Detached cumulative logical 27-trit metadata transfers. Shift, clearing
/// and initialization counters are subsets of the primary transfer counters.</summary>
public sealed record PackedHeapMemoryProfile(long GlobalReads, long GlobalWrites,
    long DescriptorReads, long DescriptorWrites, long ShiftReads, long ShiftWrites,
    long ClearedWords, long InitializationWrites, int ActiveWords, int PeakActiveWords,
    int ReservedWords)
{
    public long TotalReads => GlobalReads + DescriptorReads;
    public long TotalWrites => GlobalWrites + DescriptorWrites;
}
