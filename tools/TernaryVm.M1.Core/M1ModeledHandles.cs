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

    internal static long Slot(int id) => id is >= 1 and <= Slots ? 3L * (id - 1) : throw Invalid();
    internal static long Object(int id) => id is >= 1 and <= Objects ? Start + 4L * (id - 1) : throw Invalid();
    private static InvalidOperationException Invalid() => new("Invalid protected M1 handle record.");

    private long Read(long address)
    {
        Span<long> word = stackalloc long[1];
        if (!Store.TryRead(address, word)) throw Invalid();
        return word[0];
    }

    private void Write(long address, long value)
    {
        if (!Store.TryWrite(address, [value])) throw Invalid();
    }

    internal int Previous(int id)
    {
        Span<long> words = stackalloc long[3];
        if (!Store.TryRead(Slot(id), words) || words[0] is < 0 or >= M1LocalHandle.MaximumGeneration ||
            words[1] != 0 || words[2] != 0) throw Invalid();
        return (int)words[0];
    }

    internal int Generation(int id)
    {
        long value = Read(Slot(id));
        return value is >= 1 and <= M1LocalHandle.MaximumGeneration ? (int)value : throw Invalid();
    }

    internal void Publish(M1LocalHandle handle, int target)
    {
        if (!Store.TryWrite(Slot(handle.Slot), [handle.Generation, 1, target])) throw Invalid();
    }

    internal void Check(M1LocalHandle handle, int target, int tokens)
    {
        Checks++;
        Span<long> words = stackalloc long[3];
        if (!Store.TryRead(Slot(handle.Slot), words) || words[0] != handle.Generation ||
            words[1] != tokens || tokens < 1 || words[2] != target) throw Invalid();
    }

    internal long Owners(int id) => Read(Slot(id) + 1);
    internal void Owners(int id, long count) => Write(Slot(id) + 1, count);
    internal void Retire(int id)
    {
        if (!Store.TryClear(Slot(id) + 1, 2)) throw Invalid();
    }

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

    internal M1ObjectDescriptor Descriptor(int id) =>
        Store.TryReadObject(Object(id), out var d) ? d : throw Invalid();

    internal void Update(int id, M1ObjectDescriptor descriptor)
    {
        if (!Store.TryWriteObject(Object(id), descriptor)) throw Invalid();
    }

    internal long Pins(int id)
    {
        long count = Read(Object(id) + 3);
        return count >= 0 ? count : throw Invalid();
    }

    internal void AdjustPins(int id, int delta)
    {
        long count = Pins(id) + delta;
        if (count is < 0 or > M1LocalHandle.MaximumWord) throw Invalid();
        Write(Object(id) + 3, count);
    }

    // Layout marker and packed child handle. A null owning field is
    // distinct from ordinary scalar storage. Object extents are disjoint.
    internal static long Field(int address) => address is >= 0 and < Objects ? Fields + 2L * address : throw Invalid();

    internal bool TryField(int address, out long word)
    {
        Span<long> pair = stackalloc long[2];
        if (!Store.TryRead(Field(address), pair) || pair[0] is < 0 or > 1 ||
            (pair[0] == 0 && pair[1] != 0)) throw Invalid();
        word = pair[1];
        return pair[0] == 1;
    }

    internal void SetField(int address, long word)
    {
        if (!Store.TryWrite(Field(address), [1, word])) throw Invalid();
    }

    internal void ClearField(int address)
    {
        if (!Store.TryClear(Field(address), 2)) throw Invalid();
    }

    internal void Free(int id)
    {
        if (!Store.TryClear(Object(id), 4)) throw Invalid();
        hint = Math.Min(hint, id);
    }
}
