using Triad.Architecture;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    private readonly record struct PrimitiveArrayCopySpan(int Start, int Length, int ResultOffset);

    private PrimitiveArrayCopySpan PrimitiveCopySpan(PrimitiveBacking array, int start, int length, int resultOffset = 0)
    {
        // Public indices, lengths and capacities are elements; the sparse
        // projection and every destination offset are measured in words.
        int width = array.ElementWords;
        int address = length == 0 ? 0 : handles.Resolve(array.Handle, checked(PrimitiveBackingHeaderWords + start * width));
        return new(address, checked(length * width), checked(resultOffset * width));
    }

    private IEnumerable<(int Index, TritNumber Value)> PrimitiveNonzeroCopySlots(
        PrimitiveArrayCopySpan first, PrimitiveArrayCopySpan second = default)
    {
        if (first.Length != 0)
            foreach (var slot in PrimitiveNonzeroSpan(first.Start, first.Length, first.ResultOffset))
                yield return slot;
        if (second.Length != 0)
            foreach (var slot in PrimitiveNonzeroSpan(second.Start, second.Length, second.ResultOffset))
                yield return slot;
    }

    private TernaryVmTrap? CopyPrimitiveArrayIdentitySpans(long tag, int length,
        PrimitiveArrayCopySpan first, PrimitiveArrayCopySpan second, out TritNumber result,
        int? capacity = null, long? signedTag = null)
    {
        result = Zero;
        int maximum = MaximumIdentityCapacity(tag);
        int width = ElementWords(tag);
        if (length < 0 || length > maximum)
            return TernaryVmTrap.MemoryLimitExceeded;
        int resultCapacity = capacity ?? length;
        long resultTag = signedTag ?? tag;
        if (resultCapacity < length || resultCapacity > maximum ||
            Math.Abs(resultTag) != tag ||
            !(IsSignedPrimitiveTag(resultTag) || ProtectedComplexElementCodec.IsAbsoluteTag(tag)))
            return TernaryVmTrap.InvalidAllocationSize;
        int backingWords = checked(PrimitiveBackingHeaderWords + resultCapacity * width);
        if (!handles.TryPlanAllocations([backingWords, IdentityWords], out var starts))
            return TernaryVmTrap.MemoryLimitExceeded;

        var coldPages = new HashSet<int>();
        bool Fits(int address)
        {
            if (memory.Lookup(address).State == ExpandedVmPageState.Resident) return true;
            coldPages.Add(address / Width);
            return coldPages.Count <= FreeFrames;
        }

        int backingStart = starts[0];
        if (!Fits(backingStart) ||
            (length != 0 && !Fits(backingStart + 1)) ||
            (resultCapacity != 0 && !Fits(backingStart + 2)) ||
            !Fits(backingStart + 3) ||
            !Fits(starts[1]) || !Fits(starts[1] + 1))
            return TernaryVmTrap.MemoryLimitExceeded;

        foreach (var (index, value) in PrimitiveNonzeroCopySlots(first, second))
        {
            if (index < 0 || index >= checked(length * width)) return TernaryVmTrap.InvalidEncoding;
            if (ValidateUnmanagedStorageWord(tag, value) is { } invalid) return invalid;
            if (!Fits(backingStart + PrimitiveBackingHeaderWords + index))
                return TernaryVmTrap.MemoryLimitExceeded;
        }

        var storage = AllocatePrimitiveBacking(backingStart, length, resultCapacity, resultTag);
        foreach (var (index, value) in PrimitiveNonzeroCopySlots(first, second))
            Write(storage, PrimitiveBackingHeaderWords + index, value);
        result = PublishIdentity(starts[1], storage);
        return null;
    }

    internal TernaryVmTrap? CopyPrimitiveArrayIdentity(TritNumber reference, long expectedTag, out TritNumber result) =>
        CopyUnmanagedArrayIdentity(reference, expectedTag, false, out result);

    internal TernaryVmTrap? CopyComplexArrayIdentity(TritNumber reference, long expectedTag, out TritNumber result) =>
        CopyUnmanagedArrayIdentity(reference, expectedTag, true, out result);

    private TernaryVmTrap? CopyUnmanagedArrayIdentity(TritNumber reference, long expectedTag, bool complex,
        out TritNumber result)
    {
        result = Zero;
        if (DescribeUnmanagedIdentity(reference, expectedTag, complex, out _, out var source) is { } fault)
            return fault;
        var span = PrimitiveCopySpan(source, 0, source.Length);
        var copyFault = CopyPrimitiveArrayIdentitySpans(expectedTag, source.Length, span, default,
            out result, source.Capacity, source.Tag);
        if (copyFault is null && SnapshotWork is { } work) work.EagerCopies++;
        return copyFault;
    }

    private static IEnumerable<int> PrimitiveBulkGrowthCandidates(int capacity, int required, long policy, int maximum)
    {
        if (required <= capacity)
        {
            yield return capacity;
            yield break;
        }
        if (policy == 0 || policy is < -1 or > 3) yield break;
        if (capacity == 0)
        {
            yield return required;
            yield break;
        }

        if (policy != -1)
        {
            long geometric = policy switch
            {
                1 => (3L * capacity + 1) / 2,
                2 => 2L * capacity,
                3 => 3L * capacity,
                _ => required
            };
            yield return (int)Math.Min(maximum, Math.Max(required, geometric));
            yield break;
        }

        var seen = new HashSet<int>();
        foreach (var (candidate, _) in AdaptiveArrayGrowth.Candidates(capacity))
        {
            int next = Math.Min(maximum, Math.Max(required, candidate));
            if (next > capacity && seen.Add(next)) yield return next;
        }
    }

    private IEnumerable<(int Index, TritNumber Value)> PrimitiveAppendProjection(
        PrimitiveBacking destination, PrimitiveBacking incoming)
    {
        var prefix = PrimitiveCopySpan(destination, 0, destination.Length);
        var append = PrimitiveCopySpan(incoming, 0, incoming.Length, destination.Length);
        foreach (var slot in PrimitiveNonzeroCopySlots(prefix, append)) yield return slot;
    }

    internal TernaryVmTrap? PushManyPrimitiveArrayIdentity(TritNumber reference, TritNumber source, long expectedTag, long policy) =>
        PushManyUnmanagedArrayIdentity(reference, source, expectedTag, policy, complex: false);

    internal TernaryVmTrap? PushManyComplexArrayIdentity(TritNumber reference, TritNumber source, long expectedTag, long policy) =>
        PushManyUnmanagedArrayIdentity(reference, source, expectedTag, policy, complex: true);

    private TernaryVmTrap? PushManyUnmanagedArrayIdentity(TritNumber reference, TritNumber source, long expectedTag, long policy, bool complex)
    {
        if (policy is < -1 or > 3) return TernaryVmTrap.InvalidSystemCall;
        if (DescribeUnmanagedIdentity(reference, expectedTag, complex, out var identity, out var destination) is { } fault)
            return fault;
        if (DescribeUnmanagedIdentity(source, expectedTag, complex, out _, out var incoming) is { } bad)
            return bad;
        if (incoming.Length == 0) return null;

        int width = destination.ElementWords;
        int maximum = MaximumIdentityCapacity(expectedTag);
        long requiredLong = (long)destination.Length + incoming.Length;
        if (requiredLong > maximum)
            return TernaryVmTrap.MemoryLimitExceeded;
        int required = (int)requiredLong;
        if (required > destination.Capacity && (destination.Tag < 0 || policy == 0))
            return TernaryVmTrap.IndexOutOfBounds;

        int overwrittenSpare = Math.Min(incoming.Length, destination.Capacity - destination.Length);
        if (overwrittenSpare != 0)
        {
            int spareStart = handles.Resolve(destination.Handle, checked(PrimitiveBackingHeaderWords + destination.Length * width));
            if (PrimitiveNonzeroSpan(spareStart, checked(overwrittenSpare * width), 0).Any())
                return TernaryVmTrap.InvalidEncoding;
        }

        if (required <= destination.Capacity && IsExclusiveIdentityBacking(destination.Handle))
        {
            int incomingStart = handles.Resolve(incoming.Handle, PrimitiveBackingHeaderWords);
            foreach (var (_, value) in PrimitiveNonzeroSpan(incomingStart, checked(incoming.Length * width), 0))
                if (ValidateUnmanagedStorageWord(expectedTag, value) is { } invalid) return invalid;

            int appendStart = handles.Resolve(destination.Handle,
                checked(PrimitiveBackingHeaderWords + destination.Length * width));
            int lengthAddress = handles.Resolve(destination.Handle, 1);
            var coldPages = new HashSet<int>();
            for (int i = 0; i < checked(incoming.Length * width); i++)
            {
                int address = appendStart + i;
                if (memory.Lookup(address).State != ExpandedVmPageState.Resident)
                    coldPages.Add(address / Width);
            }
            if (memory.Lookup(lengthAddress).State != ExpandedVmPageState.Resident)
                coldPages.Add(lengthAddress / Width);
            if (coldPages.Count > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;

            for (int i = 0; i < checked(incoming.Length * width); i++)
                Write(destination.Handle, checked(PrimitiveBackingHeaderWords + destination.Length * width) + i,
                    Read(incoming.Handle, PrimitiveBackingHeaderWords + i));
            Write(destination.Handle, 1, FromInt64(required));
            return null;
        }

        var slots = PrimitiveAppendProjection(destination, incoming);
        if (required <= destination.Capacity)
            return ReplacePrimitiveBacking(identity, destination, required, destination.Capacity, slots);

        foreach (int capacity in PrimitiveBulkGrowthCandidates(destination.Capacity, required, policy, maximum))
        {
            var replacement = ReplacePrimitiveBacking(identity, destination, required, capacity, slots);
            if (replacement is null || replacement != TernaryVmTrap.MemoryLimitExceeded)
                return replacement;
        }
        return TernaryVmTrap.MemoryLimitExceeded;
    }

    internal TernaryVmTrap? PopManyPrimitiveArrayIdentity(TritNumber reference, long count, long expectedTag, out TritNumber result) =>
        PopManyUnmanagedArrayIdentity(reference, count, expectedTag, false, out result);

    internal TernaryVmTrap? PopManyComplexArrayIdentity(TritNumber reference, long count, long expectedTag, out TritNumber result) =>
        PopManyUnmanagedArrayIdentity(reference, count, expectedTag, true, out result);

    private TernaryVmTrap? PopManyUnmanagedArrayIdentity(TritNumber reference, long count, long expectedTag,
        bool complex, out TritNumber result)
    {
        result = Zero;
        if (DescribeUnmanagedIdentity(reference, expectedTag, complex, out var identity, out var source) is { } fault)
            return fault;
        if (count < 0 || count > source.Length) return TernaryVmTrap.IndexOutOfBounds;

        int width = source.ElementWords;
        int suffixLength = (int)count;
        int remaining = source.Length - suffixLength;
        var suffix = PrimitiveCopySpan(source, remaining, suffixLength);
        if (suffixLength == 0)
            return CopyPrimitiveArrayIdentitySpans(expectedTag, 0, default, default, out result);

        if (IsExclusiveIdentityBacking(source.Handle))
        {
            if (CopyPrimitiveArrayIdentitySpans(expectedTag, suffixLength, suffix, default, out result) is { } copyFault)
                return copyFault;
            foreach (var (index, _) in PrimitiveNonzeroCopySlots(suffix))
                Write(source.Handle, checked(PrimitiveBackingHeaderWords + remaining * width + index), Zero);
            Write(source.Handle, 1, FromInt64(remaining));
            return null;
        }

        if (ExpandedVmOwnershipWord.Plan(Read(source.Handle, 0), -1, out var drop) is { } countFault)
            return countFault;
        if (drop.Action != ExpandedVmOwnershipAction.Write)
            throw new InvalidOperationException("Shared primitive backing became exclusive.");

        int prefixWords = source.ExtentWords;
        int suffixWords = checked(PrimitiveBackingHeaderWords + suffixLength * width);
        if (!handles.TryPlanAllocations([prefixWords, suffixWords, IdentityWords], out var starts))
            return TernaryVmTrap.MemoryLimitExceeded;

        var prefix = PrimitiveCopySpan(source, 0, remaining);
        int prefixLength = remaining;
        int prefixCapacity = source.Capacity;
        var coldPages = new HashSet<int>();
        bool Fits(int address)
        {
            if (memory.Lookup(address).State == ExpandedVmPageState.Resident) return true;
            coldPages.Add(address / Width);
            return coldPages.Count <= FreeFrames;
        }

        bool FitsBacking(int start, int length, int capacity, long signedTag)
        {
            return Fits(start) &&
                (length == 0 || Fits(start + 1)) &&
                (capacity == 0 || Fits(start + 2)) &&
                Fits(start + 3) &&
                signedTag != 0;
        }

        if (!FitsBacking(starts[0], prefixLength, prefixCapacity, source.Tag) ||
            !FitsBacking(starts[1], suffixLength, suffixLength, expectedTag) ||
            !Fits(starts[2]) || !Fits(starts[2] + 1))
            return TernaryVmTrap.MemoryLimitExceeded;

        foreach (var (index, value) in PrimitiveNonzeroCopySlots(prefix))
        {
            if (index < 0 || index >= checked(prefixLength * width)) return TernaryVmTrap.InvalidEncoding;
            if (ValidateUnmanagedStorageWord(expectedTag, value) is { } invalid) return invalid;
            if (!Fits(starts[0] + PrimitiveBackingHeaderWords + index))
                return TernaryVmTrap.MemoryLimitExceeded;
        }
        foreach (var (index, value) in PrimitiveNonzeroCopySlots(suffix))
        {
            if (index < 0 || index >= checked(suffixLength * width)) return TernaryVmTrap.InvalidEncoding;
            if (ValidateUnmanagedStorageWord(expectedTag, value) is { } invalid) return invalid;
            if (!Fits(starts[1] + PrimitiveBackingHeaderWords + index))
                return TernaryVmTrap.MemoryLimitExceeded;
        }

        var replacement = AllocatePrimitiveBacking(starts[0], prefixLength, prefixCapacity, source.Tag);
        var suffixBacking = AllocatePrimitiveBacking(starts[1], suffixLength, suffixLength, expectedTag);
        foreach (var (index, value) in PrimitiveNonzeroCopySlots(prefix))
            Write(replacement, PrimitiveBackingHeaderWords + index, value);
        foreach (var (index, value) in PrimitiveNonzeroCopySlots(suffix))
            Write(suffixBacking, PrimitiveBackingHeaderWords + index, value);

        result = PublishIdentity(starts[2], suffixBacking);
        PublishDetachedBacking(identity, source.Handle, replacement, drop.Word!);
        return null;
    }

    internal TernaryVmTrap? SlicePrimitiveArrayIdentity(TritNumber reference, long start, long count, long expectedTag, out TritNumber result) =>
        SliceUnmanagedArrayIdentity(reference, start, count, expectedTag, false, out result);

    internal TernaryVmTrap? SliceComplexArrayIdentity(TritNumber reference, long start, long count, long expectedTag, out TritNumber result) =>
        SliceUnmanagedArrayIdentity(reference, start, count, expectedTag, true, out result);

    private TernaryVmTrap? SliceUnmanagedArrayIdentity(TritNumber reference, long start, long count,
        long expectedTag, bool complex, out TritNumber result)
    {
        result = Zero;
        if (DescribeUnmanagedIdentity(reference, expectedTag, complex, out _, out var source) is { } fault)
            return fault;
        if (start < 0 || count < 0 || start > source.Length || count > source.Length - start)
            return TernaryVmTrap.IndexOutOfBounds;
        int length = (int)count;
        var span = PrimitiveCopySpan(source, (int)start, length);
        return CopyPrimitiveArrayIdentitySpans(expectedTag, length, span, default, out result);
    }

    internal TernaryVmTrap? ConcatPrimitiveArrayIdentities(TritNumber left, TritNumber right, long expectedTag, out TritNumber result) =>
        ConcatUnmanagedArrayIdentities(left, right, expectedTag, false, out result);

    internal TernaryVmTrap? ConcatComplexArrayIdentities(TritNumber left, TritNumber right, long expectedTag, out TritNumber result) =>
        ConcatUnmanagedArrayIdentities(left, right, expectedTag, true, out result);

    private TernaryVmTrap? ConcatUnmanagedArrayIdentities(TritNumber left, TritNumber right, long expectedTag,
        bool complex, out TritNumber result)
    {
        result = Zero;
        if (DescribeUnmanagedIdentity(left, expectedTag, complex, out _, out var first) is { } leftFault)
            return leftFault;
        if (DescribeUnmanagedIdentity(right, expectedTag, complex, out _, out var second) is { } rightFault)
            return rightFault;
        long total = (long)first.Length + second.Length;
        if (total > MaximumIdentityCapacity(expectedTag)) return TernaryVmTrap.MemoryLimitExceeded;

        var firstSpan = PrimitiveCopySpan(first, 0, first.Length);
        var secondSpan = PrimitiveCopySpan(second, 0, second.Length, first.Length);
        return CopyPrimitiveArrayIdentitySpans(expectedTag, (int)total, firstSpan, secondSpan, out result);
    }
}
