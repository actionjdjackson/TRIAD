using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements stable identities for managed string arrays, including shared-backing snapshots
/// and independent copies.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // D7E-3, heap only. These sets certify allocation kinds, never counts
    // or links. Neither kind is accepted by the legacy array services.
    /// <summary>
    /// Validated stable identity and its current managed string-array backing descriptor.
    /// </summary>
    /// <param name="Handle">Live identity handle.</param>
    /// <param name="Storage">Resolved string-array storage descriptor.</param>
    private readonly record struct ArrayIdentity(ExpandedVmHandle Handle, StringArrayDescriptor Storage);

    /// <summary>
    /// Resolve an identity's validated protected ownership and managed string-array backing.
    /// </summary>
    /// <param name="reference">Packed identity reference.</param>
    /// <param name="identity">Receives validated identity and backing descriptor on success.</param>
    /// <returns>Null on success or feature, reference, kind or descriptor trap.</returns>
    private TernaryVmTrap? DescribeIdentity(TritNumber reference, out ArrayIdentity identity)
    {
        identity = default;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (DescribeIdentityLink(reference, out var handle, out var backing) is { } fault) return fault;
        if (DescribeManagedStringArray(backing, out var storage, backing: true) is { } bad) return bad;
        identity = new(handle, storage);
        return null;
    }

    /// <summary>
    /// Check identity-to-backing links and trusted ownership-kind metadata for consistency.
    /// </summary>
    private void ValidateArrayIdentities()
    {
        if (arrayIdentities is null && identityStorage is null) return;
        var counts = new Dictionary<ExpandedVmHandle, int>();
        foreach (var id in arrayIdentities ?? [])
        {
            if (IsManagedString(id) || IsManagedStringArray(id) || identityStorage?.ContainsKey(id) == true ||
                DescribeAnyIdentity(id.Pack(), out _, out var storage) is not null)
                throw new InvalidOperationException("Invalid protected array identity.");
            counts[storage] = counts.GetValueOrDefault(storage) + 1;
        }
        if (counts.Count != (identityStorage?.Count ?? 0) || counts.Any(pair =>
            IsManagedString(pair.Key) || IsManagedStringArray(pair.Key) || ToInt64(Read(pair.Key, 0)) != pair.Value))
            throw new InvalidOperationException("Backing counts disagree with live array identities.");
    }

    // Aliases retain this identity only. Final release must first validate
    // and discharge the backing obligation, including any last child edges.
    /// <summary>
    /// Validate, retain or release an array identity; final release first discharges its
    /// backing ownership obligation.
    /// </summary>
    /// <param name="reference">Packed nonzero array identity reference.</param>
    /// <param name="operation">Signed operation: -1 release, 0 validate, 1 retain.</param>
    /// <returns>Null on success or validation, mode or ownership trap, including child obligations on final release.</returns>
    internal TernaryVmTrap? ArrayIdentityReference(TritNumber reference, long operation)
    {
        if (operation is < -1 or > 1) return TernaryVmTrap.InvalidSystemCall;
        if (DescribeAnyIdentity(reference, out var id, out var storage) is { } bad) return bad;
        if (ExpandedVmOwnershipWord.Plan(Read(id, 0), operation, out var plan) is { } fault) return fault;
        if (plan.Action == ExpandedVmOwnershipAction.Write) Write(id, 0, plan.Word!);
        if (plan.Action == ExpandedVmOwnershipAction.Reclaim)
        {
            if (IsUnmanagedIdentityBacking(storage))
            {
                if (ReleasePrimitiveBacking(storage) is { } failure) return failure;
            }
            else
            {
                if (DescribeManagedStringArray(storage.Pack(), out var descriptor, backing: true) is { } invalid) return invalid;
                if (ManagedStringArrayReference(descriptor, -1) is { } failure) return failure;
            }
            ReleaseExtent(id);
        }
        return null;
    }

    /// <summary>
    /// Create a second identity sharing the current string-array backing.
    /// </summary>
    /// <param name="reference">Packed source string-array identity.</param>
    /// <param name="result">Receives separately owned identity sharing its backing, initially zero.</param>
    /// <returns>Null on success or validation, count or resource trap.</returns>
    internal TernaryVmTrap? SnapshotArrayIdentity(TritNumber reference, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        return SnapshotIdentityBacking(id.Storage.Handle, out result);
    }

    /// <summary>
    /// Return the validated identity's logical length and capacity.
    /// </summary>
    /// <param name="reference">Packed string-array identity.</param>
    /// <param name="length">Receives logical element count, initially zero.</param>
    /// <param name="capacity">Receives capacity in child slots, initially zero.</param>
    /// <returns>Null on success or the validation trap.</returns>
    internal TernaryVmTrap? ArrayIdentitySize(TritNumber reference, out int length, out int capacity)
    {
        length = capacity = 0;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        length = id.Storage.Length;
        capacity = id.Storage.Capacity;
        return null;
    }

    /// <summary>
    /// Load a bounds-checked child reference through the identity's current backing.
    /// </summary>
    /// <param name="reference">Packed string-array identity.</param>
    /// <param name="index">Zero-based logical element index.</param>
    /// <param name="result">Receives owning packed child reference retained from its slot, zero for empty/failure.</param>
    /// <returns>Null on success or identity, bounds or child validation trap.</returns>
    internal TernaryVmTrap? LoadArrayIdentity(TritNumber reference, long index, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        return LoadManagedStringElement(id.Storage, index, out result);
    }

    // Sparse projections are replayed against unchanged source extents.
    // Every projection contains only nonzero slots in increasing index order.
    /// <summary>
    /// Repeatable sparse image of a proposed string-array backing, containing its final shape
    /// and nonzero child edges.
    /// </summary>
    /// <param name="Length">Final logical element count.</param>
    /// <param name="Capacity">Final reserved capacity in slots.</param>
    /// <param name="FixedCapacity">Whether the new backing has fixed capacity.</param>
    /// <param name="Slots">Nonzero child reference slots in increasing destination-relative element index order.</param>
    private sealed record Projection(int Length, int Capacity, bool FixedCapacity,
        IEnumerable<(int Index, TritNumber Value)> Slots);

    /// <summary>
    /// Project the selected prefix of a string backing for a replacement transaction.
    /// </summary>
    /// <param name="a">Validated source backing descriptor.</param>
    /// <param name="length">Number of leading elements to preserve.</param>
    /// <returns>Projection retaining the source capacity and capacity policy, with the selected prefix.</returns>
    private Projection Project(StringArrayDescriptor a, int length) =>
        new(length, a.Capacity, a.FixedCapacity, NonzeroCopySpan(CopySpan(a, 0, length), 0));

    // Each batch creates one storage, optionally a second (bulk pop), and
    // optionally an identity for the last storage. A unique suffix transfers
    // existing edges. A shared scalar pop needs a separate owning result.
    /// <summary>
    /// Preflight all child edges and physical/logical allocations, then construct one or two
    /// final backing images and optionally publish an identity.
    /// </summary>
    /// <param name="first">First final backing image.</param>
    /// <param name="target">Receives first allocated backing handle on success.</param>
    /// <param name="result">Receives the optional new packed identity, initially zero.</param>
    /// <param name="newIdentity">Whether to publish an identity for the last allocated backing.</param>
    /// <param name="suffix">Optional second image used to build a separate result backing.</param>
    /// <param name="transfer">Whether existing child ownership edges are transferred instead of retained.</param>
    /// <param name="popped">Optional additional child reference that needs an owning result after a shared scalar pop.</param>
    /// <returns>Null on success or child validation/count/resource trap before allocation or count updates.</returns>
    private TernaryVmTrap? BuildStorage(Projection first, out ExpandedVmHandle target, out TritNumber result,
        bool newIdentity = false, Projection? suffix = null, bool transfer = false, TritNumber? popped = null)
    {
        target = default;
        result = Zero;
        Projection[] images = suffix is null ? [first] : [first, suffix];
        var counts = new Dictionary<ExpandedVmHandle, int>();
        // Validate a projected child edge and accumulate the retain requirements for it.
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
        // Check each distinct cold page in the planned identity and backing initialization.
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
            {
                Write(last, ManagedStringArrayHeaderWords + index, value);
                if (SnapshotWork is { } work) work.ConstructedSlots++;
            }
            RegisterIdentityBacking(last, IdentityBackingKind.String);
            if (i == 0) target = last;
        }
        if (newIdentity) result = PublishIdentity(starts[^1], last);
        return null;
    }

    /// <summary>
    /// Allocate a new empty or default-filled string-array identity with the requested
    /// capacity policy.
    /// </summary>
    /// <param name="length">Initial logical element count, initially empty strings.</param>
    /// <param name="capacity">Initial capacity in child slots.</param>
    /// <param name="fixedCapacity">Whether growth beyond capacity is forbidden.</param>
    /// <param name="result">Receives new packed identity, initially zero.</param>
    /// <returns>Null on success or feature, shape or resource trap.</returns>
    internal TernaryVmTrap? CreateArrayIdentity(long length, long capacity, bool fixedCapacity, out TritNumber result)
    {
        result = Zero;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (length < 0 || capacity < length) return TernaryVmTrap.InvalidAllocationSize;
        if (capacity > MaximumManagedStringArrayCapacity) return TernaryVmTrap.MemoryLimitExceeded;
        return BuildStorage(new((int)length, (int)capacity, fixedCapacity, []), out _, out result, newIdentity: true);
    }

    /// <summary>
    /// Create an independent shallow or deep copy of the validated managed array identity.
    /// </summary>
    /// <param name="reference">Packed source identity.</param>
    /// <param name="deep">Whether to duplicate distinct child objects as well as the backing.</param>
    /// <param name="result">Receives new independent packed identity, initially zero.</param>
    /// <returns>Null on success or validation, ownership or resource trap.</returns>
    internal TernaryVmTrap? CopyArrayIdentity(TritNumber reference, bool deep, out TritNumber result)
    {
        result = Zero;
        if (DescribeIdentity(reference, out var id) is { } bad) return bad;
        return deep ? DeepCopyManagedStringArray(id.Storage, out result, identity: true) :
            BuildStorage(Project(id.Storage, id.Storage.Length), out _, out result, newIdentity: true);
    }

    /// <summary>
    /// Construct an independent string-array identity containing a checked slice of child
    /// references.
    /// </summary>
    /// <param name="reference">Packed source identity.</param>
    /// <param name="start">Zero-based first child index.</param>
    /// <param name="count">Number of selected child slots.</param>
    /// <param name="result">Receives new packed growable identity with exact result capacity, initially zero.</param>
    /// <returns>Null on success or validation, bounds, count or resource trap.</returns>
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

    /// <summary>
    /// Construct a new string-array identity with both input sequences concatenated.
    /// </summary>
    /// <param name="left">Packed first source identity.</param>
    /// <param name="right">Packed second source identity.</param>
    /// <param name="result">Receives new packed growable identity with exact combined capacity, initially zero.</param>
    /// <returns>Null on success or validation, size, count or resource trap; each copied occurrence owns its own edge.</returns>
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
