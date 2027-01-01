using Triad.Architecture;
using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Handles length-changing operations on complex array identities using paired-word storage.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // The single-element methods retain the scalar policy distinctions:
    // append cannot grow, exact push grows to length, adaptive uses 3/2/1.5x.
    /// <summary>
    /// Append one paired value without growing the logical capacity; detach a shared backing
    /// when needed.
    /// </summary>
    /// <param name="reference">Packed identity to mutate.</param>
    /// <param name="expectedTag">Expected absolute complex tag.</param>
    /// <param name="real">Canonical real scalar word.</param>
    /// <param name="imaginary">Canonical imaginary scalar word.</param>
    /// <returns>Null on success or validation, encoding, capacity or resource trap.</returns>
    internal TernaryVmTrap? AppendComplexArrayIdentity(TritNumber reference, long expectedTag,
        TritNumber real, TritNumber imaginary) =>
        PushComplexArrayIdentityCore(reference, expectedTag, real, imaginary, grow: false, adaptive: false);

    /// <summary>
    /// Push a complex element with exact-minimum growth when necessary and permitted.
    /// </summary>
    /// <param name="reference">Packed identity to mutate.</param>
    /// <param name="expectedTag">Expected absolute complex tag.</param>
    /// <param name="real">Canonical real scalar word.</param>
    /// <param name="imaginary">Canonical imaginary scalar word.</param>
    /// <returns>Null on success or validation, encoding, capacity or resource trap.</returns>
    internal TernaryVmTrap? PushComplexArrayIdentity(TritNumber reference, long expectedTag,
        TritNumber real, TritNumber imaginary) =>
        PushComplexArrayIdentityCore(reference, expectedTag, real, imaginary, grow: true, adaptive: false);

    /// <summary>
    /// Push a complex element using the adaptive capacity policy when spare capacity is
    /// exhausted.
    /// </summary>
    /// <param name="reference">Packed identity to mutate.</param>
    /// <param name="expectedTag">Expected absolute complex tag.</param>
    /// <param name="real">Canonical real scalar word.</param>
    /// <param name="imaginary">Canonical imaginary scalar word.</param>
    /// <returns>Null on success or validation, encoding, capacity or resource trap.</returns>
    internal TernaryVmTrap? PushAdaptiveComplexArrayIdentity(TritNumber reference, long expectedTag,
        TritNumber real, TritNumber imaginary) =>
        PushComplexArrayIdentityCore(reference, expectedTag, real, imaginary, grow: true, adaptive: true);

    /// <summary>
    /// Validate and encode the pair, then append in place or replace the backing after
    /// capacity and frame checks.
    /// </summary>
    /// <param name="reference">Packed identity to mutate.</param>
    /// <param name="expectedTag">Expected absolute complex tag.</param>
    /// <param name="real">Canonical real scalar word.</param>
    /// <param name="imaginary">Canonical imaginary scalar word.</param>
    /// <param name="grow">Whether growth beyond current capacity is permitted by the operation.</param>
    /// <param name="adaptive">Whether to try adaptive candidate capacities rather than exact minimum growth.</param>
    /// <returns>Null after both components and length are committed, otherwise the preflight trap.</returns>
    private TernaryVmTrap? PushComplexArrayIdentityCore(TritNumber reference, long expectedTag,
        TritNumber real, TritNumber imaginary, bool grow, bool adaptive)
    {
        if (DescribeComplexIdentity(reference, expectedTag, out var identity, out var a) is { } fault)
            return fault;
        if (a.Length == a.Capacity && (!grow || a.Tag < 0)) return TernaryVmTrap.IndexOutOfBounds;

        (TritNumber Real, TritNumber Imaginary) pair;
        try
        {
            pair = ProtectedComplexElementCodec.ForSignedTag(expectedTag)
                .EncodeStorageWordsFromScalars(real, imaginary);
        }
        catch (TernaryVmDecodeException exception) { return exception.Trap; }
        int length = a.Length + 1;
        int maximum = MaximumIdentityCapacity(expectedTag);
        if (length > maximum) return TernaryVmTrap.MemoryLimitExceeded;
        int index = checked(a.Length * a.ElementWords);

        if (a.Length < a.Capacity && IsExclusiveIdentityBacking(a.Handle))
        {
            // Explicit zero components materialize pages. Include the
            // length metadata in the same preflight as both payload words.
            int offset = checked(PrimitiveBackingHeaderWords + index);
            int first = handles.Resolve(a.Handle, offset);
            int second = handles.Resolve(a.Handle, offset + 1);
            int lengthAddress = handles.Resolve(a.Handle, 1);
            var cold = new HashSet<int>();
            foreach (int address in new[] { first, second, lengthAddress })
                if (memory.Lookup(address).State != ExpandedVmPageState.Resident)
                    cold.Add(address / Width);
            if (cold.Count > FreeFrames) return TernaryVmTrap.MemoryLimitExceeded;
            Write(a.Handle, offset, pair.Real);
            Write(a.Handle, offset + 1, pair.Imaginary);
            Write(a.Handle, 1, FromInt64(length));
            return null;
        }

        // A shared or growing backing is a final sparse word projection.
        // Both valid components must fit before publishing the new link.
        IEnumerable<(int Index, TritNumber Value)> slots = PrimitivePrefix(a, a.Length);
        if (!Zero.Equals(pair.Real)) slots = slots.Append((index, pair.Real));
        if (!Zero.Equals(pair.Imaginary)) slots = slots.Append((index + 1, pair.Imaginary));
        if (length <= a.Capacity || !adaptive)
            return ReplacePrimitiveBacking(identity, a, length, Math.Max(length, a.Capacity), slots);

        int previous = -1;
        foreach (var candidate in AdaptiveArrayGrowth.Candidates(a.Capacity))
        {
            int capacity = Math.Min(candidate.Capacity, maximum);
            if (capacity <= a.Capacity || capacity == previous) continue;
            previous = capacity;
            var failure = ReplacePrimitiveBacking(identity, a, length, capacity, slots);
            if (failure != TernaryVmTrap.MemoryLimitExceeded) return failure;
        }
        return TernaryVmTrap.MemoryLimitExceeded;
    }

    /// <summary>
    /// Decode and remove the last pair, retaining snapshot isolation and returning both
    /// component values.
    /// </summary>
    /// <param name="reference">Packed identity to mutate.</param>
    /// <param name="expectedTag">Expected absolute complex tag.</param>
    /// <param name="real">Receives decoded real scalar word on success, initially zero.</param>
    /// <param name="imaginary">Receives decoded imaginary scalar word on success, initially zero.</param>
    /// <returns>Null on success or validation, empty-array, decoding or detachment-resource trap.</returns>
    internal TernaryVmTrap? PopComplexArrayIdentity(TritNumber reference, long expectedTag,
        out TritNumber real, out TritNumber imaginary)
    {
        real = imaginary = Zero;
        if (DescribeComplexIdentity(reference, expectedTag, out var identity, out var a) is { } fault)
            return fault;
        if (a.Length == 0) return TernaryVmTrap.IndexOutOfBounds;
        int length = a.Length - 1;
        int offset = checked(PrimitiveBackingHeaderWords + length * a.ElementWords);
        var storedReal = Read(a.Handle, offset);
        var storedImaginary = Read(a.Handle, offset + 1);
        (TritNumber Real, TritNumber Imaginary) pair;
        try
        {
            pair = ProtectedComplexElementCodec.ForSignedTag(expectedTag)
                .DecodeScalarWordsFromStorage(storedReal, storedImaginary);
        }
        catch (TernaryVmDecodeException exception) { return exception.Trap; }

        if (IsExclusiveIdentityBacking(a.Handle))
        {
            // Nonzero words and the nonzero old length imply resident
            // pages. Clearing them requires no new physical frame.
            if (!Zero.Equals(storedReal)) Write(a.Handle, offset, Zero);
            if (!Zero.Equals(storedImaginary)) Write(a.Handle, offset + 1, Zero);
            Write(a.Handle, 1, FromInt64(length));
        }
        else if (ReplacePrimitiveBacking(identity, a, length, a.Capacity, PrimitivePrefix(a, length)) is { } failure)
            return failure;

        (real, imaginary) = pair;
        return null;
    }
}
