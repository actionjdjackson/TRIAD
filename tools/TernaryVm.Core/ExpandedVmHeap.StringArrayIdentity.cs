using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    // D7E-3, heap only. These sets certify allocation kinds, never counts
    // or links. Neither kind is accepted by the legacy array services.
    private const int IdentityWords = 2;
    private HashSet<ExpandedVmHandle>? arrayIdentities, identityStorage;
    private readonly record struct ArrayIdentity(ExpandedVmHandle Handle, StringArrayDescriptor Storage);

    private TernaryVmTrap? DescribeIdentity(TritNumber reference, out ArrayIdentity identity)
    {
        identity = default;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (!TryGetLiveHandle(reference, out var handle, out int words)) return TernaryVmTrap.MemoryBounds;
        if (arrayIdentities?.Contains(handle) != true) return TernaryVmTrap.BufferTypeMismatch;
        if (words != IdentityWords || !ExpandedVmOwnershipWord.IsLiveCount(Read(handle, 0)))
            return TernaryVmTrap.InvalidEncoding;
        if (DescribeManagedStringArray(Read(handle, 1), out var storage, backing: true) is { } bad) return bad;
        identity = new(handle, storage);
        return null;
    }

    private void ValidateArrayIdentities()
    {
        if (arrayIdentities is null && identityStorage is null) return;
        var counts = new Dictionary<ExpandedVmHandle, int>();
        foreach (var id in arrayIdentities ?? [])
        {
            if (IsManagedString(id) || IsManagedStringArray(id) || identityStorage?.Contains(id) == true ||
                DescribeIdentity(id.Pack(), out var owner) is not null)
                throw new InvalidOperationException("Invalid protected array identity.");
            var storage = owner.Storage.Handle;
            counts[storage] = counts.GetValueOrDefault(storage) + 1;
        }
        if (counts.Count != (identityStorage?.Count ?? 0) || counts.Any(pair =>
            IsManagedString(pair.Key) || IsManagedStringArray(pair.Key) || ToInt64(Read(pair.Key, 0)) != pair.Value))
            throw new InvalidOperationException("Backing counts disagree with live array identities.");
    }

    private TritNumber PublishIdentity(int start, ExpandedVmHandle storage)
    {
        if (!TryAllocate(IdentityWords, out var handle) || handles.Resolve(handle, 0) != start)
            throw new InvalidOperationException("Identity allocation diverged from preflight.");
        Write(handle, 0, ExpandedVmOwnershipWord.Initial);
        Write(handle, 1, storage.Pack());
        (arrayIdentities ??= new()).Add(handle);
        return handle.Pack();
    }

    // Aliases retain this identity only. Final release must first validate
    // and discharge the backing obligation, including any last child edges.
    internal TernaryVmTrap? ArrayIdentityReference(TritNumber reference, long operation)
    {
        if (operation is < -1 or > 1) return TernaryVmTrap.InvalidSystemCall;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        if (ExpandedVmOwnershipWord.Plan(Read(id.Handle, 0), operation, out var plan) is { } fault) return fault;
        if (plan.Action == ExpandedVmOwnershipAction.Write) Write(id.Handle, 0, plan.Word!);
        if (plan.Action == ExpandedVmOwnershipAction.Reclaim)
        {
            if (ManagedStringArrayReference(id.Storage, -1) is { } failure) return failure;
            ReleaseExtent(id.Handle);
        }
        return null;
    }

    internal TernaryVmTrap? SnapshotArrayIdentity(TritNumber reference, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var storage = id.Storage.Handle;
        if (ExpandedVmOwnershipWord.Plan(Read(storage, 0), 1, out var retain) is { } fault) return fault;
        if (!handles.TryPeekAllocation(IdentityWords, out int start)) return TernaryVmTrap.MemoryLimitExceeded;
        int frames = memory.Lookup(start).State == ExpandedVmPageState.Resident ? 0 : 1;
        if (start / Width != (start + 1) / Width &&
            memory.Lookup(start + 1).State != ExpandedVmPageState.Resident) frames++;
        if (frames > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;
        Write(storage, 0, retain.Word!);
        result = PublishIdentity(start, storage);
        return null;
    }

    internal TernaryVmTrap? ArrayIdentitySize(TritNumber reference, out int length, out int capacity)
    {
        length = capacity = 0;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        length = id.Storage.Length;
        capacity = id.Storage.Capacity;
        return null;
    }

    internal TernaryVmTrap? LoadArrayIdentity(TritNumber reference, long index, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        return LoadManagedStringElement(id.Storage, index, out result);
    }

    // Sparse projections are replayed against unchanged source extents.
    // Every projection contains only nonzero slots in increasing index order.
    private sealed record Projection(int Length, int Capacity, bool FixedCapacity,
        IEnumerable<(int Index, TritNumber Value)> Slots);

    private Projection Project(StringArrayDescriptor a, int length) =>
        new(length, a.Capacity, a.FixedCapacity, NonzeroCopySpan(CopySpan(a, 0, length), 0));

    // Each batch creates one storage, optionally a second (bulk pop), and
    // optionally an identity for the last storage. A unique suffix transfers
    // existing edges. A shared scalar pop needs a separate owning result.
    private TernaryVmTrap? BuildStorage(Projection first, out ExpandedVmHandle target, out TritNumber result,
        bool newIdentity = false, Projection? suffix = null, bool transfer = false, TritNumber? popped = null)
    {
        target = default;
        result = Zero;
        Projection[] images = suffix is null ? [first] : [first, suffix];
        var counts = new Dictionary<ExpandedVmHandle, int>();
        TernaryVmTrap? Edge(TritNumber value)
        {
            if (DescribeString(value, out var child) is { } bad) return bad;
            counts[child.Handle] = checked(counts.GetValueOrDefault(child.Handle) + 1);
            return null;
        }
        foreach (var image in images)
            foreach (var (_, value) in image.Slots)
                if (Edge(value) is { } bad) return bad;
        if (popped is not null && !Zero.Equals(popped) && Edge(popped) is { } invalid) return invalid;
        foreach (var (handle, n) in counts)
        {
            long count = ToInt64(Read(handle, 0));
            if (transfer && count < n) return TernaryVmTrap.InvalidEncoding;
            if (!transfer && count > ExpandedVmOwnershipWord.MaximumCount - n)
                return TernaryVmTrap.ArithmeticOverflow;
        }

        var words = images.Select(x => ManagedStringArrayHeaderWords + x.Capacity).ToList();
        if (newIdentity) words.Add(IdentityWords);
        if (!handles.TryPlanAllocations(words, out var starts)) return TernaryVmTrap.MemoryLimitExceeded;
        var cold = new HashSet<int>();
        bool Fits(int address) => memory.Lookup(address).State == ExpandedVmPageState.Resident ||
            !cold.Add(address / Width) || cold.Count <= FreeFrames;
        for (int i = 0; i < images.Length; i++)
        {
            int start = starts[i];
            var image = images[i];
            if (!Fits(start) || (image.Length != 0 && !Fits(start + 1)) ||
                (image.Capacity != 0 && !Fits(start + 2)) || !Fits(start + 3))
                return TernaryVmTrap.MemoryLimitExceeded;
            foreach (var (index, _) in image.Slots)
                if (!Fits(start + ManagedStringArrayHeaderWords + index)) return TernaryVmTrap.MemoryLimitExceeded;
        }
        if (newIdentity && (!Fits(starts[^1]) || !Fits(starts[^1] + 1))) return TernaryVmTrap.MemoryLimitExceeded;

        // No guest-visible failure remains. Never allocate a temporary full
        // copy and attempt an independently fallible mutation afterwards.
        if (!transfer) RetainBulkEdges(counts);
        ExpandedVmHandle last = default;
        for (int i = 0; i < images.Length; i++)
        {
            var image = images[i];
            last = AllocatePreflightedStringArray(starts[i], image.Length, image.Capacity, image.FixedCapacity);
            foreach (var (index, value) in image.Slots)
                Write(last, ManagedStringArrayHeaderWords + index, value);
            (identityStorage ??= new()).Add(last);
            if (i == 0) target = last;
        }
        if (newIdentity) result = PublishIdentity(starts[^1], last);
        return null;
    }

    internal TernaryVmTrap? CreateArrayIdentity(long length, long capacity, bool fixedCapacity, out TritNumber result)
    {
        result = Zero;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (length < 0 || capacity < length) return TernaryVmTrap.InvalidAllocationSize;
        if (capacity > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;
        return BuildStorage(new((int)length, (int)capacity, fixedCapacity, []), out _, out result, newIdentity: true);
    }

    internal TernaryVmTrap? CopyArrayIdentity(TritNumber reference, bool deep, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        return deep ? DeepCopyManagedStringArray(id.Storage, out result, identity: true) :
            BuildStorage(Project(id.Storage, id.Storage.Length), out _, out result, newIdentity: true);
    }

    internal TernaryVmTrap? SliceArrayIdentity(TritNumber reference, long start, long count, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        var a = id.Storage;
        if (start < 0 || count < 0 || start > a.Length || count > a.Length - start)
            return TernaryVmTrap.IndexOutOfBounds;
        var span = CopySpan(a, (int)start, (int)count);
        return BuildStorage(new(span.Length, span.Length, false, NonzeroCopySpan(span, 0)),
            out _, out result, newIdentity: true);
    }

    internal TernaryVmTrap? ConcatArrayIdentities(TritNumber left, TritNumber right, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(left, out var first) is { } leftFault) return leftFault;
        if (DescribeIdentity(right, out var second) is { } rightFault) return rightFault;
        var a = first.Storage;
        var b = second.Storage;
        long total = (long)a.Length + b.Length;
        if (total > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;
        // Both spans contribute edges, even for self-concat or a shared backing.
        var slots = NonzeroCopySlots(CopySpan(a, 0, a.Length), CopySpan(b, 0, b.Length));
        return BuildStorage(new((int)total, (int)total, false, slots), out _, out result, newIdentity: true);
    }
}
