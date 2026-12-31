using Triad.Architecture;

namespace Triad.TernaryVm.M1;

// Protected per-context records. A slot can be reissued while an old
// backing is pinned, so object identity must be independent of slot ID.
internal sealed class M1ModeledHandles(bool profile)
{
    private const int Slots = M1LocalHandle.MaximumSlot;
    private const int Objects = ExpandedMemoryGeometry.LogicalWords;
    private const long Start = 3L * Slots;
    internal M1MetadataStore Store { get; } = new(Fields + 2L * Objects, profile);
    private const long Fields = Start + 4L * Objects;
    private int hint = 1;
    internal long? Checks { get; private set; } = profile ? 0 : null;

    /// <summary>
    /// Compute the three-word slot-record address for a valid nonzero local ID.
    /// </summary>
    internal static long Slot(int id) => id is >= 1 and <= Slots ? 3L * (id - 1) : throw Invalid();
    /// <summary>
    /// Compute the four-word backing-object record address in the separate object range.
    /// </summary>
    internal static long Object(int id) => id is >= 1 and <= Objects ? Start + 4L * (id - 1) : throw Invalid();
    /// <summary>
    /// Construct the invariant exception for corrupt or inaccessible protected handle
    /// records.
    /// </summary>
    private static InvalidOperationException Invalid() => new("Invalid protected M1 handle record.");

    /// <summary>
    /// Read one word from protected handle storage, treating range failure as an invariant
    /// error.
    /// </summary>
    private long Read(long address)
    {
        Span<long> word = stackalloc long[1];
        if (!Store.TryRead(address, word)) throw Invalid();
        return word[0];
    }

    /// <summary>
    /// Write one protected handle word after validating its storage address and word range.
    /// </summary>
    private void Write(long address, long value)
    {
        if (!Store.TryWrite(address, [value])) throw Invalid();
    }

    /// <summary>
    /// Read the previously issued generation of a free slot, rejecting active or retired
    /// records.
    /// </summary>
    internal int Previous(int id)
    {
        Span<long> words = stackalloc long[3];
        if (!Store.TryRead(Slot(id), words) || words[0] is < 0 or >= M1LocalHandle.MaximumGeneration ||
            words[1] != 0 || words[2] != 0) throw Invalid();
        return (int)words[0];
    }

    /// <summary>
    /// Read and validate the nonzero generation retained for an issued slot.
    /// </summary>
    internal int Generation(int id)
    {
        long value = Read(Slot(id));
        return value is >= 1 and <= M1LocalHandle.MaximumGeneration ? (int)value : throw Invalid();
    }

    /// <summary>
    /// Publish the new generation, initial owner count and backing or extent target in one
    /// slot record.
    /// </summary>
    internal void Publish(M1LocalHandle handle, int target)
    {
        if (!Store.TryWrite(Slot(handle.Slot), [handle.Generation, 1, target])) throw Invalid();
    }

    /// <summary>
    /// Reconcile all three authoritative slot words against the live handle and trusted
    /// owner-token count; count the check if profiling.
    /// </summary>
    internal void Check(M1LocalHandle handle, int target, int tokens)
    {
        Checks++;
        Span<long> words = stackalloc long[3];
        if (!Store.TryRead(Slot(handle.Slot), words) || words[0] != handle.Generation ||
            words[1] != tokens || tokens < 1 || words[2] != target) throw Invalid();
    }

    /// <summary>
    /// Read the modeled owner count of an active slot.
    /// </summary>
    internal long Owners(int id) => Read(Slot(id) + 1);
    /// <summary>
    /// Write the preflighted modeled owner count in its dedicated slot word.
    /// </summary>
    internal void Owners(int id, long count) => Write(Slot(id) + 1, count);
    /// <summary>
    /// Clear the live count and target while retaining the last issued generation.
    /// </summary>
    internal void Retire(int id)
    {
        if (!Store.TryClear(Slot(id) + 1, 2)) throw Invalid();
    }

    /// <summary>
    /// Remove all issued slot records after teardown; reject any remaining object or
    /// owning-field metadata.
    /// </summary>
    internal void Close(int issued)
    {
        if (issued > 0 && !Store.TryClear(0, 3 * issued)) throw Invalid();
        if (Store.Usage.ActiveWords != 0) throw Invalid();
    }

    // Three J-A descriptor words followed by the number of active pins.
    // Even a full-space descriptor can contain zero limbs, so probe all three.
    internal int Allocate(M1ObjectDescriptor descriptor)
    {
        Span<long> words = stackalloc long[4];
        for (int n = 0; n < Objects; n++)
        {
            int id = hint;
            hint = id == Objects ? 1 : id + 1;
            if (!Store.TryRead(Object(id), words)) throw Invalid();
            if (words[0] != 0 || words[1] != 0 || words[2] != 0 || words[3] != 0) continue;
            Update(id, descriptor);
            Write(Object(id) + 3, 0);
            return id;
        }
        // Each backing occupies at least one disjoint logical word.
        throw Invalid();
    }

    /// <summary>
    /// Decode the protected descriptor for the independent backing ID.
    /// </summary>
    internal M1ObjectDescriptor Descriptor(int id) =>
        Store.TryReadObject(Object(id), out var d) ? d : throw Invalid();

    /// <summary>
    /// Write the backing's validated three-word descriptor, for publication or relocation.
    /// </summary>
    internal void Update(int id, M1ObjectDescriptor descriptor)
    {
        if (!Store.TryWriteObject(Object(id), descriptor)) throw Invalid();
    }

    /// <summary>
    /// Read the backing's nonnegative pin count from its fourth word.
    /// </summary>
    internal long Pins(int id)
    {
        long count = Read(Object(id) + 3);
        return count >= 0 ? count : throw Invalid();
    }

    /// <summary>
    /// Adjust the pin count with explicit underflow and signed-word overflow checks.
    /// </summary>
    internal void AdjustPins(int id, int delta)
    {
        long count = Pins(id) + delta;
        if (count is < 0 or > M1LocalHandle.MaximumWord) throw Invalid();
        Write(Object(id) + 3, count);
    }

    // Layout marker and packed child handle. A null owning field is
    // distinct from ordinary scalar storage. Object extents are disjoint.
    internal static long Field(int address) => address is >= 0 and < Objects ? Fields + 2L * address : throw Invalid();

    /// <summary>
    /// Read an owning-field layout marker and encoded child word; reject scalar/nonzero or
    /// malformed markers.
    /// </summary>
    internal bool TryField(int address, out long word)
    {
        Span<long> pair = stackalloc long[2];
        if (!Store.TryRead(Field(address), pair) || pair[0] is < 0 or > 1 ||
            (pair[0] == 0 && pair[1] != 0)) throw Invalid();
        word = pair[1];
        return pair[0] == 1;
    }

    /// <summary>
    /// Store a protected owning-field marker and child handle, including null.
    /// </summary>
    internal void SetField(int address, long word)
    {
        if (!Store.TryWrite(Field(address), [1, word])) throw Invalid();
    }

    /// <summary>
    /// Remove both words identifying an owning-field slot.
    /// </summary>
    internal void ClearField(int address)
    {
        if (!Store.TryClear(Field(address), 2)) throw Invalid();
    }

    /// <summary>
    /// Clear the four-word reclaimed backing record and make its ID available to the scan
    /// hint.
    /// </summary>
    internal void Free(int id)
    {
        if (!Store.TryClear(Object(id), 4)) throw Invalid();
        hint = Math.Min(hint, id);
    }
}
