using Triad.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    private const int PrimitiveBackingHeaderWords = ArrayHeaderWords + 1;
    private readonly record struct PrimitiveBacking(ExpandedVmHandle Handle, int Length, int Capacity, long Tag);

    // Single-word values, including both registered F27 formats, reuse
    // the protected-array namespace and the same backing extent.
    private static bool IsPrimitiveFloatTag(long tag) =>
        tag is ProtectedFloatElementCodec.RangeFormatProtectedTag or
            ProtectedFloatElementCodec.PrecisionFormatProtectedTag;

    private static bool IsPrimitiveTag(long tag) =>
        tag is >= 1 and <= ExpandedVmMemoryProfile.WordTrits ||
        tag is ExpandedVmMemoryProfile.TritArrayTag or ExpandedVmMemoryProfile.BoolArrayTag or
            ExpandedVmMemoryProfile.CharArrayTag || IsPrimitiveFloatTag(tag);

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
        var storage = AllocatePrimitiveBacking(start, (int)length, (int)capacity, fixedCapacity ? -tag : tag);
        result = PublishIdentity(starts[1], storage);
        return null;
    }

    internal TernaryVmTrap? PrimitiveArrayIdentitySize(TritNumber reference, long expectedTag, out int length, out int capacity)
    {
        length = capacity = 0;
        if (DescribePrimitiveIdentity(reference, expectedTag, out _, out var descriptor) is { } fault) return fault;
        length = descriptor.Length;
        capacity = descriptor.Capacity;
        return null;
    }

    // Typed heap-only access. A caller cannot reinterpret a backing by passing
    // a different expected tag, including trit versus ti<1>.
    private TernaryVmTrap? DescribePrimitiveIdentity(TritNumber reference, long expectedTag,
        out ExpandedVmHandle identity, out PrimitiveBacking descriptor)
    {
        identity = default;
        descriptor = default;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (reference.Width != WordWidth) return TernaryVmTrap.InvalidEncoding;
        if (DescribeIdentityLink(reference, out identity, out var backing) is { } fault) return fault;
        if (DescribePrimitiveBacking(backing, out descriptor) is { } bad) return bad;
        return Math.Abs(descriptor.Tag) == expectedTag ? null : TernaryVmTrap.BufferTypeMismatch;
    }

    // Validate protected storage, not the scalar input word. Float zeros
    // have a storage-only sentinel; other live words must decode exactly.
    private static TernaryVmTrap? ValidatePrimitiveWord(long tag, TritNumber value)
    {
        if (IsPrimitiveFloatTag(tag))
        {
            try { _ = ProtectedFloatElementCodec.ForSignedTag(tag).Decode([value]); }
            catch (TernaryVmDecodeException exception) { return exception.Trap; }
            return null;
        }
        if (value.Width != WordWidth) return TernaryVmTrap.InvalidEncoding;
        long raw = ToInt64(value);
        if (tag is >= 1 and <= WordWidth)
        {
            long max = MaximumForWidth((int)tag);
            return raw < -max || raw > max ? TernaryVmTrap.ArithmeticOverflow : null;
        }
        if (tag == ExpandedVmMemoryProfile.TritArrayTag)
            return raw is >= -1 and <= 1 ? null : TernaryVmTrap.InvalidEncoding;
        if (tag == ExpandedVmMemoryProfile.BoolArrayTag)
            return raw is 0 or 1 ? null : TernaryVmTrap.InvalidEncoding;
        if (tag == ExpandedVmMemoryProfile.CharArrayTag)
            return raw is >= 0 and <= UnicodeScalar.Maximum && UnicodeScalar.IsValid((int)raw)
                ? null : TernaryVmTrap.InvalidEncoding;
        return TernaryVmTrap.BufferTypeMismatch;
    }

    internal TernaryVmTrap? LoadPrimitiveArrayIdentity(TritNumber reference, long index, long expectedTag,
        out TritNumber result)
    {
        result = Zero;
        if (DescribePrimitiveIdentity(reference, expectedTag, out _, out var a) is { } fault) return fault;
        if (index < 0 || index >= a.Length) return TernaryVmTrap.IndexOutOfBounds;
        var value = Read(a.Handle, PrimitiveBackingHeaderWords + (int)index);
        if (IsPrimitiveFloatTag(expectedTag))
        {
            try { result = ProtectedFloatElementCodec.ForSignedTag(expectedTag).DecodeScalarWordFromStorage(value); }
            catch (TernaryVmDecodeException exception) { return exception.Trap; }
        }
        else
        {
            if (ValidatePrimitiveWord(expectedTag, value) is { } bad) return bad;
            result = value;
        }
        return null;
    }

    internal TernaryVmTrap? SnapshotPrimitiveArrayIdentity(TritNumber reference, long expectedTag, out TritNumber result)
    {
        result = Zero;
        if (DescribePrimitiveIdentity(reference, expectedTag, out _, out var a) is { } fault) return fault;
        return SnapshotIdentityBacking(a.Handle, out result);
    }

    internal TernaryVmTrap? StorePrimitiveArrayIdentity(TritNumber reference, long index, long expectedTag, TritNumber value)
    {
        if (DescribePrimitiveIdentity(reference, expectedTag, out var identity, out var a) is { } fault) return fault;
        if (index < 0 || index >= a.Length) return TernaryVmTrap.IndexOutOfBounds;
        // Convert and validate the scalar input before any allocator plan,
        // reference-count transition, or write. From here on the existing
        // shared transaction sees only the exact final storage word.
        if (IsPrimitiveFloatTag(expectedTag))
        {
            try { value = ProtectedFloatElementCodec.ForSignedTag(expectedTag).EncodeStorageWordFromScalar(value); }
            catch (TernaryVmDecodeException exception) { return exception.Trap; }
        }
        else if (ValidatePrimitiveWord(expectedTag, value) is { } bad) return bad;
        int i = (int)index;
        if (IsExclusiveIdentityBacking(a.Handle))
            return TryWrite(a.Handle, PrimitiveBackingHeaderWords + i, value)
                ? null : TernaryVmTrap.MemoryLimitExceeded;

        // Match the primitive architectural oracle: even a same-value
        // shared write detaches. Do not change the string no-op policy.
        if (ExpandedVmOwnershipWord.Plan(Read(a.Handle, 0), -1, out var drop) is { } countFault)
            return countFault;
        if (drop.Action != ExpandedVmOwnershipAction.Write)
            throw new InvalidOperationException("Cannot detach exclusive primitive storage.");

        int words = PrimitiveBackingHeaderWords + a.Capacity;
        if (!handles.TryPeekAllocation(words, out int start)) return TernaryVmTrap.MemoryLimitExceeded;

        // Project only the final live cells, never spare capacity. Zero is
        // representable without a physical store into a fresh destination.
        // Replaying the unchanged source avoids a capacity-sized host copy.
        int payloadStart = handles.Resolve(a.Handle, 0) + PrimitiveBackingHeaderWords;
        IEnumerable<(int Index, TritNumber Value)> Edited()
        {
            foreach (var slot in PrimitiveNonzeroSpan(payloadStart, i, 0)) yield return slot;
            if (!Zero.Equals(value)) yield return (i, value);
            foreach (var slot in PrimitiveNonzeroSpan(payloadStart + i + 1, a.Length - i - 1, i + 1))
                yield return slot;
        }

        var cold = new HashSet<int>();
        bool Fits(int address) => memory.Lookup(address).State == ExpandedVmPageState.Resident ||
            !cold.Add(address / Width) || cold.Count <= FreeFrames;
        if (!Fits(start) || !Fits(start + 1) || !Fits(start + 2) || !Fits(start + 3))
            return TernaryVmTrap.MemoryLimitExceeded;
        foreach (var (slot, copied) in Edited())
        {
            if (ValidatePrimitiveWord(expectedTag, copied) is { } invalid) return invalid;
            if (!Fits(start + PrimitiveBackingHeaderWords + slot))
                return TernaryVmTrap.MemoryLimitExceeded;
        }

        // Commit is infallible under the preflighted single-threaded heap.
        // Existing count/link words are resident and no child edges exist.
        var replacement = AllocatePrimitiveBacking(start, a.Length, a.Capacity, a.Tag);
        foreach (var (slot, copied) in Edited())
        {
            Write(replacement, PrimitiveBackingHeaderWords + slot, copied);
            if (SnapshotWork is { } work) work.ConstructedSlots++;
        }
        PublishDetachedBacking(identity, a.Handle, replacement, drop.Word!);
        return null;
    }

    private IEnumerable<(int Index, TritNumber Value)> PrimitiveNonzeroSpan(int start, int length, int resultOffset)
    {
        int end = start + length;
        for (int address = start; address < end;)
        {
            int next = Math.Min(end, (address / Width + 1) * Width);
            if (memory.Lookup(address).State == ExpandedVmPageState.Resident)
                for (int word = address; word < next; word++)
                {
                    var value = memory.Read(word);
                    if (SnapshotWork is { } work) work.CopyScanReads++;
                    if (!Zero.Equals(value)) yield return (resultOffset + word - start, value);
                }
            address = next;
        }
    }

    private ExpandedVmHandle AllocatePrimitiveBacking(int start, int length, int capacity, long signedTag)
    {
        if (!TryAllocate(PrimitiveBackingHeaderWords + capacity, out var storage) || handles.Resolve(storage, 0) != start)
            throw new InvalidOperationException("Primitive backing allocation diverged from preflight.");
        Write(storage, 0, ExpandedVmOwnershipWord.Initial);
        if (length != 0) Write(storage, 1, FromInt64(length));
        if (capacity != 0) Write(storage, 2, FromInt64(capacity));
        Write(storage, 3, FromInt64(signedTag));
        RegisterIdentityBacking(storage, IdentityBackingKind.Primitive);
        return storage;
    }

    private TernaryVmTrap? ReleasePrimitiveBacking(ExpandedVmHandle storage)
    {
        if (ExpandedVmOwnershipWord.Plan(Read(storage, 0), -1, out var plan) is { } fault) return fault;
        if (plan.Action == ExpandedVmOwnershipAction.Write) Write(storage, 0, plan.Word!);
        if (plan.Action == ExpandedVmOwnershipAction.Reclaim) ReleaseExtent(storage);
        return null;
    }
}
