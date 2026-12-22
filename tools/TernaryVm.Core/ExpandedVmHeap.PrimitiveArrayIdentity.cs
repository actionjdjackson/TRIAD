using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    private const int PrimitiveBackingHeaderWords = ArrayHeaderWords + 1;
    private readonly record struct PrimitiveBacking(ExpandedVmHandle Handle, int Length, int Capacity, long Tag);

    // Integer widths, distinct scalar tags, and char reuse the protected-array namespace.
    private static bool IsPrimitiveTag(long tag) =>
        tag is >= 1 and <= ExpandedVmMemoryProfile.WordTrits ||
        tag is ExpandedVmMemoryProfile.TritArrayTag or ExpandedVmMemoryProfile.BoolArrayTag or
            ExpandedVmMemoryProfile.CharArrayTag;

    private static bool IsSignedPrimitiveTag(long tag) =>
        tag != 0 && IsPrimitiveTag(tag < 0 ? -tag : tag);

    private TernaryVmTrap? DescribePrimitiveBacking(TritNumber reference, out PrimitiveBacking descriptor)
    {
        descriptor = default;
        if (!TryGetLiveHandle(reference, out var handle, out int words)) return TernaryVmTrap.MemoryBounds;
        if (!IsIdentityBacking(handle, IdentityBackingKind.Primitive)) return TernaryVmTrap.BufferTypeMismatch;
        if (words < PrimitiveBackingHeaderWords || !ExpandedVmOwnershipWord.IsLiveCount(Read(handle, 0)))
            return TernaryVmTrap.InvalidEncoding;
        long length = ToInt64(Read(handle, 1)), capacity = ToInt64(Read(handle, 2)), tag = ToInt64(Read(handle, 3));
        if (!IsSignedPrimitiveTag(tag) || capacity != words - PrimitiveBackingHeaderWords || length < 0 || length > capacity)
            return TernaryVmTrap.InvalidEncoding;
        descriptor = new(handle, (int)length, (int)capacity, tag);
        return null;
    }

    private TernaryVmTrap? DescribeAnyIdentity(TritNumber reference, out ExpandedVmHandle identity, out ExpandedVmHandle storage)
    {
        storage = default;
        identity = default;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (DescribeIdentityLink(reference, out identity, out var backing) is { } fault) return fault;
        if (!TryGetLiveHandle(backing, out storage, out _)) return TernaryVmTrap.MemoryBounds;
        if (IsIdentityBacking(storage, IdentityBackingKind.Primitive))
            return DescribePrimitiveBacking(backing, out _);
        return DescribeManagedStringArray(backing, out _, backing: true);
    }

    // Heap-only checkpoint: no guest selector or compiler changes.
    internal TernaryVmTrap? CreatePrimitiveArrayIdentity(long length, long capacity, long tag, bool fixedCapacity, out TritNumber result)
    {
        result = Zero;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (!IsPrimitiveTag(tag)) return TernaryVmTrap.BufferTypeMismatch;
        if (length < 0 || capacity < length) return TernaryVmTrap.InvalidAllocationSize;
        if (capacity > ExpandedVmMemoryProfile.LogicalWords - PrimitiveBackingHeaderWords - IdentityWords)
            return TernaryVmTrap.MemoryLimitExceeded;
        int words = PrimitiveBackingHeaderWords + (int)capacity;
        if (!handles.TryPlanAllocations([words, IdentityWords], out var starts)) return TernaryVmTrap.MemoryLimitExceeded;
        var cold = new HashSet<int>();
        bool Fits(int address) => memory.Lookup(address).State == ExpandedVmPageState.Resident ||
            !cold.Add(address / Width) || cold.Count <= FreeFrames;
        int start = starts[0];
        if (!Fits(start) || (length != 0 && !Fits(start + 1)) || (capacity != 0 && !Fits(start + 2)) ||
            !Fits(start + 3) || !Fits(starts[1]) || !Fits(starts[1] + 1)) return TernaryVmTrap.MemoryLimitExceeded;
        if (!TryAllocate(words, out var storage) || handles.Resolve(storage, 0) != start)
            throw new InvalidOperationException("Primitive backing allocation diverged from preflight.");
        Write(storage, 0, ExpandedVmOwnershipWord.Initial);
        if (length != 0) Write(storage, 1, FromInt64(length));
        if (capacity != 0) Write(storage, 2, FromInt64(capacity));
        Write(storage, 3, FromInt64(fixedCapacity ? -tag : tag));
        RegisterIdentityBacking(storage, IdentityBackingKind.Primitive);
        result = PublishIdentity(starts[1], storage);
        return null;
    }

    internal TernaryVmTrap? PrimitiveArrayIdentitySize(TritNumber reference, long expectedTag, out int length, out int capacity)
    {
        length = capacity = 0;
        if (DescribeIdentityLink(reference, out _, out var backing) is { } fault) return fault;
        if (DescribePrimitiveBacking(backing, out var descriptor) is { } bad) return bad;
        if (Math.Abs(descriptor.Tag) != expectedTag) return TernaryVmTrap.BufferTypeMismatch;
        length = descriptor.Length;
        capacity = descriptor.Capacity;
        return null;
    }

    private TernaryVmTrap? ReleasePrimitiveBacking(ExpandedVmHandle storage)
    {
        if (ExpandedVmOwnershipWord.Plan(Read(storage, 0), -1, out var plan) is { } fault) return fault;
        if (plan.Action == ExpandedVmOwnershipAction.Write) Write(storage, 0, plan.Word!);
        if (plan.Action == ExpandedVmOwnershipAction.Reclaim) ReleaseExtent(storage);
        return null;
    }
}
