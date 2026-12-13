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
    private PackedHeapAluCounters? activeAlu;
    private PackedHeapAluCounters? Alu => inspecting ? null : activeAlu;
    private enum Operation { Initialize, Allocate, Size, Retain, Release, LiveWord, LiveSpan, Diagnostics, Snapshot, Validate }
    private sealed class OperationCounters { public long Calls, Reads, Writes; public readonly PackedHeapAluCounters Alu = new(); }
    private readonly struct OperationScope : IDisposable
    {
        private readonly PackedTernaryHeapAllocator owner;
        private readonly OperationCounters? target;
        private readonly long reads, writes;
        private readonly PackedHeapAluCounters? previousAlu;
        public OperationScope(PackedTernaryHeapAllocator owner, Operation kind)
        {
            this.owner = owner;
            var c = owner.Counting;
            target = c?.Operations[(int)kind];
            previousAlu = owner.activeAlu;
            owner.activeAlu = target?.Alu;
            reads = c is null ? 0 : c.GlobalReads + c.DescriptorReads;
            writes = c is null ? 0 : c.GlobalWrites + c.DescriptorWrites;
            if (target is not null) target.Calls++;
        }
        public void Dispose()
        {
            owner.activeAlu = previousAlu;
            if (target is not null && owner.Counting is { } c)
            {
                target.Reads += c.GlobalReads + c.DescriptorReads - reads;
                target.Writes += c.GlobalWrites + c.DescriptorWrites - writes;
            }
        }
    }
    // Public operation boundaries are non-nested; helpers do not open scopes.
    private OperationScope Begin(Operation kind) => new(this, kind);
    private MetadataCounters? Counting => inspecting ? null : counters;

    private sealed class MetadataCounters
    {
        public long GlobalReads, GlobalWrites, DescriptorReads, DescriptorWrites;
        public long ShiftReads, ShiftWrites, ClearedWords, InitializationWrites;
        public int PeakActiveWords = GlobalWords;
        public long FirstFitIterations, HandleLookupIterations, LiveWordIterations, LiveSpanIterations;
        public long DiagnosticIterations, SnapshotIterations, ValidationIterations, GenerationComparisons;
        public long Splits, MergeLeft, MergeRight, ReferenceUpdates, ShiftedDescriptors;
        public readonly OperationCounters[] Operations = Enum.GetValues<Operation>().Select(_ => new OperationCounters()).ToArray();
    }

    public PackedHeapMemoryProfile? MemoryProfile => counters is { } c
        ? new(c.GlobalReads, c.GlobalWrites, c.DescriptorReads, c.DescriptorWrites,
            c.ShiftReads, c.ShiftWrites, c.ClearedWords, c.InitializationWrites,
            ActiveMetadataWords, c.PeakActiveWords, ReservedMetadataWords) : null;

    public PackedHeapAlgorithmProfile? AlgorithmProfile => counters is { } c
        ? new(c.FirstFitIterations, c.HandleLookupIterations, c.LiveWordIterations, c.LiveSpanIterations,
            c.DiagnosticIterations, c.SnapshotIterations, c.ValidationIterations, c.GenerationComparisons,
            c.Splits, c.MergeLeft, c.MergeRight, c.ReferenceUpdates, c.ShiftedDescriptors,
            Array.AsReadOnly(Enum.GetValues<Operation>().Select(op =>
            {
                var entry = c.Operations[(int)op];
                return new PackedHeapOperationProfile(op.ToString().ToLowerInvariant(), entry.Calls, entry.Reads, entry.Writes);
            }).ToArray())) : null;

    public PackedHeapAluProfile? AluProfile
    {
        get
        {
            if (counters is not { } c) return null;
            var total = new PackedHeapAluCounters();
            var operations = Enum.GetValues<Operation>().Select(op =>
            {
                var work = c.Operations[(int)op].Alu;
                total.Add(work);
                return new PackedHeapAluOperationProfile(op.ToString().ToLowerInvariant(), work.Snapshot());
            }).ToArray();
            return new(total.Snapshot(), Array.AsReadOnly(operations));
        }
    }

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
        using var scope = Begin(Operation.Initialize);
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
    private TritNumber Encode(long value, int width = 27)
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
        var result = TritNumber.FromLeastSignificantFirst(digits);
        if (Alu is { } c) { c.LimbEncodes++; c.EncodedTrits += width; }
        return result;
    }
    private static long Decode(TritNumber word)
    {
        long n = TernaryVmInteger.ToInt64(word);
        return n < 0 ? n + Radix : n;
    }
    private long DecodeLimb(TritNumber word, int width)
    {
        long result = width == 27 ? Decode(word) : TernaryVmInteger.ToInt64(word);
        if (width == 13 && result < 0) result += 1594323;
        if (Alu is { } c) { c.LimbDecodes++; c.DecodedTrits += width; }
        return result;
    }
    private int Get(int slot) => checked((int)DecodeLimb(ReadWord(slot), 27));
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
        long high = DecodeLimb(highWord, 13);
        return checked((long)((ulong)DecodeLimb(ReadWord(slot), 27) + (ulong)Radix * (ulong)high));
    }
    private long AddCounter(int slot, long increment)
    {
        long result = checked(Counter(slot) + increment);
        if (Alu is { } c)
        {
            if (slot == Generation) c.GenerationArithmetic++;
            else c.CounterArithmetic++;
        }
        return result;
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
    private HeapBlockSnapshot Block(int index) => PackedHeapDescriptorCodec.Unpack(Read(index), Alu);
    private void Write(int index, PackedHeapDescriptor descriptor)
    {
        int p = Offset(index);
        WriteWord(p, descriptor.Word0); WriteWord(p + 1, descriptor.Word1); WriteWord(p + 2, descriptor.Word2);
    }
    private PackedHeapDescriptor Free(int address, int words) =>
        PackedHeapDescriptorCodec.Pack(new(address, words, HeapBlockState.Free, 0, 0), Alu);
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
            c.ShiftedDescriptors += words / 3;
        }
    }

    public int ReservedMetadataWords => memory.Length;
    public int ActiveMetadataWords => GlobalWords + 3 * checked((int)Decode(memory[Count]));
    /// <summary>Detached diagnostic copy, including inactive zero-filled slots.</summary>
    public IReadOnlyList<TritNumber> MetadataSnapshot() => Array.AsReadOnly((TritNumber[])memory.Clone());

    public bool TryAllocate(int words, out HeapHandle handle, bool pinned = false)
    {
        using var scope = Begin(Operation.Allocate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(words);
        handle = default;
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            if (Counting is { } iteration) iteration.FirstFitIterations++;
            var free = Block(i);
            if (free.State != HeapBlockState.Free || free.Words < words) continue;
            long next = AddCounter(Generation, 1), total = AddCounter(Allocations, 1);
            int live = Get(Live) + words, peak = Math.Max(Get(Peak), live);
            var allocated = PackedHeapDescriptorCodec.Pack(new(free.Address, words,
                pinned ? HeapBlockState.Pinned : HeapBlockState.Managed, pinned ? 0 : 1, next), Alu);
            // Prepare both descriptors before changing the table.
            if (free.Words > words)
            {
                var suffix = Free(free.Address + words, free.Words - words);
                Insert(i + 1, count, suffix);
                if (Counting is { } split) split.Splits++;
            }
            Write(i, allocated);
            SetCounter(Generation, next); SetCounter(Allocations, total);
            Set(Live, live); Set(Peak, peak);
            handle = new(free.Address, next); return true;
        }
        SetCounter(Failed, AddCounter(Failed, 1)); return false;
    }
    private int FindLive(HeapHandle handle)
    {
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            if (Counting is { } iteration) iteration.HandleLookupIterations++;
            var b = Block(i);
            if (b.Address == handle.Address && b.State != HeapBlockState.Free)
            {
                if (Counting is { } comparison) comparison.GenerationComparisons++;
                if (b.Generation == handle.Generation) return i;
            }
        }
        throw new InvalidOperationException("Unknown or stale allocation handle.");
    }
    bool ITernaryHeapAllocator.ContainsLiveWord(long address) => ContainsLiveWord(address);
    bool ITernaryHeapAllocator.ContainsLiveSpan(long address, long words) => ContainsLiveSpan(address, words);

    internal bool ContainsLiveWord(long address)
    {
        using var scope = Begin(Operation.LiveWord);
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            if (Counting is { } iteration) iteration.LiveWordIterations++;
            var b = Block(i);
            if (b.State != HeapBlockState.Free && address >= b.Address && address < b.Address + b.Words) return true;
        }
        return false;
    }
    internal bool ContainsLiveSpan(long address, long words)
    {
        using var scope = Begin(Operation.LiveSpan);
        int count = Get(Count);
        for (int i = 0; i < count; i++)
        {
            if (Counting is { } iteration) iteration.LiveSpanIterations++;
            var b = Block(i);
            if (b.State != HeapBlockState.Free && b.Address == address && words >= 0 && words <= b.Words) return true;
        }
        return false;
    }
    public int GetSize(HeapHandle handle)
    {
        using var scope = Begin(Operation.Size);
        return Block(FindLive(handle)).Words;
    }
    public void Retain(HeapHandle handle)
    {
        using var scope = Begin(Operation.Retain);
        int i = FindLive(handle); var packed = Read(i);
        if (PackedHeapDescriptorCodec.Unpack(packed, Alu).State == HeapBlockState.Managed)
        {
            Write(i, PackedHeapDescriptorCodec.IncrementReferences(packed, Alu));
            if (Counting is { } update) update.ReferenceUpdates++;
        }
    }
    public bool Release(HeapHandle handle)
    {
        using var scope = Begin(Operation.Release);
        int i = FindLive(handle); var b = Block(i);
        if (b.State == HeapBlockState.Pinned) return false;
        if (b.References > 1)
        {
            int references = b.References - 1;
            if (Alu is { } arithmetic) arithmetic.ReferenceArithmetic++;
            Write(i, PackedHeapDescriptorCodec.WithReferences(Read(i), references, Alu));
            if (Counting is { } update) update.ReferenceUpdates++;
            return false;
        }
        long reclaims = AddCounter(Reclamations, 1);
        long reclaimed = AddCounter(Reclaimed, b.Words);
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
        if (Counting is { } mergedCounters)
        {
            if (first < i) mergedCounters.MergeLeft++;
            if (last > i) mergedCounters.MergeRight++;
        }
        return true;
    }
    public IReadOnlyList<HeapBlockSnapshot> Snapshot()
    {
        using var scope = Begin(Operation.Snapshot);
        var result = new HeapBlockSnapshot[Get(Count)];
        for (int i = 0; i < result.Length; i++)
        {
            if (Counting is { } iteration) iteration.SnapshotIterations++;
            result[i] = Block(i);
        }
        return Array.AsReadOnly(result);
    }
    public HeapDiagnostics Diagnostics()
    {
        using var scope = Begin(Operation.Diagnostics);
        int count = Get(Count), free = 0, largest = 0, pinned = 0;
        for (int i = 0; i < count; i++)
        {
            if (Counting is { } iteration) iteration.DiagnosticIterations++;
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
        using var scope = Begin(Operation.Validate);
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
            if (Counting is { } iteration) iteration.ValidationIterations++;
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
