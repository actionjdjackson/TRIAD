using Triad.Architecture;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

public sealed partial class ExpandedVmHeap
{
    private readonly record struct PrimitiveArrayCopySpan(int Start, int Length, int ResultOffset);

    private PrimitiveArrayCopySpan PrimitiveCopySpan(PrimitiveBacking array, int start, int length, int resultOffset = 0)
    {
        int address = length == 0 ? 0 : handles.Resolve(array.Handle, PrimitiveBackingHeaderWords + start);
        return new(address, length, resultOffset);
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
        if (length < 0 || length > MaximumPrimitiveIdentityCapacity)
            return TernaryVmTrap.MemoryLimitExceeded;
        int resultCapacity = capacity ?? length;
        long resultTag = signedTag ?? tag;
        if (resultCapacity < length || resultCapacity > MaximumPrimitiveIdentityCapacity ||
            !IsSignedPrimitiveTag(resultTag))
            return TernaryVmTrap.InvalidAllocationSize;
        int backingWords = PrimitiveBackingHeaderWords + resultCapacity;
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
            if (index < 0 || index >= length) return TernaryVmTrap.InvalidEncoding;
            if (ValidatePrimitiveWord(Math.Abs(resultTag), value) is { } invalid) return invalid;
            if (!Fits(backingStart + PrimitiveBackingHeaderWords + index))
                return TernaryVmTrap.MemoryLimitExceeded;
        }

        var storage = AllocatePrimitiveBacking(backingStart, length, resultCapacity, resultTag);
        foreach (var (index, value) in PrimitiveNonzeroCopySlots(first, second))
            Write(storage, PrimitiveBackingHeaderWords + index, value);
        result = PublishIdentity(starts[1], storage);
        return null;
    }

    internal TernaryVmTrap? CopyPrimitiveArrayIdentity(TritNumber reference, long expectedTag,
        out TritNumber result)
    {
        result = Zero;
        if (DescribePrimitiveIdentity(reference, expectedTag, out _, out var source) is { } fault)
            return fault;
        var span = PrimitiveCopySpan(source, 0, source.Length);
        var copyFault = CopyPrimitiveArrayIdentitySpans(expectedTag, source.Length, span, default,
            out result, source.Capacity, source.Tag);
        if (copyFault is null && SnapshotWork is { } work) work.EagerCopies++;
        return copyFault;
    }

    private static IEnumerable<int> PrimitiveBulkGrowthCandidates(int capacity, int required, long policy)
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
            yield return (int)Math.Min(MaximumPrimitiveIdentityCapacity, Math.Max(required, geometric));
            yield break;
        }

        var seen = new HashSet<int>();
        foreach (var (candidate, _) in AdaptiveArrayGrowth.Candidates(capacity))
        {
            int next = Math.Min(MaximumPrimitiveIdentityCapacity, Math.Max(required, candidate));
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

    internal TernaryVmTrap? PushManyPrimitiveArrayIdentity(TritNumber reference, TritNumber source,
        long expectedTag, long policy)
    {
        if (policy is < -1 or > 3) return TernaryVmTrap.InvalidSystemCall;
        if (DescribePrimitiveIdentity(reference, expectedTag, out var identity, out var destination) is { } fault)
            return fault;
        if (DescribePrimitiveIdentity(source, expectedTag, out _, out var incoming) is { } bad)
            return bad;
        if (incoming.Length == 0) return null;

        long requiredLong = (long)destination.Length + incoming.Length;
        if (requiredLong > MaximumPrimitiveIdentityCapacity)
            return TernaryVmTrap.MemoryLimitExceeded;
        int required = (int)requiredLong;
        if (required > destination.Capacity && (destination.Tag < 0 || policy == 0))
            return TernaryVmTrap.IndexOutOfBounds;

        int overwrittenSpare = Math.Min(incoming.Length, destination.Capacity - destination.Length);
        if (overwrittenSpare != 0)
        {
            int spareStart = handles.Resolve(destination.Handle, PrimitiveBackingHeaderWords + destination.Length);
            if (PrimitiveNonzeroSpan(spareStart, overwrittenSpare, 0).Any())
                return TernaryVmTrap.InvalidEncoding;
        }

        if (required <= destination.Capacity && IsExclusiveIdentityBacking(destination.Handle))
        {
            int incomingStart = handles.Resolve(incoming.Handle, PrimitiveBackingHeaderWords);
            foreach (var (_, value) in PrimitiveNonzeroSpan(incomingStart, incoming.Length, 0))
                if (ValidatePrimitiveWord(expectedTag, value) is { } invalid) return invalid;

            int appendStart = handles.Resolve(destination.Handle,
                PrimitiveBackingHeaderWords + destination.Length);
            int lengthAddress = handles.Resolve(destination.Handle, 1);
            var coldPages = new HashSet<int>();
            for (int i = 0; i < incoming.Length; i++)
            {
                int address = appendStart + i;
                if (memory.Lookup(address).State != ExpandedVmPageState.Resident)
                    coldPages.Add(address / Width);
            }
            if (memory.Lookup(lengthAddress).State != ExpandedVmPageState.Resident)
                coldPages.Add(lengthAddress / Width);
            if (coldPages.Count > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;

            for (int i = 0; i < incoming.Length; i++)
                Write(destination.Handle, PrimitiveBackingHeaderWords + destination.Length + i,
                    Read(incoming.Handle, PrimitiveBackingHeaderWords + i));
            Write(destination.Handle, 1, FromInt64(required));
            return null;
        }

        var slots = PrimitiveAppendProjection(destination, incoming);
        if (required <= destination.Capacity)
            return ReplacePrimitiveBacking(identity, destination, required, destination.Capacity, slots);

        foreach (int capacity in PrimitiveBulkGrowthCandidates(destination.Capacity, required, policy))
        {
            var replacement = ReplacePrimitiveBacking(identity, destination, required, capacity, slots);
            if (replacement is null || replacement != TernaryVmTrap.MemoryLimitExceeded)
                return replacement;
        }
        return TernaryVmTrap.MemoryLimitExceeded;
    }

    internal TernaryVmTrap? PopManyPrimitiveArrayIdentity(TritNumber reference, long count,
        long expectedTag, out TritNumber result)
    {
        result = Zero;
        if (DescribePrimitiveIdentity(reference, expectedTag, out var identity, out var source) is { } fault)
            return fault;
        if (count < 0 || count > source.Length) return TernaryVmTrap.IndexOutOfBounds;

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
                Write(source.Handle, PrimitiveBackingHeaderWords + remaining + index, Zero);
            Write(source.Handle, 1, FromInt64(remaining));
            return null;
        }

        if (ExpandedVmOwnershipWord.Plan(Read(source.Handle, 0), -1, out var drop) is { } countFault)
            return countFault;
        if (drop.Action != ExpandedVmOwnershipAction.Write)
            throw new InvalidOperationException("Shared primitive backing became exclusive.");

        int prefixWords = PrimitiveBackingHeaderWords + source.Capacity;
        int suffixWords = PrimitiveBackingHeaderWords + suffixLength;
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
            if (index < 0 || index >= prefixLength) return TernaryVmTrap.InvalidEncoding;
            if (ValidatePrimitiveWord(expectedTag, value) is { } invalid) return invalid;
            if (!Fits(starts[0] + PrimitiveBackingHeaderWords + index))
                return TernaryVmTrap.MemoryLimitExceeded;
        }
        foreach (var (index, value) in PrimitiveNonzeroCopySlots(suffix))
        {
            if (index < 0 || index >= suffixLength) return TernaryVmTrap.InvalidEncoding;
            if (ValidatePrimitiveWord(expectedTag, value) is { } invalid) return invalid;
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

    internal TernaryVmTrap? SlicePrimitiveArrayIdentity(TritNumber reference, long start, long count,
        long expectedTag, out TritNumber result)
    {
        result = Zero;
        if (DescribePrimitiveIdentity(reference, expectedTag, out _, out var source) is { } fault)
            return fault;
        if (start < 0 || count < 0 || start > source.Length || count > source.Length - start)
            return TernaryVmTrap.IndexOutOfBounds;
        int length = (int)count;
        var span = PrimitiveCopySpan(source, (int)start, length);
        return CopyPrimitiveArrayIdentitySpans(expectedTag, length, span, default, out result);
    }

    internal TernaryVmTrap? ConcatPrimitiveArrayIdentities(TritNumber left, TritNumber right,
        long expectedTag, out TritNumber result)
    {
        result = Zero;
        if (DescribePrimitiveIdentity(left, expectedTag, out _, out var first) is { } leftFault)
            return leftFault;
        if (DescribePrimitiveIdentity(right, expectedTag, out _, out var second) is { } rightFault)
            return rightFault;
        long total = (long)first.Length + second.Length;
        if (total > MaximumPrimitiveIdentityCapacity) return TernaryVmTrap.MemoryLimitExceeded;

        var firstSpan = PrimitiveCopySpan(first, 0, first.Length);
        var secondSpan = PrimitiveCopySpan(second, 0, second.Length, first.Length);
        return CopyPrimitiveArrayIdentitySpans(expectedTag, (int)total, firstSpan, secondSpan, out result);
    }
}
