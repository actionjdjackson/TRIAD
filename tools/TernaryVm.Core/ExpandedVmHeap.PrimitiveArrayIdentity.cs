using Triad.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    private const int PrimitiveBackingHeaderWords = ArrayHeaderWords + 1;
    private readonly record struct PrimitiveBacking(ExpandedVmHandle Handle, int Length, int Capacity, long Tag)
    {
        public int ElementWords => ProtectedComplexElementCodec.IsAbsoluteTag(Math.Abs(Tag)) ? 2 : 1;
        public int ExtentWords => checked(PrimitiveBackingHeaderWords + Capacity * ElementWords);
    }

    private static int ElementWords(long tag) => ProtectedComplexElementCodec.IsAbsoluteTag(Math.Abs(tag)) ? 2 : 1;
    private static int MaximumIdentityCapacity(long tag) => MaximumPrimitiveIdentityCapacity / ElementWords(tag);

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

    private TernaryVmTrap? DescribePrimitiveBacking(TritNumber reference, out PrimitiveBacking descriptor, bool complex = false)
    {
        descriptor = default;
        if (!TryGetLiveHandle(reference, out var handle, out int words)) return TernaryVmTrap.MemoryBounds;
        if (!IsIdentityBacking(handle, complex ? IdentityBackingKind.Complex : IdentityBackingKind.Primitive))
            return TernaryVmTrap.BufferTypeMismatch;
        if (complex && !enableComplexArrayIdentities) return TernaryVmTrap.InvalidSystemCall;
        if (words < PrimitiveBackingHeaderWords || !ExpandedVmOwnershipWord.IsLiveCount(Read(handle, 0)))
            return TernaryVmTrap.InvalidEncoding;
        long length = ToInt64(Read(handle, 1)), capacity = ToInt64(Read(handle, 2)), tag = ToInt64(Read(handle, 3));
        bool validTag = complex ? ProtectedComplexElementCodec.IsAbsoluteTag(Math.Abs(tag)) : IsSignedPrimitiveTag(tag);
        int elementWords = complex ? 2 : 1;
        // Check before multiplication/narrowing: all header values are 27-trit words.
        if (!validTag || capacity < 0 || capacity > (words - PrimitiveBackingHeaderWords) / elementWords ||
            words != PrimitiveBackingHeaderWords + capacity * elementWords || length < 0 || length > capacity)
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
        if (IsIdentityBacking(storage, IdentityBackingKind.Complex))
            return DescribePrimitiveBacking(backing, out _, complex: true);
        return DescribeManagedStringArray(backing, out _, backing: true);
    }

    internal TernaryVmTrap? ClassifyArrayIdentity(TritNumber reference, out IdentityBackingKind kind)
    {
        kind = default;
        if (DescribeAnyIdentity(reference, out _, out var storage) is { } fault) return fault;
        // DescribeAnyIdentity has already validated the trusted kind and descriptor.
        kind = IsIdentityBacking(storage, IdentityBackingKind.Complex) ? IdentityBackingKind.Complex
            : IsIdentityBacking(storage, IdentityBackingKind.Primitive) ? IdentityBackingKind.Primitive
            : IdentityBackingKind.String;
        return null;
    }

    internal TernaryVmTrap? IsPrimitiveArrayIdentity(TritNumber reference, out bool isPrimitive)
    {
        isPrimitive = false;
        if (ClassifyArrayIdentity(reference, out var kind) is { } fault) return fault;
        // This legacy two-kind query must never reinterpret a multiword identity.
        if (kind == IdentityBackingKind.Complex) return TernaryVmTrap.BufferTypeMismatch;
        isPrimitive = kind == IdentityBackingKind.Primitive;
        return null;
    }

    // Heap-only checkpoint: no guest selector or compiler changes.
    internal TernaryVmTrap? CreatePrimitiveArrayIdentity(long length, long capacity, long tag, bool fixedCapacity, out TritNumber result)
    {
        result = Zero;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (!IsPrimitiveTag(tag)) return TernaryVmTrap.BufferTypeMismatch;
        return CreateUnmanagedArrayIdentity(length, capacity, tag, fixedCapacity, out result);
    }

    private TernaryVmTrap? CreateUnmanagedArrayIdentity(long length, long capacity, long tag, bool fixedCapacity, out TritNumber result)
    {
        result = Zero;
        if (length < 0 || capacity < length) return TernaryVmTrap.InvalidAllocationSize;
        if (capacity > MaximumIdentityCapacity(tag))
            return TernaryVmTrap.MemoryLimitExceeded;
        int words = checked(PrimitiveBackingHeaderWords + (int)capacity * ElementWords(tag));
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
        out ExpandedVmHandle identity, out PrimitiveBacking descriptor, bool complex = false)
    {
        identity = default;
        descriptor = default;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (reference.Width != WordWidth) return TernaryVmTrap.InvalidEncoding;
        if (DescribeIdentityLink(reference, out identity, out var backing) is { } fault) return fault;
        if (DescribePrimitiveBacking(backing, out descriptor, complex) is { } bad) return bad;
        return Math.Abs(descriptor.Tag) == expectedTag ? null : TernaryVmTrap.BufferTypeMismatch;
    }

    // Shared width-aware transaction engines still enter through the typed
    // scalar or complex descriptor gate; no legacy caller can widen a tag.
    private TernaryVmTrap? DescribeUnmanagedIdentity(TritNumber reference, long expectedTag,
        bool complex, out ExpandedVmHandle identity, out PrimitiveBacking backing) =>
        complex ? DescribeComplexIdentity(reference, expectedTag, out identity, out backing) :
            DescribePrimitiveIdentity(reference, expectedTag, out identity, out backing);

    private static TernaryVmTrap? ValidateUnmanagedStorageWord(long tag, TritNumber value)
    {
        if (!ProtectedComplexElementCodec.IsAbsoluteTag(tag)) return ValidatePrimitiveWord(tag, value);
        try { ProtectedComplexElementCodec.ForSignedTag(tag).ValidateStorageComponent(value); }
        catch (TernaryVmDecodeException exception) { return exception.Trap; }
        return null;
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
        return DecodePrimitiveScalar(expectedTag, Read(a.Handle, PrimitiveBackingHeaderWords + (int)index), out result);
    }

    private static TernaryVmTrap? DecodePrimitiveScalar(long tag, TritNumber value, out TritNumber result)
    {
        result = Zero;
        if (IsPrimitiveFloatTag(tag))
        {
            try { result = ProtectedFloatElementCodec.ForSignedTag(tag).DecodeScalarWordFromStorage(value); }
            catch (TernaryVmDecodeException exception) { return exception.Trap; }
        }
        else
        {
            if (ValidatePrimitiveWord(tag, value) is { } bad) return bad;
            result = value;
        }
        return null;
    }

    private static TernaryVmTrap? EncodePrimitiveScalar(long tag, TritNumber value, out TritNumber storage)
    {
        storage = value;
        if (IsPrimitiveFloatTag(tag))
        {
            try { storage = ProtectedFloatElementCodec.ForSignedTag(tag).EncodeStorageWordFromScalar(value); }
            catch (TernaryVmDecodeException exception) { return exception.Trap; }
            return null;
        }
        return ValidatePrimitiveWord(tag, value);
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
        if (EncodePrimitiveScalar(expectedTag, value, out var storage) is { } bad) return bad;
        value = storage;
        int i = (int)index;
        if (IsExclusiveIdentityBacking(a.Handle))
            return TryWrite(a.Handle, PrimitiveBackingHeaderWords + i, value)
                ? null : TernaryVmTrap.MemoryLimitExceeded;

        // Match the primitive architectural oracle: even a same-value
        // shared write detaches. Do not change the string no-op policy.
        int payloadStart = handles.Resolve(a.Handle, 0) + PrimitiveBackingHeaderWords;
        IEnumerable<(int Index, TritNumber Value)> Edited()
        {
            foreach (var slot in PrimitiveNonzeroSpan(payloadStart, i, 0)) yield return slot;
            if (!Zero.Equals(value)) yield return (i, value);
            foreach (var slot in PrimitiveNonzeroSpan(payloadStart + i + 1, a.Length - i - 1, i + 1))
                yield return slot;
        }
        return ReplacePrimitiveBacking(identity, a, a.Length, a.Capacity, Edited());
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
        if (!TryAllocate(checked(PrimitiveBackingHeaderWords + capacity * ElementWords(signedTag)), out var storage) ||
            handles.Resolve(storage, 0) != start)
            throw new InvalidOperationException("Primitive backing allocation diverged from preflight.");
        Write(storage, 0, ExpandedVmOwnershipWord.Initial);
        if (length != 0) Write(storage, 1, FromInt64(length));
        if (capacity != 0) Write(storage, 2, FromInt64(capacity));
        Write(storage, 3, FromInt64(signedTag));
        RegisterIdentityBacking(storage, ElementWords(signedTag) == 2 ? IdentityBackingKind.Complex : IdentityBackingKind.Primitive);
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
