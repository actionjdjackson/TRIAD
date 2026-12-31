namespace Triad.TernaryVm;

/// <summary>Shared non-moving heap metadata contract; payload RAM belongs to the VM.</summary>
public interface ITernaryHeapAllocator
{
    /// <summary>
    /// Reserve a contiguous heap extent and return its generation-bearing handle, optionally
    /// pinned.
    /// </summary>
    bool TryAllocate(int words, out HeapHandle handle, bool pinned = false);
    /// <summary>
    /// Resolve a live generation-bearing handle and return its exact allocation size.
    /// </summary>
    int GetSize(HeapHandle handle);
    /// <summary>
    /// Retain a validated live handle according to the allocator's ownership contract.
    /// </summary>
    void Retain(HeapHandle handle);
    /// <summary>
    /// Release a validated handle, reporting whether its allocation was reclaimed on this
    /// call.
    /// </summary>
    bool Release(HeapHandle handle);
    /// <summary>
    /// Return detached heap metadata records for inspection, independent of payload RAM.
    /// </summary>
    IReadOnlyList<HeapBlockSnapshot> Snapshot();
    /// <summary>
    /// Report capacity, live/free/pinned words, fragmentation and lifetime counters.
    /// </summary>
    HeapDiagnostics Diagnostics();
    /// <summary>
    /// Check the allocator's extent partition, ownership state and accounting invariants.
    /// </summary>
    void ValidateInvariants();
    /// <summary>
    /// Determine whether one numeric word address lies inside a live allocated or pinned
    /// extent.
    /// </summary>
    bool ContainsLiveWord(long address);
    /// <summary>
    /// Determine whether a bounded numeric span belongs to a single live extent.
    /// </summary>
    bool ContainsLiveSpan(long address, long words);
}
