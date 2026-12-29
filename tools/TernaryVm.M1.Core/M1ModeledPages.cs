using Triad.Architecture;

namespace Triad.TernaryVm.M1;

internal enum M1PageMode { Host, Modeled }

// One local store per address space. A nonzero root word names the fixed
// second-level slot and records its occupancy. Zero denotes absence.
internal sealed class M1PageMap(bool profile)
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    internal M1MetadataStore Store { get; } = new(W+2L*W*W,profile);
    internal long? Walks { get; private set; } = profile ? 0L : null;
    internal readonly Dictionary<int,M1PageExtent> Receipts = new();

    internal int Region(int r)
    {
        Span<long> root = stackalloc long[1];
        if (!Store.TryRead(r,root)) throw new InvalidOperationException("Invalid region.");
        if (root[0] == 0) return 0;
        long count = root[0] - r*W;
        if (count is < 1 or > W) throw new InvalidOperationException("Invalid region pointer.");
        return (int)count;
    }

    private static int Address(int page) => W+2*page;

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

    internal void Write(int page, M1PageEntry entry)
    {
        if (!Store.TryWritePage(Address(page),entry))
            throw new InvalidOperationException("Unrepresentable page entry.");
    }

    internal bool Install(int page, M1PageEntry entry)
    {
        int r = page/W, n = Region(r);
        if (n == W) throw new InvalidOperationException("Full region.");
        Write(page,entry);
        if (!Store.TryWrite(r,[r*W+n+1])) throw new InvalidOperationException("Invalid root.");
        return n == 0;
    }

    internal bool Remove(int page)
    {
        int r = page/W, n = Region(r);
        if (n == 0 || !Store.TryClear(Address(page),2) ||
            !(n == 1 ? Store.TryClear(r,1) : Store.TryWrite(r,[r*W+n-1])))
            throw new InvalidOperationException("Invalid page removal.");
        return n == 1;
    }
}

internal readonly record struct M1BackingState(int Frame, long Mappings)
{
    // 13 trits for a one-based payload slot (zero = demand zero).
    // Split the positive count to cover all PID × virtual-page combinations.
    private const long FrameRadix = 1_594_323, CountRadix = 847_288_609_443;
    internal const long Limit = (long)int.MaxValue * ExpandedMemoryGeometry.LogicalPages;
    internal void Encode(Span<long> words)
    {
        if (Frame is < 0 or > ExpandedMemoryGeometry.LogicalPages || Mappings is < 1 or > Limit)
            throw new InvalidOperationException("Invalid backing fields.");
        words[0] = Frame + FrameRadix*(Mappings/CountRadix);
        words[1] = CountRadix + Mappings%CountRadix;
    }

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
internal sealed class M1BackingMap(int capacity, bool profile)
{
    internal M1MetadataStore Store { get; } = new(2L*capacity,profile);
    private readonly Dictionary<int,long[]> payload = new();
    private int hint = 1;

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

    internal M1BackingState Read(int id) => Find(id) ??
        throw new InvalidOperationException("Missing backing.");
    private void Write(int id, M1BackingState state)
    {
        Span<long> words = stackalloc long[2];
        state.Encode(words);
        if (!Store.TryWrite(2L*(id-1),words)) throw new InvalidOperationException("Invalid backing address.");
    }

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

    internal long[]? Frame(int id) => Read(id).Frame == 0 ? null : payload[id];

    internal void Publish(int id,long[] frame)
    {
        var state = Read(id);
        if (state.Frame != 0) throw new InvalidOperationException("Duplicate materialization.");
        payload.Add(id,frame);
        Write(id,state with { Frame = id });
    }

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

    internal void Validate(Dictionary<int,long> counts,int commitments,int residents)
    {
        if (counts.Count != commitments || Store.Usage.ActiveWords != 2L*commitments ||
            payload.Count != residents || counts.Any(p => Read(p.Key).Mappings != p.Value ||
                (Read(p.Key).Frame != 0) != payload.ContainsKey(p.Key)))
            throw new InvalidOperationException("Modeled backing ledger mismatch.");
    }
}
