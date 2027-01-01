namespace Triad.TernaryVm;

/// <summary>Shared non-moving heap metadata contract; payload RAM belongs to the VM.</summary>
public interface ITernaryHeapAllocator
{
    /// <summary>
    /// Reserve a contiguous heap extent and return its generation-bearing handle, optionally
    /// pinned.
    /// </summary>
    /// <param name="words">Positive count of contiguous guest words to reserve.</param>
    /// <param name="handle">New extent identity on success; default on an ordinary capacity failure.</param>
    /// <param name="pinned">If true, create a pinned extent rather than an initially owned managed extent.</param>
    /// <returns>True when the requested extent is allocated, false when no suitable free extent exists.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The requested word count is nonpositive.</exception>
    bool TryAllocate(int words, out HeapHandle handle, bool pinned = false);
    /// <summary>
    /// Resolve a live generation-bearing handle and return its exact allocation size.
    /// </summary>
    /// <param name="handle">Live allocation identity, matching both address and generation.</param>
    /// <returns>Allocation size in guest words.</returns>
    /// <exception cref="InvalidOperationException">The handle is unknown or stale.</exception>
    int GetSize(HeapHandle handle);
    /// <summary>
    /// Retain a validated live handle according to the allocator's ownership contract.
    /// </summary>
    /// <param name="handle">Allocation identity to retain, checked for liveness.</param>
    void Retain(HeapHandle handle);
    /// <summary>
    /// Release a validated handle, reporting whether its allocation was reclaimed on this
    /// call.
    /// </summary>
    /// <param name="handle">Allocation identity whose reference is to be released.</param>
    /// <returns>True if the managed extent was reclaimed by this release; false if it remains live.</returns>
    bool Release(HeapHandle handle);
    /// <summary>
    /// Return detached heap metadata records for inspection, independent of payload RAM.
    /// </summary>
    /// <returns>Detached metadata records for the ordered extent partition, without payload words.</returns>
    IReadOnlyList<HeapBlockSnapshot> Snapshot();
    /// <summary>
    /// Report capacity, live/free/pinned words, fragmentation and lifetime counters.
    /// </summary>
    /// <returns>Current extent occupancy, fragmentation, and lifetime counters.</returns>
    HeapDiagnostics Diagnostics();
    /// <summary>
    /// Check the allocator's extent partition, ownership state and accounting invariants.
    /// </summary>
    /// <exception cref="InvalidOperationException">A heap partition, ownership or accounting invariant is violated.</exception>
    void ValidateInvariants();
    /// <summary>
    /// Determine whether one numeric word address lies inside a live allocated or pinned
    /// extent.
    /// </summary>
    /// <param name="address">Numeric guest word address, independent of handle provenance.</param>
    /// <returns>True if the address lies inside a live allocated or pinned extent.</returns>
    bool ContainsLiveWord(long address);
    /// <summary>
    /// Determine whether a bounded numeric span belongs to a single live extent.
    /// </summary>
    /// <param name="address">Starting numeric guest word address.</param>
    /// <param name="words">Span length in guest words.</param>
    /// <returns>True if the span satisfies the allocator's live-extent range checks within one allocation.</returns>
    bool ContainsLiveSpan(long address, long words);
}
