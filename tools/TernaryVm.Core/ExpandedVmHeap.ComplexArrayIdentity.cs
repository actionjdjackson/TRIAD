using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Implements identity-based arrays of complex values, whose real and imaginary components
/// occupy paired words.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // CX6D enables these APIs only for the v6 identity-gated guest profile;
    // legacy scalar entry points reject complex backings.
    internal TernaryVmTrap? CreateComplexArrayIdentity(long length, long capacity, long tag,
        bool fixedCapacity, out TritNumber result)
    {
        result = Zero;
        if (!enableComplexArrayIdentities) return TernaryVmTrap.InvalidSystemCall;
        if (!ProtectedComplexElementCodec.IsAbsoluteTag(tag)) return TernaryVmTrap.BufferTypeMismatch;
        return CreateUnmanagedArrayIdentity(length, capacity, tag, fixedCapacity, out result);
    }

    /// <summary>
    /// Resolve an identity and validate the requested complex element tag and backing
    /// descriptor.
    /// </summary>
    private TernaryVmTrap? DescribeComplexIdentity(TritNumber reference, long expectedTag,
        out ExpandedVmHandle identity, out PrimitiveBacking backing)
    {
        identity = default;
        backing = default;
        if (!enableComplexArrayIdentities) return TernaryVmTrap.InvalidSystemCall;
        return DescribePrimitiveIdentity(reference, expectedTag, out identity, out backing, complex: true);
    }

    /// <summary>
    /// Return the logical element count and capacity of the validated complex array.
    /// </summary>
    internal TernaryVmTrap? ComplexArrayIdentitySize(TritNumber reference, long expectedTag,
        out int length, out int capacity)
    {
        length = capacity = 0;
        if (DescribeComplexIdentity(reference, expectedTag, out _, out var a) is { } fault) return fault;
        length = a.Length;
        capacity = a.Capacity;
        return null;
    }

    /// <summary>
    /// Bounds-check an index and decode both protected components to scalar register values.
    /// </summary>
    internal TernaryVmTrap? LoadComplexArrayIdentity(TritNumber reference, long index, long expectedTag,
        out TritNumber real, out TritNumber imaginary)
    {
        real = imaginary = Zero;
        if (DescribeComplexIdentity(reference, expectedTag, out _, out var a) is { } fault) return fault;
        if (index < 0 || index >= a.Length) return TernaryVmTrap.IndexOutOfBounds;
        int offset = checked(PrimitiveBackingHeaderWords + (int)index * a.ElementWords);
        try
        {
            // The tuple is evaluated in full before either output is assigned.
            var pair = ProtectedComplexElementCodec.ForSignedTag(expectedTag)
                .DecodeScalarWordsFromStorage(Read(a.Handle, offset), Read(a.Handle, offset + 1));
            (real, imaginary) = pair;
        }
        catch (TernaryVmDecodeException exception) { return exception.Trap; }
        return null;
    }

    /// <summary>
    /// Create a new identity sharing the validated complex backing until mutation requires
    /// detachment.
    /// </summary>
    internal TernaryVmTrap? SnapshotComplexArrayIdentity(TritNumber reference, long expectedTag, out TritNumber result)
    {
        result = Zero;
        if (DescribeComplexIdentity(reference, expectedTag, out _, out var a) is { } fault) return fault;
        return SnapshotIdentityBacking(a.Handle, out result);
    }

    /// <summary>
    /// Encode both components, preflight the required storage and update the element without
    /// modifying other snapshots.
    /// </summary>
    internal TernaryVmTrap? StoreComplexArrayIdentity(TritNumber reference, long index, long expectedTag,
        TritNumber real, TritNumber imaginary)
    {
        if (DescribeComplexIdentity(reference, expectedTag, out var identity, out var a) is { } fault) return fault;
        if (index < 0 || index >= a.Length) return TernaryVmTrap.IndexOutOfBounds;
        (TritNumber Real, TritNumber Imaginary) pair;
        try
        {
            pair = ProtectedComplexElementCodec.ForSignedTag(expectedTag)
                .EncodeStorageWordsFromScalars(real, imaginary);
        }
        catch (TernaryVmDecodeException exception) { return exception.Trap; }

        int i = checked((int)index * a.ElementWords);
        if (IsExclusiveIdentityBacking(a.Handle))
        {
            // Explicit zero writes materialize pages (as for scalar stores).
            // The second component may reside on another page. In this
            // single-threaded heap preflight the union before either write.
            int offset = PrimitiveBackingHeaderWords + i;
            int first = handles.Resolve(a.Handle, offset);
            int second = handles.Resolve(a.Handle, offset + 1);
            int needed = memory.Lookup(first).State == ExpandedVmPageState.Resident ? 0 : 1;
            if (first / Width != second / Width &&
                memory.Lookup(second).State != ExpandedVmPageState.Resident) needed++;
            if (needed > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;
            Write(a.Handle, offset, pair.Real);
            Write(a.Handle, offset + 1, pair.Imaginary);
            return null;
        }

        // Same-value shared stores detach. Scan sparse word prefixes and
        // suffixes, skipping both old components of the edited element.
        int payloadStart = handles.Resolve(a.Handle, 0) + PrimitiveBackingHeaderWords;
        // Project the sparse backing contents with the replacement pair substituted at the
        // target element.
        IEnumerable<(int Index, TritNumber Value)> Edited()
        {
            foreach (var slot in PrimitiveNonzeroSpan(payloadStart, i, 0)) yield return slot;
            if (!Zero.Equals(pair.Real)) yield return (i, pair.Real);
            if (!Zero.Equals(pair.Imaginary)) yield return (i + 1, pair.Imaginary);
            int after = i + a.ElementWords;
            foreach (var slot in PrimitiveNonzeroSpan(payloadStart + after,
                checked(a.Length * a.ElementWords - after), after)) yield return slot;
        }
        return ReplacePrimitiveBacking(identity, a, a.Length, a.Capacity, Edited());
    }
}
