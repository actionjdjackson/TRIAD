using Triad.Architecture;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements capacity and length mutations for primitive and complex identities with
/// copy-on-write backing isolation.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    private const int MaximumPrimitiveIdentityCapacity =
        ExpandedVmMemoryProfile.LogicalWords - PrimitiveBackingHeaderWords - IdentityWords;

    /// <summary>
    /// Project the nonzero words of an element prefix, respecting the backing's element
    /// stride.
    /// </summary>
    /// <param name="a">Validated primitive or complex backing descriptor.</param>
    /// <param name="length">Number of leading logical elements to project.</param>
    /// <returns>Deferred nonzero payload words with destination-relative word indices.</returns>
    private IEnumerable<(int Index, TritNumber Value)> PrimitivePrefix(PrimitiveBacking a, int length) =>
        PrimitiveNonzeroSpan(handles.Resolve(a.Handle, 0) + PrimitiveBackingHeaderWords, checked(length * a.ElementWords), 0);

    // Preflight the final sparse image before any physical write. Only a
    // shared backing consumes a new handle. Exclusive growth relocates the
    // old handle and preserves its generation and the identity link.
    /// <summary>
    /// Preflight a complete sparse backing image; relocate exclusive growth without changing
    /// its handle, or detach a shared backing to a new handle.
    /// </summary>
    /// <param name="identity">Live array identity being mutated.</param>
    /// <param name="a">Validated old backing descriptor.</param>
    /// <param name="length">Final logical element count.</param>
    /// <param name="capacity">Final capacity in elements.</param>
    /// <param name="slots">Repeatable sequence of nonzero protected words indexed by result payload word offset.</param>
    /// <returns>Null when replacement commits, or count, encoding, or resource trap during preflight.</returns>
    /// <exception cref="InvalidOperationException">Exclusive replacement is requested without growth, or the ownership transition contradicts the shared-backing precondition.</exception>
    private TernaryVmTrap? ReplacePrimitiveBacking(ExpandedVmHandle identity, PrimitiveBacking a,
        int length, int capacity, IEnumerable<(int Index, TritNumber Value)> slots)
    {
        int words = checked(PrimitiveBackingHeaderWords + capacity * a.ElementWords);
        var tag = Math.Abs(a.Tag);
        // Validate all projected words and count cold pages for a replacement backing before
        // any physical write.
        TernaryVmTrap? Preflight(int start)
        {
            var cold = new HashSet<int>();
            // Count a distinct cold page at most once and reject an over-budget projection.
            bool Fits(int address) => memory.Lookup(address).State == ExpandedVmPageState.Resident ||
                !cold.Add(address / Width) || cold.Count <= FreeFrames;
            if (!Fits(start) || (length != 0 && !Fits(start + 1)) ||
                (capacity != 0 && !Fits(start + 2)) || !Fits(start + 3))
                return TernaryVmTrap.MemoryLimitExceeded;
            foreach (var (index, value) in slots)
            {
                if (index < 0 || index >= checked(length * a.ElementWords)) return TernaryVmTrap.InvalidEncoding;
                if (ValidateUnmanagedStorageWord(tag, value) is { } bad) return bad;
                if (!Fits(start + PrimitiveBackingHeaderWords + index))
                    return TernaryVmTrap.MemoryLimitExceeded;
            }
            return null;
        }

        if (IsExclusiveIdentityBacking(a.Handle))
        {
            if (capacity <= a.Capacity)
                throw new InvalidOperationException("Exclusive replacement requires growth.");
            TernaryVmTrap? fault = null;
            int source = handles.Resolve(a.Handle, 0);
            if (!handles.TryRelocateForGrowth(a.Handle, words, plan =>
            {
                fault = Preflight(plan.Destination);
                if (fault is not null) return false;
                // No source frame may be borrowed during staging. The
                // projection includes the new pushed value, if any.
                AttachRange(plan.Destination, words);
                int before = memory.ResidentPages;
                memory.Write(plan.Destination, ExpandedVmOwnershipWord.Initial);
                if (length != 0) memory.Write(plan.Destination + 1, FromInt64(length));
                if (capacity != 0) memory.Write(plan.Destination + 2, FromInt64(capacity));
                memory.Write(plan.Destination + 3, FromInt64(a.Tag));
                foreach (var (index, value) in slots)
                    memory.Write(plan.Destination + PrimitiveBackingHeaderWords + index, value);
                ResidentPages += memory.ResidentPages - before;
                return true;
            }))
                return fault ?? TernaryVmTrap.MemoryLimitExceeded;
            sizes[a.Handle] = words;
            DetachRange(source, a.ExtentWords);
            return null;
        }

        if (ExpandedVmOwnershipWord.Plan(Read(a.Handle, 0), -1, out var drop) is { } countFault)
            return countFault;
        if (drop.Action != ExpandedVmOwnershipAction.Write)
            throw new InvalidOperationException("Cannot detach exclusive primitive storage.");
        if (!handles.TryPeekAllocation(words, out int start)) return TernaryVmTrap.MemoryLimitExceeded;
        if (Preflight(start) is { } bad) return bad;
        var replacement = AllocatePrimitiveBacking(start, length, capacity, a.Tag);
        foreach (var (index, value) in slots)
        {
            Write(replacement, PrimitiveBackingHeaderWords + index, value);
            if (SnapshotWork is { } work) work.ConstructedSlots++;
        }
        PublishDetachedBacking(identity, a.Handle, replacement, drop.Word!);
        return null;
    }

    /// <summary>
    /// Ensure a primitive array has the requested minimum capacity without changing its
    /// logical length.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="minimum">Minimum capacity in elements.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <returns>Null when capacity is sufficient or growth succeeds, otherwise a validation, bounds or memory trap.</returns>
    internal TernaryVmTrap? ReservePrimitiveArrayIdentity(TritNumber reference, long minimum, long expectedTag) =>
        ReserveUnmanagedArrayIdentity(reference, minimum, expectedTag, complex: false);

    /// <summary>
    /// Ensure a complex array has the requested minimum element capacity.
    /// </summary>
    /// <param name="reference">Packed complex identity.</param>
    /// <param name="minimum">Minimum capacity in complex elements.</param>
    /// <param name="expectedTag">Expected positive complex tag.</param>
    /// <returns>Null when capacity is sufficient or growth succeeds, otherwise a validation, bounds or memory trap.</returns>
    internal TernaryVmTrap? ReserveComplexArrayIdentity(TritNumber reference, long minimum, long expectedTag) =>
        ReserveUnmanagedArrayIdentity(reference, minimum, expectedTag, complex: true);

    /// <summary>
    /// Validate the minimum, reject growth of fixed-capacity storage and replace the backing
    /// only when necessary.
    /// </summary>
    /// <param name="reference">Packed array identity.</param>
    /// <param name="minimum">Nonnegative minimum capacity in elements.</param>
    /// <param name="expectedTag">Expected positive element tag.</param>
    /// <param name="complex">Whether to require complex rather than primitive backing.</param>
    /// <returns>Null on success, including no-op, otherwise the validation, size, fixed-capacity or resource trap.</returns>
    private TernaryVmTrap? ReserveUnmanagedArrayIdentity(TritNumber reference, long minimum, long expectedTag, bool complex)
    {
        if (DescribeUnmanagedIdentity(reference, expectedTag, complex, out var identity, out var a) is { } fault) return fault;
        if (minimum < 0) return TernaryVmTrap.InvalidAllocationSize;
        if (minimum <= a.Capacity) return null;
        if (a.Tag < 0) return TernaryVmTrap.IndexOutOfBounds;
        if (minimum > MaximumIdentityCapacity(expectedTag)) return TernaryVmTrap.MemoryLimitExceeded;
        return ReplacePrimitiveBacking(identity, a, a.Length, (int)minimum, PrimitivePrefix(a, a.Length));
    }

    /// <summary>
    /// Append a primitive value only when spare capacity exists.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <param name="value">Incoming scalar register word.</param>
    /// <returns>Null on success or validation, encoding, full-capacity or resource trap.</returns>
    internal TernaryVmTrap? AppendPrimitiveArrayIdentity(TritNumber reference, long expectedTag, TritNumber value) =>
        PushPrimitiveArrayIdentityCore(reference, expectedTag, value, grow: false);

    // Exact-minimum growth checkpoint. Adaptive candidate selection is a
    // separate layer; the current string push policy is not changed.
    /// <summary>
    /// Append a primitive scalar, growing to exactly the required element count if allowed and
    /// needed.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <param name="value">Incoming scalar register word.</param>
    /// <returns>Null on success or validation, encoding, capacity or resource trap.</returns>
    internal TernaryVmTrap? PushPrimitiveArrayIdentity(TritNumber reference, long expectedTag, TritNumber value) =>
        PushPrimitiveArrayIdentityCore(reference, expectedTag, value, grow: true);

    /// <summary>
    /// Append a primitive value, trying permitted adaptive growth candidates when the buffer
    /// is full.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <param name="value">Incoming scalar register word.</param>
    /// <returns>Null on success or the validation, encoding, capacity or resource trap; only resource rejections are retried.</returns>
    internal TernaryVmTrap? PushAdaptivePrimitiveArrayIdentity(TritNumber reference, long expectedTag, TritNumber value)
    {
        if (DescribePrimitiveIdentity(reference, expectedTag, out var identity, out var a) is { } fault)
            return fault;
        if (a.Length < a.Capacity || a.Tag < 0)
            return PushPrimitiveArrayIdentityCore(reference, expectedTag, value, grow: true);
        if (EncodePrimitiveScalar(expectedTag, value, out var storage) is { } invalid) return invalid;
        int length = a.Length + 1;
        if (length > MaximumPrimitiveIdentityCapacity) return TernaryVmTrap.MemoryLimitExceeded;

        IEnumerable<(int Index, TritNumber Value)> slots = PrimitivePrefix(a, a.Length);
        if (!Zero.Equals(storage)) slots = slots.Append((a.Length, storage));
        int previous = -1;
        foreach (var candidate in AdaptiveArrayGrowth.Candidates(a.Capacity))
        {
            int capacity = Math.Min(candidate.Capacity, MaximumPrimitiveIdentityCapacity);
            if (capacity <= a.Capacity || capacity == previous) continue;
            previous = capacity;
            var replacementFault = ReplacePrimitiveBacking(identity, a, length, capacity, slots);
            if (replacementFault != TernaryVmTrap.MemoryLimitExceeded) return replacementFault;
        }
        return TernaryVmTrap.MemoryLimitExceeded;
    }

    /// <summary>
    /// Encode the scalar and append in place if exclusive and within capacity, otherwise
    /// preflight a replacement.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <param name="value">Incoming scalar register word.</param>
    /// <param name="grow">Whether full growable arrays may increase capacity.</param>
    /// <returns>Null after payload and length commit, otherwise the validation, encoding, capacity or resource trap.</returns>
    private TernaryVmTrap? PushPrimitiveArrayIdentityCore(TritNumber reference, long expectedTag, TritNumber value, bool grow)
    {
        if (DescribePrimitiveIdentity(reference, expectedTag, out var identity, out var a) is { } fault) return fault;
        if (a.Length == a.Capacity && (!grow || a.Tag < 0)) return TernaryVmTrap.IndexOutOfBounds;
        if (EncodePrimitiveScalar(expectedTag, value, out var storage) is { } invalid) return invalid;
        int length = a.Length + 1;
        if (length > MaximumPrimitiveIdentityCapacity) return TernaryVmTrap.MemoryLimitExceeded;
        if (a.Length < a.Capacity && IsExclusiveIdentityBacking(a.Handle))
        {
            int offset = PrimitiveBackingHeaderWords + a.Length;
            int payload = handles.Resolve(a.Handle, offset);
            int lengthAddress = handles.Resolve(a.Handle, 1);
            // As in explicit scalar stores, even a zero push writes its
            // destination. Preflight both pages before publishing length.
            bool payloadCold = memory.Lookup(payload).State != ExpandedVmPageState.Resident;
            bool lengthCold = memory.Lookup(lengthAddress).State != ExpandedVmPageState.Resident;
            int needed = (payloadCold ? 1 : 0) +
                (lengthCold && (!payloadCold || payload / Width != lengthAddress / Width) ? 1 : 0);
            if (needed > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;
            Write(a.Handle, offset, storage);
            Write(a.Handle, 1, FromInt64(length));
            return null;
        }
        var slots = PrimitivePrefix(a, a.Length);
        if (!Zero.Equals(storage)) slots = slots.Append((a.Length, storage));
        return ReplacePrimitiveBacking(identity, a, length, Math.Max(length, a.Capacity), slots);
    }

    /// <summary>
    /// Read and remove the last primitive scalar with snapshot-aware mutation.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <param name="result">Receives removed scalar register word, initially zero.</param>
    /// <returns>Null on success or validation, empty-array, decoding or detachment trap.</returns>
    internal TernaryVmTrap? PopPrimitiveArrayIdentity(TritNumber reference, long expectedTag, out TritNumber result)
    {
        result = Zero;
        if (DescribePrimitiveIdentity(reference, expectedTag, out var identity, out var a) is { } fault) return fault;
        if (a.Length == 0) return TernaryVmTrap.IndexOutOfBounds;
        int length = a.Length - 1, offset = PrimitiveBackingHeaderWords + length;
        var stored = Read(a.Handle, offset);
        if (DecodePrimitiveScalar(expectedTag, stored, out var scalar) is { } invalid) return invalid;
        if (IsExclusiveIdentityBacking(a.Handle))
        {
            if (!Zero.Equals(stored)) Write(a.Handle, offset, Zero);
            Write(a.Handle, 1, FromInt64(length));
        }
        else if (ReplacePrimitiveBacking(identity, a, length, a.Capacity, PrimitivePrefix(a, length)) is { } failure)
            return failure;
        result = scalar;
        return null;
    }

    /// <summary>
    /// Set the primitive array's logical length to zero while preserving capacity.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <returns>Null on success or validation/detachment resource trap.</returns>
    internal TernaryVmTrap? ClearPrimitiveArrayIdentity(TritNumber reference, long expectedTag) =>
        ClearUnmanagedArrayIdentity(reference, expectedTag, complex: false);

    /// <summary>
    /// Set the complex array's logical length to zero while preserving capacity.
    /// </summary>
    /// <param name="reference">Packed complex identity.</param>
    /// <param name="expectedTag">Expected positive complex tag.</param>
    /// <returns>Null on success or validation/detachment resource trap.</returns>
    internal TernaryVmTrap? ClearComplexArrayIdentity(TritNumber reference, long expectedTag) =>
        ClearUnmanagedArrayIdentity(reference, expectedTag, complex: true);

    /// <summary>
    /// Clear exclusive storage or detach shared storage without changing the identity's
    /// capacity policy.
    /// </summary>
    /// <param name="reference">Packed array identity.</param>
    /// <param name="expectedTag">Expected positive element tag.</param>
    /// <param name="complex">True for complex, false for primitive.</param>
    /// <returns>Null when empty or successfully cleared, otherwise validation or replacement resource trap.</returns>
    private TernaryVmTrap? ClearUnmanagedArrayIdentity(TritNumber reference, long expectedTag, bool complex)
    {
        if (DescribeUnmanagedIdentity(reference, expectedTag, complex, out var identity, out var a) is { } fault) return fault;
        if (a.Length == 0) return null;
        if (!IsExclusiveIdentityBacking(a.Handle))
            return ReplacePrimitiveBacking(identity, a, 0, a.Capacity, []);
        foreach (var (index, _) in PrimitivePrefix(a, a.Length))
            Write(a.Handle, PrimitiveBackingHeaderWords + index, Zero);
        Write(a.Handle, 1, Zero);
        return null;
    }

    /// <summary>
    /// Reduce a primitive array's backing capacity to its logical length when permitted.
    /// </summary>
    /// <param name="reference">Packed primitive identity.</param>
    /// <param name="expectedTag">Expected positive primitive tag.</param>
    /// <returns>Null on success or validation, fixed-capacity or replacement trap.</returns>
    internal TernaryVmTrap? ShrinkPrimitiveArrayIdentity(TritNumber reference, long expectedTag) =>
        ShrinkUnmanagedArrayIdentity(reference, expectedTag, complex: false);

    /// <summary>
    /// Reduce a complex array's backing capacity to its logical length when permitted.
    /// </summary>
    /// <param name="reference">Packed complex identity.</param>
    /// <param name="expectedTag">Expected positive complex tag.</param>
    /// <returns>Null on success or validation, fixed-capacity or replacement trap.</returns>
    internal TernaryVmTrap? ShrinkComplexArrayIdentity(TritNumber reference, long expectedTag) =>
        ShrinkUnmanagedArrayIdentity(reference, expectedTag, complex: true);

    /// <summary>
    /// Validate the shrink request and preserve the live prefix while reducing the backing
    /// extent.
    /// </summary>
    /// <param name="reference">Packed identity being shrunk.</param>
    /// <param name="expectedTag">Expected positive element tag.</param>
    /// <param name="complex">True for complex, false for primitive.</param>
    /// <returns>Null on success, including already exact capacity; otherwise validation, fixed-capacity or detachment trap.</returns>
    private TernaryVmTrap? ShrinkUnmanagedArrayIdentity(TritNumber reference, long expectedTag, bool complex)
    {
        if (DescribeUnmanagedIdentity(reference, expectedTag, complex, out var identity, out var a) is { } fault) return fault;
        if (a.Length == a.Capacity) return null;
        if (a.Tag < 0) return TernaryVmTrap.IndexOutOfBounds;
        if (!IsExclusiveIdentityBacking(a.Handle))
            return ReplacePrimitiveBacking(identity, a, a.Length, a.Length, PrimitivePrefix(a, a.Length));
        ShrinkIdentityBacking(a.Handle, checked(PrimitiveBackingHeaderWords + a.Length * a.ElementWords), a.ElementWords);
        return null;
    }
}
