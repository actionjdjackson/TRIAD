using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Select the host-reference or modeled protected-word implementation of M1 metadata.
/// </summary>
internal enum M1PageMode { Host, Modeled }

// One local store per address space. A nonzero root word names the fixed
// second-level slot and records its occupancy. Zero denotes absence.
/// <summary>
/// Per-context sparse two-level page map; one root word records occupancy and two words
/// describe each mapped logical page.
/// </summary>
/// <param name="profile">Enable protected-word access and walk counters when true.</param>
internal sealed class M1PageMap(bool profile)
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>
    /// Sparse protected storage holding the root table and fixed two-word page records.
    /// </summary>
    internal M1MetadataStore Store { get; } = new(W+2L*W*W,profile);
    /// <summary>
    /// Cumulative page lookups when profiling is enabled; null when disabled.
    /// </summary>
    internal long? Walks { get; private set; } = profile ? 0L : null;
    internal readonly Dictionary<int,M1PageExtent> Receipts = new();

    /// <summary>
    /// Decode a region-root pointer and occupancy count; zero means no second-level entries.
    /// </summary>
    /// <param name="r">First-level region index.</param>
    /// <returns>Number of occupied entries; zero for an absent region.</returns>
    internal int Region(int r)
    {
        Span<long> root = stackalloc long[1];
        if (!Store.TryRead(r,root)) throw new InvalidOperationException("Invalid region.");
        if (root[0] == 0) return 0;
        long count = root[0] - r*W;
        if (count is < 1 or > W) throw new InvalidOperationException("Invalid region pointer.");
        return (int)count;
    }

    /// <summary>
    /// Calculate a page's fixed two-word entry address after the root table.
    /// </summary>
    /// <param name="page">Absolute logical page index.</param>
    /// <returns>First metadata word address of the page's two-word record.</returns>
    private static int Address(int page) => W+2*page;

    /// <summary>
    /// Walk the modeled root and entry, returning absence or a validated page descriptor and
    /// accounting for the walk.
    /// </summary>
    /// <param name="page">Absolute logical page index.</param>
    /// <returns>Decoded page entry if present; null for absent root or entry.</returns>
    /// <exception cref="InvalidOperationException">Protected root or entry is invalid or corrupt.</exception>
    internal M1PageEntry? Lookup(int page)
    {
        Walks++;
        if (Region(page/W) == 0) return null;
        Span<long> words = stackalloc long[2];
        if (!Store.TryRead(Address(page),words)) throw new InvalidOperationException("Invalid page.");
        if (words[0] == 0 && words[1] == 0) return null;
        if (!M1MetadataCodec.TryUnpackPage(words,out var entry))
            throw new InvalidOperationException("Corrupt protected page entry.");
        return entry;
    }

    /// <summary>
    /// Encode and store one protected page entry.
    /// </summary>
    /// <param name="page">Absolute logical page index.</param>
    /// <param name="entry">Representable protected page entry.</param>
    internal void Write(int page, M1PageEntry entry)
    {
        if (!Store.TryWritePage(Address(page),entry))
            throw new InvalidOperationException("Unrepresentable page entry.");
    }

    /// <summary>
    /// Install a page and increment its region occupancy, reporting whether a new region
    /// became active.
    /// </summary>
    /// <param name="page">Unoccupied logical page index in a preflighted region.</param>
    /// <param name="entry">New page entry, encoded before updating the root.</param>
    /// <returns>True if the region was previously empty.</returns>
    internal bool Install(int page, M1PageEntry entry)
    {
        int r = page/W, n = Region(r);
        if (n == W) throw new InvalidOperationException("Full region.");
        Write(page,entry);
        if (!Store.TryWrite(r,[r*W+n+1])) throw new InvalidOperationException("Invalid root.");
        return n == 0;
    }

    /// <summary>
    /// Clear a page and decrement region occupancy, removing the root word when its final
    /// entry disappears.
    /// </summary>
    /// <param name="page">Occupied page index to clear.</param>
    /// <returns>True when removal empties its region.</returns>
    internal bool Remove(int page)
    {
        int r = page/W, n = Region(r);
        if (n == 0 || !Store.TryClear(Address(page),2) ||
            !(n == 1 ? Store.TryClear(r,1) : Store.TryWrite(r,[r*W+n-1])))
            throw new InvalidOperationException("Invalid page removal.");
        return n == 1;
    }
}

/// <summary>
/// Global backing presence record: one-based resident payload slot or demand zero, plus the
/// number of mappings.
/// </summary>
/// <param name="Frame">One-based resident payload slot, or zero for demand zero.</param>
/// <param name="Mappings">Positive number of live mappings referencing this backing.</param>
internal readonly record struct M1BackingState(int Frame, long Mappings)
{
    // 13 trits for a one-based payload slot (zero = demand zero).
    // Split the positive count to cover all PID × virtual-page combinations.
    private const long FrameRadix = 1_594_323, CountRadix = 847_288_609_443;
    internal const long Limit = (long)int.MaxValue * ExpandedMemoryGeometry.LogicalPages;
    /// <summary>
    /// Encode the resident frame index and split mapping count into two bounded positive
    /// metadata words.
    /// </summary>
    /// <param name="words">Destination span with two words for the encoding.</param>
    /// <exception cref="InvalidOperationException">Frame or mapping count violates its allowed range.</exception>
    internal void Encode(Span<long> words)
    {
        if (Frame is < 0 or > ExpandedMemoryGeometry.LogicalPages || Mappings is < 1 or > Limit)
            throw new InvalidOperationException("Invalid backing fields.");
        words[0] = Frame + FrameRadix*(Mappings/CountRadix);
        words[1] = CountRadix + Mappings%CountRadix;
    }

    /// <summary>
    /// Decode and validate a two-word backing record, including the presence marker, frame
    /// and full mapping-count range.
    /// </summary>
    /// <param name="words">Two protected words of a present backing record.</param>
    /// <returns>Validated frame index and full mapping count.</returns>
    /// <exception cref="InvalidOperationException">Presence marker, frame or count encoding is invalid.</exception>
    internal static M1BackingState Decode(ReadOnlySpan<long> words)
    {
        if (words[0] < 0 || words[0]/FrameRadix > Limit/CountRadix ||
            words[1] < CountRadix || words[1] >= 2*CountRadix)
            throw new InvalidOperationException("Invalid backing encoding.");
        var state = new M1BackingState((int)(words[0]%FrameRadix),
            words[0]/FrameRadix*CountRadix+(words[1]-CountRadix));
        if (state.Mappings is < 1 or > Limit || state.Frame > ExpandedMemoryGeometry.LogicalPages)
            throw new InvalidOperationException("Invalid backing record.");
        return state;
    }
}

// Global identity and lifetime. Slot i can use frame i only. The dictionary
// provides payload bytes, never the presence bit or mapping count.
/// <summary>
/// Global protected backing directory. Each identity owns at most its corresponding resident
/// payload slot, with mapping multiplicity held in metadata.
/// </summary>
/// <param name="capacity">Number of available backing identities.</param>
/// <param name="profile">Enable protected-word access profiling when true.</param>
internal sealed class M1BackingMap(int capacity, bool profile)
{
    /// <summary>
    /// Sparse protected metadata store with two words reserved per backing ID.
    /// </summary>
    internal M1MetadataStore Store { get; } = new(2L*capacity,profile);
    private readonly Dictionary<int,long[]> payload = new();
    private int hint = 1;

    /// <summary>
    /// Read a backing slot or recognize an all-zero absent record; reject a frame pointing at
    /// a foreign payload slot.
    /// </summary>
    /// <param name="id">One-based backing ID.</param>
    /// <returns>Decoded backing state when present; null for an absent zero pair.</returns>
    /// <exception cref="InvalidOperationException">Invalid slot, encoding or foreign frame reference.</exception>
    private M1BackingState? Find(int id)
    {
        Span<long> words = stackalloc long[2];
        if (id < 1 || id > capacity || !Store.TryRead(2L*(id-1),words))
            throw new InvalidOperationException("Invalid backing ID.");
        if (words[0] == 0 && words[1] == 0) return null;
        var state = M1BackingState.Decode(words);
        if (state.Frame != 0 && state.Frame != id)
            throw new InvalidOperationException("Foreign payload slot.");
        return state;
    }

    /// <summary>
    /// Require the given backing ID to have a live protected record.
    /// </summary>
    /// <param name="id">One-based live backing ID.</param>
    /// <returns>Decoded protected backing state.</returns>
    /// <exception cref="InvalidOperationException">Backing is absent or invalid.</exception>
    internal M1BackingState Read(int id) => Find(id) ??
        throw new InvalidOperationException("Missing backing.");
    /// <summary>
    /// Encode and store a two-word global backing record at its fixed address.
    /// </summary>
    /// <param name="id">One-based backing ID.</param>
    /// <param name="state">Present state to encode and publish.</param>
    private void Write(int id, M1BackingState state)
    {
        Span<long> words = stackalloc long[2];
        state.Encode(words);
        if (!Store.TryWrite(2L*(id-1),words)) throw new InvalidOperationException("Invalid backing address.");
    }

    /// <summary>
    /// Increment an existing backing's mapping count, or scan for a free identity and publish
    /// a new demand-zero record.
    /// </summary>
    /// <param name="existing">Existing live backing ID to alias, or zero to allocate a fresh backing.</param>
    /// <returns>One-based identity of the aliased or new demand-zero backing.</returns>
    /// <exception cref="InvalidOperationException">No backing slot remains after preflight, or the existing record is invalid.</exception>
    internal int Add(int existing)
    {
        if (existing != 0)
        {
            var state = Read(existing);
            Write(existing,state with { Mappings = state.Mappings+1 });
            return existing;
        }
        for (int i=0;i<capacity;i++)
        {
            int id = hint;
            hint = id == capacity ? 1 : id+1;
            if (Find(id) is not null) continue;
            Write(id,new(0,1));
            return id;
        }
        throw new InvalidOperationException("Backing ledger exhausted after admission.");
    }

    /// <summary>
    /// Find the resident payload array only when the authoritative frame field is nonzero.
    /// </summary>
    /// <param name="id">One-based live backing ID.</param>
    /// <returns>Resident payload frame, or null when demand zero.</returns>
    internal long[]? Frame(int id) => Read(id).Frame == 0 ? null : payload[id];

    /// <summary>
    /// Publish a newly staged payload array and set its authoritative residency field.
    /// </summary>
    /// <param name="id">One-based live nonresident backing ID.</param>
    /// <param name="frame">Previously rented zeroed payload array.</param>
    internal void Publish(int id,long[] frame)
    {
        var state = Read(id);
        if (state.Frame != 0) throw new InvalidOperationException("Duplicate materialization.");
        payload.Add(id,frame);
        Write(id,state with { Frame = id });
    }

    /// <summary>
    /// Drop one mapping; on the final mapping, scrub and return the frame if resident, clear
    /// metadata and recycle the ID.
    /// </summary>
    /// <param name="id">One-based live backing ID.</param>
    /// <param name="frames">Provider receiving a scrubbed frame when the last hold disappears.</param>
    /// <returns>True when the last mapping is removed and the identity becomes free; otherwise false.</returns>
    internal bool Drop(int id,M1ReferenceFrames frames)
    {
        var state = Read(id);
        if (state.Mappings > 1)
        {
            Write(id,state with { Mappings = state.Mappings-1 });
            return false;
        }
        if (state.Frame != 0)
        {
            frames.Return(payload[id]);
            payload.Remove(id);
        }
        if (!Store.TryClear(2L*(id-1),2)) throw new InvalidOperationException("Invalid backing release.");
        hint = id;
        return true;
    }

    /// <summary>
    /// Reconcile modeled commitments, mapping multiplicities, residency and host payload
    /// membership against context walks.
    /// </summary>
    /// <param name="counts">Mapping multiplicities keyed by backing ID, reconstructed from all context roots.</param>
    /// <param name="commitments">Global number of committed backing pages.</param>
    /// <param name="residents">Global number of rented payload frames.</param>
    /// <exception cref="InvalidOperationException">Modeled records and host frame or commitment witnesses disagree.</exception>
    internal void Validate(Dictionary<int,long> counts,int commitments,int residents)
    {
        if (counts.Count != commitments || Store.Usage.ActiveWords != 2L*commitments ||
            payload.Count != residents || counts.Any(p => Read(p.Key).Mappings != p.Value ||
                (Read(p.Key).Frame != 0) != payload.ContainsKey(p.Key)))
            throw new InvalidOperationException("Modeled backing ledger mismatch.");
    }
}
