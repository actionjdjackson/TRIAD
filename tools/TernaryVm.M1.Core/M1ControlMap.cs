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

    /// <summary>
    /// Create the sparse protected control space and initialize the context's capacity limit
    /// and empty counters.
    /// </summary>
    internal M1ControlMap(int capacity, bool profile)
    {
        this.capacity = capacity;
        Store = new(Placement + 5, profile);
        Write(0, [capacity, 0, 0, 0, 0, 0, 0]);
    }

    /// <summary>
    /// Map a positive target PID to its single-word delegation record address.
    /// </summary>
    internal static long DelegateAt(int pid) => Header + (long)pid - 1;
    /// <summary>
    /// Map a peer PID to its four-word directed-link record address.
    /// </summary>
    internal static long LinkAt(int pid) => Links + 4L * (pid - 1);
    /// <summary>
    /// Map an extent start page to its seven-word protected grant record.
    /// </summary>
    internal static long GrantAt(int page) => Grants + 7L * page;
    /// <summary>
    /// Construct the invariant exception used for corrupt or out-of-range control records.
    /// </summary>
    private static InvalidOperationException Invalid() => new("Invalid protected control record.");

    /// <summary>
    /// Write a checked contiguous series of protected control words.
    /// </summary>
    internal void Write(long at, ReadOnlySpan<long> words)
    {
        if (!Store.TryWrite(at, words)) throw Invalid();
    }

    /// <summary>
    /// Remove a protected control record range from sparse storage.
    /// </summary>
    internal void Clear(long at, int count)
    {
        if (!Store.TryClear(at, count)) throw Invalid();
    }

    /// <summary>
    /// Read a record and require exact equality to its trusted capability witness.
    /// </summary>
    internal void Expect(long at, ReadOnlySpan<long> expected)
    {
        Span<long> actual = stackalloc long[expected.Length];
        if (!Store.TryRead(at, actual) || !actual.SequenceEqual(expected)) throw Invalid();
    }

    /// <summary>
    /// Read a nonnegative control field with the supplied upper bound.
    /// </summary>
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

    /// <summary>
    /// Clear placement and header records after links and grants have been removed; reject
    /// any leaked control words.
    /// </summary>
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
    /// <summary>
    /// Read the publication sequence for a shared buffer's first backing ID, rejecting
    /// negative or invalid records.
    /// </summary>
    internal long Read(int id)
    {
        Span<long> value = stackalloc long[1];
        if (!Store.TryRead(id - 1, value) || value[0] < 0)
            throw new InvalidOperationException("Invalid publication sequence.");
        return value[0];
    }
    /// <summary>
    /// Write a publication sequence at the buffer's first backing ID.
    /// </summary>
    internal void Write(int id, long value)
    {
        if (!Store.TryWrite(id - 1, [value])) throw new InvalidOperationException("Invalid publication.");
    }
    /// <summary>
    /// Clear the sequence record on the final backing release.
    /// </summary>
    internal void Free(int id)
    {
        if (!Store.TryClear(id - 1, 1)) throw new InvalidOperationException("Invalid sequence release.");
    }
}
