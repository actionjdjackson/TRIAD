using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Single-threaded first-fit allocator backed exclusively by protected ternary words.
/// The backing array is separate from guest RAM; decoded records are transient.</summary>
public sealed class PackedTernaryHeapAllocator : ITernaryHeapAllocator
{
    public const int GlobalWords = 16;
    private const long Radix = PackedHeapDescriptorCodec.GenerationRadix;
    private static readonly TritNumber Zero = TritNumber.FromLeastSignificantFirst(new sbyte[27]);
    private readonly TritNumber[] memory;
    private readonly MetadataCounters? counters;
    private bool inspecting;
    private bool initializing;
    private MetadataCounters? Counting => inspecting ? null : counters;

    private sealed class MetadataCounters
    {
        public long GlobalReads, GlobalWrites, DescriptorReads, DescriptorWrites;
        public long ShiftReads, ShiftWrites, ClearedWords, InitializationWrites;
        public int PeakActiveWords = GlobalWords;
    }

    public PackedHeapMemoryProfile? MemoryProfile => counters is { } c
        ? new(c.GlobalReads, c.GlobalWrites, c.DescriptorReads, c.DescriptorWrites,
            c.ShiftReads, c.ShiftWrites, c.ClearedWords, c.InitializationWrites,
            ActiveMetadataWords, c.PeakActiveWords, ReservedMetadataWords) : null;

    internal T Inspect<T>(Func<T> action)
    {
        bool previous = inspecting;
        inspecting = true;
        try { return action(); }
        finally { inspecting = previous; }
    }

    private TritNumber ReadWord(int slot)
    {
        var value = memory[slot];
        if (Counting is { } c)
        {
            if (slot < GlobalWords) c.GlobalReads++;
            else c.DescriptorReads++;
        }
        return value;
    }
    private void WriteWord(int slot, TritNumber value)
    {
        memory[slot] = value;
        if (Counting is { } c)
        {
            if (slot < GlobalWords) c.GlobalWrites++;
            else c.DescriptorWrites++;
            if (initializing) c.InitializationWrites++;
        }
    }
    private const int Start = 0, End = 1, Count = 2, Capacity = 3, Live = 4, Peak = 5;
    private const int Generation = 6, Allocations = 8, Reclamations = 10, Reclaimed = 12, Failed = 14;

    public PackedTernaryHeapAllocator(int start, int endExclusive, bool enableProfiling = false)
    {
        if (start < 0 || endExclusive < start || endExclusive > TernaryVmMachine.RamWordCount)
            throw new ArgumentOutOfRangeException(nameof(endExclusive), "Heap must fit VM RAM.");
        int capacity = endExclusive - start;
        memory = new TritNumber[GlobalWords + 3 * capacity];
        counters = enableProfiling ? new MetadataCounters() : null;
        initializing = true;
        Array.Fill(memory, Zero);
        if (counters is { } c)
        {
            c.GlobalWrites += GlobalWords;
            c.DescriptorWrites += memory.Length - GlobalWords;
            c.InitializationWrites += memory.Length;
        }
        Set(Start, start); Set(End, endExclusive); Set(Capacity, capacity);
        if (capacity != 0)
        {
            Write(0, Free(start, capacity)); Set(Count, 1);
        }
        initializing = false;
    }

    // Each limb is a centered residue, independently of neighboring words.
    private static TritNumber Encode(long value, int width = 27)
    {
        if (value < 0 || value >= (width == 27 ? Radix : 1594323)) throw new ArgumentOutOfRangeException(nameof(value));
        Span<sbyte> digits = stackalloc sbyte[27];
        digits.Clear();
        for (int i = 0; i < width; i++)
        {
            long r = value % 3; value /= 3;
            if (r == 2) { digits[i] = -1; value++; }
            else digits[i] = (sbyte)r;
        }
        return TritNumber.FromLeastSignificantFirst(digits);
    }
    private static long Decode(TritNumber word)
    {
        long n = TernaryVmInteger.ToInt64(word);
        return n < 0 ? n + Radix : n;
    }
    private int Get(int slot) => checked((int)Decode(ReadWord(slot)));
    private void Set(int slot, int value)
    {
        WriteWord(slot, Encode(value));
        if (slot == Count && Counting is { } c)
            c.PeakActiveWords = Math.Max(c.PeakActiveWords, GlobalWords + 3 * value);
    }
    private long Counter(int slot)
    {
        var highWord = ReadWord(slot + 1);
        for (int i = 13; i < 27; i++)
            if (highWord.GetDigit(i) != 0) throw new InvalidOperationException("Invalid global counter high limb.");
        long high = TernaryVmInteger.ToInt64(highWord);
        if (high < 0) high += 1594323;
        return checked((long)((ulong)Decode(ReadWord(slot)) + (ulong)Radix * (ulong)high));
    }
    private void SetCounter(int slot, long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        WriteWord(slot, Encode(value % Radix));
        WriteWord(slot + 1, Encode(value / Radix, 13));
    }
    private static int Offset(int index) => GlobalWords + 3 * index;
    private PackedHeapDescriptor Read(int index)
    {
        int p = Offset(index);
        return new(ReadWord(p), ReadWord(p + 1), ReadWord(p + 2));
    }
    private HeapBlockSnapshot Block(int index) => PackedHeapDescriptorCodec.Unpack(Read(index));
    private void Write(int index, PackedHeapDescriptor descriptor)
    {
        int p = Offset(index);
        WriteWord(p, descriptor.Word0); WriteWord(p + 1, descriptor.Word1); WriteWord(p + 2, descriptor.Word2);
    }
    private static PackedHeapDescriptor Free(int address, int words) =>
        PackedHeapDescriptorCodec.Pack(new(address, words, HeapBlockState.Free, 0, 0));
    private void Insert(int index, int count, PackedHeapDescriptor descriptor)
    {
        Shift(Offset(index), Offset(index + 1), 3 * (count - index));
        Write(index, descriptor); Set(Count, count + 1);
    }
    private void Remove(int index, int count)
    {
        Shift(Offset(index + 1), Offset(index), 3 * (count - index - 1));
        Array.Fill(memory, Zero, Offset(count - 1), 3);
        if (Counting is { } c) { c.DescriptorWrites += 3; c.ClearedWords += 3; }
        Set(Count, count - 1);
    }

    private void Shift(int source, int destination, int words)
    {
        Array.Copy(memory, source, memory, destination, words);
        if (Counting is { } c)
        {
            c.DescriptorReads += words; c.DescriptorWrites += words;
            c.ShiftReads += words; c.ShiftWrites += words;
        }
    }

    public int ReservedMetadataWords => memory.Length;
    public int ActiveMetadataWords => GlobalWords + 3 * checked((int)Decode(memory[Count]));
    /// <summary>Detached diagnostic copy, including inactive zero-filled slots.</summary>
    public IReadOnlyList<TritNumber> MetadataSnapshot() => Array.AsReadOnly((TritNumber[])memory.Clone());

    public bool TryAllocate(int words, out HeapHandle handle, bool pinned = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        handle = default;
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            var free = Block(i);
            if (free.State != HeapBlockState.Free || free.Words < words) continue;
            long next = checked(Counter(Generation) + 1), total = checked(Counter(Allocations) + 1);
            int live = Get(Live) + words, peak = Math.Max(Get(Peak), live);
            var allocated = PackedHeapDescriptorCodec.Pack(new(free.Address, words,
                pinned ? HeapBlockState.Pinned : HeapBlockState.Managed, pinned ? 0 : 1, next));
            // Prepare both descriptors before changing the table.
            if (free.Words > words)
            {
                var suffix = Free(free.Address + words, free.Words - words);
                Insert(i + 1, count, suffix);
            }
            Write(i, allocated);
            SetCounter(Generation, next); SetCounter(Allocations, total);
            Set(Live, live); Set(Peak, peak);
            handle = new(free.Address, next); return true;
        }
        SetCounter(Failed, checked(Counter(Failed) + 1)); return false;
    }
    private int FindLive(HeapHandle handle)
    {
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            var b = Block(i);
            if (b.Address == handle.Address && b.State != HeapBlockState.Free && b.Generation == handle.Generation)
                return i;
        }
        throw new InvalidOperationException("Unknown or stale allocation handle.");
    }
    bool ITernaryHeapAllocator.ContainsLiveWord(long address) => ContainsLiveWord(address);
    bool ITernaryHeapAllocator.ContainsLiveSpan(long address, long words) => ContainsLiveSpan(address, words);

    internal bool ContainsLiveWord(long address)
    {
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            var b = Block(i);
            if (b.State != HeapBlockState.Free && address >= b.Address && address < b.Address + b.Words) return true;
        }
        return false;
    }
    internal bool ContainsLiveSpan(long address, long words)
    {
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            var b = Block(i);
            if (b.State != HeapBlockState.Free && b.Address == address && words >= 0 && words <= b.Words) return true;
        }
        return false;
    }
    public int GetSize(HeapHandle handle) => Block(FindLive(handle)).Words;
    public void Retain(HeapHandle handle)
    {
        int i = FindLive(handle); var packed = Read(i);
        if (PackedHeapDescriptorCodec.Unpack(packed).State == HeapBlockState.Managed)
            Write(i, PackedHeapDescriptorCodec.IncrementReferences(packed));
    }
    public bool Release(HeapHandle handle)
    {
        int i = FindLive(handle); var b = Block(i);
        if (b.State == HeapBlockState.Pinned) return false;
        if (b.References > 1)
        {
            Write(i, PackedHeapDescriptorCodec.WithReferences(Read(i), b.References - 1)); return false;
        }
        long reclaims = checked(Counter(Reclamations) + 1);
        long reclaimed = checked(Counter(Reclaimed) + b.Words);
        int count = Get(Count), live = Get(Live) - b.Words;
        int first = i, last = i, address = b.Address, words = b.Words;
        if (i > 0)
        {
            var left = Block(i - 1);
            if (left.State == HeapBlockState.Free) { first--; address = left.Address; words += left.Words; }
        }
        if (i + 1 < count)
        {
            var right = Block(i + 1);
            if (right.State == HeapBlockState.Free) { last++; words += right.Words; }
        }
        var merged = Free(address, words);
        Write(first, merged);
        // Remove left neighbor's former successor, then right, if present.
        for (int j = first; j < last; j++) { Remove(first + 1, count); count--; }
        Set(Live, live); SetCounter(Reclamations, reclaims); SetCounter(Reclaimed, reclaimed);
        return true;
    }
    public IReadOnlyList<HeapBlockSnapshot> Snapshot()
    {
        var result = new HeapBlockSnapshot[Get(Count)];
        for (int i = 0; i < result.Length; i++) result[i] = Block(i);
        return Array.AsReadOnly(result);
    }
    public HeapDiagnostics Diagnostics()
    {
        int count = Get(Count), free = 0, largest = 0, pinned = 0;
        for (int i = 0; i < count; i++)
        {
            var b = Block(i);
            if (b.State == HeapBlockState.Free) { free++; largest = Math.Max(largest, b.Words); }
            else if (b.State == HeapBlockState.Pinned) pinned += b.Words;
        }
        int capacity = Get(Capacity), live = Get(Live);
        return new(capacity, live, pinned, capacity - live, largest, count - free, free, Get(Peak),
            Counter(Allocations), Counter(Reclamations), Counter(Reclaimed), Counter(Failed));
    }
    public void ValidateInvariants()
    {
        int start = Get(Start), end = Get(End), capacity = Get(Capacity), count = Get(Count);
        if (start < 0 || end < start || end > TernaryVmMachine.RamWordCount || capacity != end - start ||
            memory.Length != GlobalWords + 3 * capacity || count < 0 || count > capacity)
            throw new InvalidOperationException("Metadata bounds invariant violated.");
        int cursor = start, live = 0, liveCount = 0;
        bool previousFree = false;
        long generation = Counter(Generation), allocations = Counter(Allocations), reclaims = Counter(Reclamations);
        _ = Counter(Reclaimed); _ = Counter(Failed);
        var identities = new HashSet<long>();
        for (int i = 0; i < count; i++)
        {
            var b = Block(i);
            if (b.Address != cursor || b.Words > end - cursor)
                throw new InvalidOperationException("Heap partition invariant violated.");
            bool free = b.State == HeapBlockState.Free;
            if (free && previousFree) throw new InvalidOperationException("Adjacent free blocks.");
            if (!free)
            {
                if (b.Generation > generation || !identities.Add(b.Generation))
                    throw new InvalidOperationException("Ownership invariant violated.");
                live += b.Words; liveCount++;
            }
            cursor += b.Words; previousFree = free;
        }
        if (cursor != end || live != Get(Live) || Get(Peak) < live || Get(Peak) > capacity ||
            allocations - reclaims != liveCount || generation != allocations)
            throw new InvalidOperationException("Heap accounting invariant violated.");
        for (int i = Offset(count); i < memory.Length; i++)
            if (!ReadWord(i).Equals(Zero)) throw new InvalidOperationException("Inactive slot is not zero.");
    }
}
