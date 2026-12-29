using Triad.Architecture;

namespace Triad.TernaryVm.M1;

// All fields are whole protected words. PID-indexed records belong to a
// specific live context and are removed before a PID can be reassigned.
internal sealed class M1ControlMap
{
    private const int Header = 7;
    private const long Links = Header + (long)int.MaxValue;
    private const long Grants = Links + 4L * int.MaxValue;
    // Issuer high-water mark, then target receipt, base, page count and rights.
    internal const long Placement = Grants + 7L * ExpandedMemoryGeometry.LogicalPages;
    private const long Radix = 2_541_865_828_329L; // 3^26
    private readonly int capacity;
    internal M1MetadataStore Store { get; }

    internal M1ControlMap(int capacity, bool profile)
    {
        this.capacity = capacity;
        Store = new(Placement + 5, profile);
        Write(0, [capacity, 0, 0, 0, 0, 0, 0]);
    }

    internal static long DelegateAt(int pid) => Header + (long)pid - 1;
    internal static long LinkAt(int pid) => Links + 4L * (pid - 1);
    internal static long GrantAt(int page) => Grants + 7L * page;
    private static InvalidOperationException Invalid() => new("Invalid protected control record.");

    internal void Write(long at, ReadOnlySpan<long> words)
    {
        if (!Store.TryWrite(at, words)) throw Invalid();
    }

    internal void Clear(long at, int count)
    {
        if (!Store.TryClear(at, count)) throw Invalid();
    }

    internal void Expect(long at, ReadOnlySpan<long> expected)
    {
        Span<long> actual = stackalloc long[expected.Length];
        if (!Store.TryRead(at, actual) || !actual.SequenceEqual(expected)) throw Invalid();
    }

    internal long Read(long at, long limit = M1LocalHandle.MaximumWord)
    {
        Span<long> word = stackalloc long[1];
        if (!Store.TryRead(at, word) || word[0] < 0 || word[0] > limit) throw Invalid();
        return word[0];
    }

    internal int Limit { get => (int)Read(0, capacity); set => Write(0, [value]); }
    internal int Mapped { get => (int)Read(1, capacity); set => Write(1, [value]); }
    internal long LastDelegation { get => Read(4); set => Write(4, [value]); }
    internal long LastPeer { get => Read(5); set => Write(5, [value]); }
    internal long LastOffer { get => Read(6); set => Write(6, [value]); }

    // Trusted ceiling setters accept the full nonnegative Int64 domain.
    internal long Ceiling
    {
        get
        {
            long low = Read(2, Radix - 1), high = Read(3, long.MaxValue / Radix);
            if (high > (long.MaxValue - low) / Radix) throw Invalid();
            return high * Radix + low;
        }
        set => Write(2, [value % Radix, value / Radix]);
    }

    internal void Close()
    {
        Clear(Placement, 5);
        Clear(0, Header);
        if (Store.Usage.ActiveWords != 0) throw Invalid();
    }
}

// One publication counter per shared buffer, indexed by its first backing
// page. All aliases hold the same ordered pages until the final unmap.
internal sealed class M1Sequences(int pages, bool profile)
{
    internal M1MetadataStore Store { get; } = new(pages, profile);
    internal long Read(int id)
    {
        Span<long> value = stackalloc long[1];
        if (!Store.TryRead(id - 1, value) || value[0] < 0)
            throw new InvalidOperationException("Invalid publication sequence.");
        return value[0];
    }
    internal void Write(int id, long value)
    {
        if (!Store.TryWrite(id - 1, [value])) throw new InvalidOperationException("Invalid publication.");
    }
    internal void Free(int id)
    {
        if (!Store.TryClear(id - 1, 1)) throw new InvalidOperationException("Invalid sequence release.");
    }
}
