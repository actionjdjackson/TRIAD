using Triad.Architecture;

namespace Triad.TernaryVm.M1;

// Protected per-context records. A slot can be reissued while an old
// backing is pinned, so object identity must be independent of slot ID.
/// <summary>
/// Sparse per-context protected storage for local slot generations and owners, independent
/// object descriptors and pins, and owning-field layout and child words.
/// </summary>
/// <param name="profile">Whether protected metadata accesses and slot checks are counted.</param>
internal sealed class M1ModeledHandles(bool profile)
{
    private const int Slots = M1LocalHandle.MaximumSlot;
    private const int Objects = ExpandedMemoryGeometry.LogicalWords;
    private const long Start = 3L * Slots;
    /// <summary>
    /// Sparse store spanning the separate slot, backing and owning-field record ranges.
    /// </summary>
    internal M1MetadataStore Store { get; } = new(Fields + 2L * Objects, profile);
    private const long Fields = Start + 4L * Objects;
    private int hint = 1;
    /// <summary>
    /// Count of modeled slot checks when profiling is active; null otherwise.
    /// </summary>
    internal long? Checks { get; private set; } = profile ? 0 : null;

    /// <summary>
    /// Compute the three-word slot-record address for a valid nonzero local ID.
    /// </summary>
    /// <param name="id">One-based local slot ID.</param>
    /// <returns>First metadata word of the three-word slot record.</returns>
    internal static long Slot(int id) => id is >= 1 and <= Slots ? 3L * (id - 1) : throw Invalid();
    /// <summary>
    /// Compute the four-word backing-object record address in the separate object range.
    /// </summary>
    /// <param name="id">One-based independent backing ID.</param>
    /// <returns>First metadata word of the four-word object record.</returns>
    internal static long Object(int id) => id is >= 1 and <= Objects ? Start + 4L * (id - 1) : throw Invalid();
    /// <summary>
    /// Construct the invariant exception for corrupt or inaccessible protected handle
    /// records.
    /// </summary>
    /// <returns>Invariant exception identifying a malformed or inaccessible protected handle record.</returns>
    private static InvalidOperationException Invalid() => new("Invalid protected M1 handle record.");

    /// <summary>
    /// Read one word from protected handle storage, treating range failure as an invariant
    /// error.
    /// </summary>
    /// <param name="address">Absolute metadata word index.</param>
    /// <returns>Stored word, or zero for an untouched position.</returns>
    private long Read(long address)
    {
        Span<long> word = stackalloc long[1];
        if (!Store.TryRead(address, word)) throw Invalid();
        return word[0];
    }

    /// <summary>
    /// Write one protected handle word after validating its storage address and word range.
    /// </summary>
    /// <param name="address">Absolute metadata word index.</param>
    /// <param name="value">Signed protected word to write.</param>
    private void Write(long address, long value)
    {
        if (!Store.TryWrite(address, [value])) throw Invalid();
    }

    /// <summary>
    /// Read the previously issued generation of a free slot, rejecting active or retired
    /// records.
    /// </summary>
    /// <param name="id">Candidate free slot ID.</param>
    /// <returns>Last issued generation, or zero for a never-issued slot.</returns>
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
    /// <param name="id">Previously issued slot ID.</param>
    /// <returns>Current positive generation, including the maximum generation.</returns>
    internal int Generation(int id)
    {
        long value = Read(Slot(id));
        return value is >= 1 and <= M1LocalHandle.MaximumGeneration ? (int)value : throw Invalid();
    }

    /// <summary>
    /// Publish the new generation, initial owner count and backing or extent target in one
    /// slot record.
    /// </summary>
    /// <param name="handle">Newly issued slot and generation.</param>
    /// <param name="target">Positive backing ID or negative raw/shared extent discriminator.</param>
    internal void Publish(M1LocalHandle handle, int target)
    {
        if (!Store.TryWrite(Slot(handle.Slot), [handle.Generation, 1, target])) throw Invalid();
    }

    /// <summary>
    /// Reconcile all three authoritative slot words against the live handle and trusted
    /// owner-token count; count the check if profiling.
    /// </summary>
    /// <param name="handle">Local handle containing expected slot and generation.</param>
    /// <param name="target">Expected backing or extent discriminator.</param>
    /// <param name="tokens">Number of live trusted owner tokens for the slot.</param>
    /// <exception cref="InvalidOperationException">Generation, count or target disagrees with trusted witnesses.</exception>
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
    /// <param name="id">One-based slot ID.</param>
    /// <returns>Protected owner-count word.</returns>
    internal long Owners(int id) => Read(Slot(id) + 1);
    /// <summary>
    /// Write the preflighted modeled owner count in its dedicated slot word.
    /// </summary>
    /// <param name="id">One-based slot ID.</param>
    /// <param name="count">Preflighted owner count to store.</param>
    internal void Owners(int id, long count) => Write(Slot(id) + 1, count);
    /// <summary>
    /// Clear the live count and target while retaining the last issued generation.
    /// </summary>
    /// <param name="id">Released slot ID whose generation must be preserved.</param>
    internal void Retire(int id)
    {
        if (!Store.TryClear(Slot(id) + 1, 2)) throw Invalid();
    }

    /// <summary>
    /// Remove all issued slot records after teardown; reject any remaining object or
    /// owning-field metadata.
    /// </summary>
    /// <param name="issued">Number of consecutively issued slots to clear.</param>
    /// <exception cref="InvalidOperationException">Any protected record remains active after teardown.</exception>
    internal void Close(int issued)
    {
        if (issued > 0 && !Store.TryClear(0, 3 * issued)) throw Invalid();
        if (Store.Usage.ActiveWords != 0) throw Invalid();
    }

    // Three J-A descriptor words followed by the number of active pins.
    // Even a full-space descriptor can contain zero limbs, so probe all three.
    /// <summary>
    /// Scan the independent object range for an all-zero record and publish its descriptor with
    /// no pins.
    /// </summary>
    /// <param name="descriptor">Representable protected object descriptor.</param>
    /// <returns>New one-based independent backing ID.</returns>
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
    /// <param name="id">Independent backing ID.</param>
    /// <returns>Decoded current object descriptor.</returns>
    internal M1ObjectDescriptor Descriptor(int id) =>
        Store.TryReadObject(Object(id), out var d) ? d : throw Invalid();

    /// <summary>
    /// Write the backing's validated three-word descriptor, for publication or relocation.
    /// </summary>
    /// <param name="id">Independent backing ID.</param>
    /// <param name="descriptor">New descriptor to encode, preserving the separate pin word.</param>
    internal void Update(int id, M1ObjectDescriptor descriptor)
    {
        if (!Store.TryWriteObject(Object(id), descriptor)) throw Invalid();
    }

    /// <summary>
    /// Read the backing's nonnegative pin count from its fourth word.
    /// </summary>
    /// <param name="id">Independent backing ID.</param>
    /// <returns>Stored nonnegative pin count.</returns>
    internal long Pins(int id)
    {
        long count = Read(Object(id) + 3);
        return count >= 0 ? count : throw Invalid();
    }

    /// <summary>
    /// Adjust the pin count with explicit underflow and signed-word overflow checks.
    /// </summary>
    /// <param name="id">Independent backing ID.</param>
    /// <param name="delta">Signed count adjustment, preflighted against underflow and overflow.</param>
    internal void AdjustPins(int id, int delta)
    {
        long count = Pins(id) + delta;
        if (count is < 0 or > M1LocalHandle.MaximumWord) throw Invalid();
        Write(Object(id) + 3, count);
    }

    // Layout marker and packed child handle. A null owning field is
    // distinct from ordinary scalar storage. Object extents are disjoint.
    /// <summary>
    /// Compute the two-word owning-field record location using the absolute logical payload
    /// address.
    /// </summary>
    /// <param name="address">Logical object word address.</param>
    /// <returns>Metadata location of its layout marker.</returns>
    internal static long Field(int address) => address is >= 0 and < Objects ? Fields + 2L * address : throw Invalid();

    /// <summary>
    /// Read an owning-field layout marker and encoded child word; reject scalar/nonzero or
    /// malformed markers.
    /// </summary>
    /// <param name="address">Absolute logical object word address.</param>
    /// <param name="word">Receives encoded child word, including zero for null or scalar storage.</param>
    /// <returns>True when the owning-field marker is set.</returns>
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
    /// <param name="address">Absolute logical word address of the owning cell.</param>
    /// <param name="word">Packed child handle, or zero for null.</param>
    internal void SetField(int address, long word)
    {
        if (!Store.TryWrite(Field(address), [1, word])) throw Invalid();
    }

    /// <summary>
    /// Remove both words identifying an owning-field slot.
    /// </summary>
    /// <param name="address">Absolute logical word address whose owning-field metadata is removed.</param>
    internal void ClearField(int address)
    {
        if (!Store.TryClear(Field(address), 2)) throw Invalid();
    }

    /// <summary>
    /// Clear the four-word reclaimed backing record and make its ID available to the scan
    /// hint.
    /// </summary>
    /// <param name="id">Independent backing ID whose final lifetime hold has ended.</param>
    internal void Free(int id)
    {
        if (!Store.TryClear(Object(id), 4)) throw Invalid();
        hint = Math.Min(hint, id);
    }
}
