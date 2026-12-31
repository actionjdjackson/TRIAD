using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Maintains stable array identities that refer to typed, reference-counted backing extents.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // Shared identity infrastructure. Kind certification is separate from
    // the authoritative protected ownership words and backing link.
    private const int IdentityWords = 2;
    private HashSet<ExpandedVmHandle>? arrayIdentities;
    /// <summary>
    /// Certifies the backing's protected element representation independently of
    /// guest-supplied tag words.
    /// </summary>
    internal enum IdentityBackingKind { String, Primitive, Complex }
    private Dictionary<ExpandedVmHandle, IdentityBackingKind>? identityStorage;

    /// <summary>
    /// Check whether the live handle has the specified certified backing kind.
    /// </summary>
    private bool IsIdentityBacking(ExpandedVmHandle handle, IdentityBackingKind kind) =>
        identityStorage is not null && identityStorage.TryGetValue(handle, out var actual) && actual == kind;

    /// <summary>
    /// Identify primitive and complex backings, which do not own child string handles.
    /// </summary>
    private bool IsUnmanagedIdentityBacking(ExpandedVmHandle handle) =>
        IsIdentityBacking(handle, IdentityBackingKind.Primitive) ||
        IsIdentityBacking(handle, IdentityBackingKind.Complex);

    /// <summary>
    /// Record the trusted backing kind after allocation.
    /// </summary>
    private void RegisterIdentityBacking(ExpandedVmHandle handle, IdentityBackingKind kind) =>
        (identityStorage ??= new()).Add(handle, kind);

    /// <summary>
    /// Validate an identity's extent and live ownership word and read its backing reference.
    /// </summary>
    private TernaryVmTrap? DescribeIdentityLink(TritNumber reference, out ExpandedVmHandle handle,
        out TritNumber backing)
    {
        backing = Zero;
        if (!TryGetLiveHandle(reference, out handle, out int words)) return TernaryVmTrap.MemoryBounds;
        if (arrayIdentities?.Contains(handle) != true) return TernaryVmTrap.BufferTypeMismatch;
        if (words != IdentityWords || !ExpandedVmOwnershipWord.IsLiveCount(Read(handle, 0)))
            return TernaryVmTrap.InvalidEncoding;
        backing = Read(handle, 1);
        return null;
    }

    /// <summary>
    /// Allocate and initialize a preflighted identity with one owner and the specified
    /// backing link.
    /// </summary>
    private TritNumber PublishIdentity(int start, ExpandedVmHandle storage)
    {
        if (!TryAllocate(IdentityWords, out var handle) || handles.Resolve(handle, 0) != start)
            throw new InvalidOperationException("Identity allocation diverged from preflight.");
        Write(handle, 0, ExpandedVmOwnershipWord.Initial);
        Write(handle, 1, storage.Pack());
        (arrayIdentities ??= new()).Add(handle);
        return handle.Pack();
    }

    // Caller must validate the typed backing before invoking this primitive.
    private TernaryVmTrap? SnapshotIdentityBacking(ExpandedVmHandle storage, out TritNumber result)
    {
        result = Zero;
        if (ExpandedVmOwnershipWord.Plan(Read(storage, 0), 1, out var retain) is { } fault) return fault;
        if (!handles.TryPeekAllocation(IdentityWords, out int start)) return TernaryVmTrap.MemoryLimitExceeded;
        int frames = memory.Lookup(start).State == ExpandedVmPageState.Resident ? 0 : 1;
        if (start / Width != (start + 1) / Width &&
            memory.Lookup(start + 1).State != ExpandedVmPageState.Resident) frames++;
        if (frames > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;
        Write(storage, 0, retain.Word!);
        result = PublishIdentity(start, storage);
        if (SnapshotWork is { } work) work.Snapshots++;
        return null;
    }

    /// <summary>
    /// Test whether the backing has exactly one owning identity and can be mutated without
    /// detaching a snapshot.
    /// </summary>
    private bool IsExclusiveIdentityBacking(ExpandedVmHandle storage) =>
        Read(storage, 0).Equals(ExpandedVmOwnershipWord.Initial);

    // The replacement is already committed and the old backing has another owner.
    private void PublishDetachedBacking(ExpandedVmHandle identity, ExpandedVmHandle old,
        ExpandedVmHandle replacement, TritNumber remainingCount)
    {
        Write(identity, 1, replacement.Pack());
        Write(old, 0, remainingCount);
        if (SnapshotWork is { } work) work.Detachments++;
    }
}
