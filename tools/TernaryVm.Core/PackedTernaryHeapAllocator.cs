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
    /// <summary>
    /// Current optional ALU counter sink; null during unprofiled execution or host-only
    /// inspection.
    /// </summary>
    private PackedHeapAluCounters? Alu => inspecting ? null : activeAlu;
    /// <summary>
    /// Names the non-nested allocator operation boundaries used for profiling.
    /// </summary>
    private enum Operation { Initialize, Allocate, Size, Retain, Release, LiveWord, LiveSpan, Diagnostics, Snapshot, Validate }
    /// <summary>
    /// Accumulates metadata reads, writes, calls and modeled ALU work for one operation.
    /// </summary>
    private sealed class OperationCounters { public long Calls, Reads, Writes; public readonly PackedHeapAluCounters Alu = new(); }
    /// <summary>
    /// Scopes an operation's profiling deltas and restores the previous ALU counter target.
    /// </summary>
    private readonly struct OperationScope : IDisposable
    {
        private readonly PackedTernaryHeapAllocator owner;
        private readonly OperationCounters? target;
        private readonly long reads, writes;
        private readonly PackedHeapAluCounters? previousAlu;
        /// <summary>
        /// Capture starting traffic counts and activate the selected operation's ALU
        /// counters.
        /// </summary>
        /// <param name="owner">Allocator whose profiling context is scoped.</param>
        /// <param name="kind">Public operation category to receive attempted-call and work deltas.</param>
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
        /// <summary>
        /// Restore the prior counter target and attribute traffic deltas to the scoped
        /// operation.
        /// </summary>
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
    /// <summary>
    /// Start the nonnested profiling boundary used by public allocator operations.
    /// </summary>
    /// <param name="kind">Operation category for subsequent traffic and ALU work.</param>
    /// <returns>Disposable scope that restores the previous sink and records transfer deltas.</returns>
    private OperationScope Begin(Operation kind) => new(this, kind);
    /// <summary>
    /// Active metadata traffic counter set, suppressed during host inspection and null when
    /// profiling is disabled.
    /// </summary>
    private MetadataCounters? Counting => inspecting ? null : counters;

    /// <summary>
    /// Stores mutable global and per-operation metadata traffic, algorithm and peak-usage
    /// counters.
    /// </summary>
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

    /// <summary>
    /// Detached cumulative protected word traffic and occupancy report, or null if profiling is
    /// disabled; inspection does not charge metadata reads.
    /// </summary>
    public PackedHeapMemoryProfile? MemoryProfile => counters is { } c
        ? new(c.GlobalReads, c.GlobalWrites, c.DescriptorReads, c.DescriptorWrites,
            c.ShiftReads, c.ShiftWrites, c.ClearedWords, c.InitializationWrites,
            ActiveMetadataWords, c.PeakActiveWords, ReservedMetadataWords) : null;

    /// <summary>
    /// Detached search, mutation and exclusive operation-traffic report, or null if profiling
    /// is disabled.
    /// </summary>
    public PackedHeapAlgorithmProfile? AlgorithmProfile => counters is { } c
        ? new(c.FirstFitIterations, c.HandleLookupIterations, c.LiveWordIterations, c.LiveSpanIterations,
            c.DiagnosticIterations, c.SnapshotIterations, c.ValidationIterations, c.GenerationComparisons,
            c.Splits, c.MergeLeft, c.MergeRight, c.ReferenceUpdates, c.ShiftedDescriptors,
            Array.AsReadOnly(Enum.GetValues<Operation>().Select(op =>
            {
                var entry = c.Operations[(int)op];
                return new PackedHeapOperationProfile(op.ToString().ToLowerInvariant(), entry.Calls, entry.Reads, entry.Writes);
            }).ToArray())) : null;

    /// <summary>
    /// Detached logical ALU work per operation and its componentwise total, or null if
    /// profiling is disabled; not a cycle estimate.
    /// </summary>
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

    /// <summary>
    /// Execute host-only inspection without charging it to the modeled allocator workload.
    /// </summary>
    /// <param name="action">Host inspection delegate to invoke while counters are suppressed; intended for observational queries.</param>
    /// <typeparam name="T">Type of the delegate's result.</typeparam>
    /// <returns>Result returned by the delegate; the previous inspection state is restored even if it throws.</returns>
    internal T Inspect<T>(Func<T> action)
    {
        bool previous = inspecting;
        inspecting = true;
        try { return action(); }
        finally { inspecting = previous; }
    }

    /// <summary>
    /// Read a protected metadata word and account for global or descriptor traffic.
    /// </summary>
    /// <param name="slot">Zero-based protected word index, with the first sixteen slots global.</param>
    /// <returns>Stored immutable 27-trit metadata word.</returns>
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
    /// <summary>
    /// Write a protected metadata word and account for its category and initialization
    /// traffic.
    /// </summary>
    /// <param name="slot">Zero-based protected word index.</param>
    /// <param name="value">Encoded metadata word to store; internal callers supply canonical words.</param>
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

    /// <summary>
    /// Initialize the packed metadata arena, free extent and optional counters for the
    /// specified legacy heap range.
    /// </summary>
    /// <param name="start">Inclusive first payload word address.</param>
    /// <param name="endExclusive">Exclusive payload boundary, allowing an empty interval.</param>
    /// <param name="enableProfiling">Enable optional logical traffic, algorithm and ALU profiling, including initialization.</param>
    /// <exception cref="ArgumentOutOfRangeException">Heap interval is invalid or extends beyond legacy RAM.</exception>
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
    /// <summary>
    /// Encode an unsigned global limb into a padded 27-trit metadata word using a centered
    /// residue.
    /// </summary>
    /// <param name="value">Unsigned value smaller than the selected radix.</param>
    /// <param name="width">Semantic limb width, 27 for a full limb or 13 for a high counter limb.</param>
    /// <returns>27-trit word with the requested centered digits and zero padding above the limb.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Value does not fit the selected radix.</exception>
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
    /// <summary>
    /// Convert a balanced-ternary metadata word to its signed host value.
    /// </summary>
    /// <param name="word">Full-width centered metadata limb.</param>
    /// <returns>Unsigned 27-trit residue restored by adding the radix to a negative signed value.</returns>
    /// <remarks>The signed conversion is an intermediate; the returned value is unsigned.</remarks>
    private static long Decode(TritNumber word)
    {
        long n = TernaryVmInteger.ToInt64(word);
        return n < 0 ? n + Radix : n;
    }
    /// <summary>
    /// Decode an unsigned counter limb from its centered representation and account for ALU
    /// work.
    /// </summary>
    /// <param name="word">Padded metadata word containing a centered unsigned limb.</param>
    /// <param name="width">Semantic limb width, 27 or 13, used for conversion and work accounting.</param>
    /// <returns>Unsigned limb value as Int64.</returns>
    private long DecodeLimb(TritNumber word, int width)
    {
        long result = width == 27 ? Decode(word) : TernaryVmInteger.ToInt64(word);
        if (width == 13 && result < 0) result += 1594323;
        if (Alu is { } c) { c.LimbDecodes++; c.DecodedTrits += width; }
        return result;
    }
    /// <summary>
    /// Read a global metadata integer.
    /// </summary>
    /// <param name="slot">Global metadata slot containing a narrow unsigned integer.</param>
    /// <returns>Decoded value checked to fit Int32.</returns>
    /// <exception cref="OverflowException">Decoded metadata exceeds Int32.MaxValue.</exception>
    private int Get(int slot) => checked((int)DecodeLimb(ReadWord(slot), 27));
    /// <summary>
    /// Store a global metadata integer.
    /// </summary>
    /// <param name="slot">Global metadata slot to replace.</param>
    /// <param name="value">Nonnegative narrow metadata value; setting the active descriptor count also updates profiled peak occupancy.</param>
    private void Set(int slot, int value)
    {
        WriteWord(slot, Encode(value));
        if (slot == Count && Counting is { } c)
            c.PeakActiveWords = Math.Max(c.PeakActiveWords, GlobalWords + 3 * value);
    }
    /// <summary>
    /// Decode a wide counter from its global metadata limbs.
    /// </summary>
    /// <param name="slot">Global slot containing the full-width low limb; high limb follows it.</param>
    /// <returns>Nonnegative Int64 counter reconstructed from independently decoded unsigned limbs.</returns>
    /// <exception cref="InvalidOperationException">High limb contains nonzero padding.</exception>
    /// <exception cref="OverflowException">Reconstructed counter exceeds Int64.MaxValue.</exception>
    private long Counter(int slot)
    {
        var highWord = ReadWord(slot + 1);
        for (int i = 13; i < 27; i++)
            if (highWord.GetDigit(i) != 0) throw new InvalidOperationException("Invalid global counter high limb.");
        long high = DecodeLimb(highWord, 13);
        return checked((long)((ulong)DecodeLimb(ReadWord(slot), 27) + (ulong)Radix * (ulong)high));
    }
    /// <summary>
    /// Add a checked increment to a stored wide counter and return the new value.
    /// </summary>
    /// <param name="slot">Low-limb global slot of the selected wide counter.</param>
    /// <param name="increment">Signed adjustment supplied by the internal accounting operation.</param>
    /// <returns>Checked sum, not stored until the caller commits it.</returns>
    /// <exception cref="OverflowException">Counter decoding or addition exceeds Int64.</exception>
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
    /// <summary>
    /// Encode a wide counter into the reserved global metadata limbs.
    /// </summary>
    /// <param name="slot">Global low-limb slot; the following word receives the high limb.</param>
    /// <param name="value">Nonnegative Int64 accounting value.</param>
    /// <exception cref="ArgumentOutOfRangeException">Value is negative.</exception>
    private void SetCounter(int slot, long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        WriteWord(slot, Encode(value % Radix));
        WriteWord(slot + 1, Encode(value / Radix, 13));
    }
    /// <summary>
    /// Compute the metadata word offset of a three-word block descriptor.
    /// </summary>
    /// <param name="index">Zero-based descriptor table index.</param>
    /// <returns>Starting protected word index after the sixteen global slots.</returns>
    private static int Offset(int index) => GlobalWords + 3 * index;
    /// <summary>
    /// Read a descriptor's three packed metadata words.
    /// </summary>
    /// <param name="index">Zero-based descriptor table index.</param>
    /// <returns>Three stored words in metadata address order, not decoded or validated.</returns>
    private PackedHeapDescriptor Read(int index)
    {
        int p = Offset(index);
        return new(ReadWord(p), ReadWord(p + 1), ReadWord(p + 2));
    }
    /// <summary>
    /// Decode and validate the descriptor at the given block index.
    /// </summary>
    /// <param name="index">Zero-based active descriptor index.</param>
    /// <returns>Canonical logical block reconstructed from the stored words.</returns>
    /// <exception cref="FormatException">Descriptor words are malformed.</exception>
    private HeapBlockSnapshot Block(int index) => PackedHeapDescriptorCodec.Unpack(Read(index), Alu);
    /// <summary>
    /// Write a complete packed descriptor at the given metadata index.
    /// </summary>
    /// <param name="index">Zero-based descriptor table index.</param>
    /// <param name="descriptor">Complete encoded replacement, validated by the caller before writing.</param>
    private void Write(int index, PackedHeapDescriptor descriptor)
    {
        int p = Offset(index);
        WriteWord(p, descriptor.Word0); WriteWord(p + 1, descriptor.Word1); WriteWord(p + 2, descriptor.Word2);
    }
    /// <summary>
    /// Construct a canonical free-block descriptor for the specified extent.
    /// </summary>
    /// <param name="address">First word of the free extent.</param>
    /// <param name="words">Positive length of the free extent in words.</param>
    /// <returns>Canonical free descriptor with zero ownership count and generation.</returns>
    private PackedHeapDescriptor Free(int address, int words) =>
        PackedHeapDescriptorCodec.Pack(new(address, words, HeapBlockState.Free, 0, 0), Alu);
    /// <summary>
    /// Insert a descriptor into the ordered table, shifting later metadata to make room.
    /// </summary>
    /// <param name="index">Index at which to insert the new descriptor.</param>
    /// <param name="count">Number of active descriptors before insertion.</param>
    /// <param name="descriptor">Canonical descriptor to insert; caller ensures spare capacity and correct ordering.</param>
    private void Insert(int index, int count, PackedHeapDescriptor descriptor)
    {
        Shift(Offset(index), Offset(index + 1), 3 * (count - index));
        Write(index, descriptor); Set(Count, count + 1);
    }
    /// <summary>
    /// Remove a descriptor from the ordered table, compacting remaining metadata.
    /// </summary>
    /// <param name="index">Active index of the descriptor to remove.</param>
    /// <param name="count">Number of active descriptors before removal; the vacated last slot is cleared.</param>
    private void Remove(int index, int count)
    {
        Shift(Offset(index + 1), Offset(index), 3 * (count - index - 1));
        Array.Fill(memory, Zero, Offset(count - 1), 3);
        if (Counting is { } c) { c.DescriptorWrites += 3; c.ClearedWords += 3; }
        Set(Count, count - 1);
    }

    /// <summary>
    /// Move metadata words with overlap-safe ordering and track shift traffic.
    /// </summary>
    /// <param name="source">Starting protected metadata word index.</param>
    /// <param name="destination">Destination metadata word index, possibly overlapping source.</param>
    /// <param name="words">Number of words to move, a multiple of three for table shifts.</param>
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

    /// <summary>
    /// Total reserved protected metadata words, sixteen plus three per possible payload extent;
    /// not guest RAM.
    /// </summary>
    public int ReservedMetadataWords => memory.Length;
    /// <summary>
    /// Current protected word occupancy, sixteen plus three per active descriptor, read without
    /// charging the profiler.
    /// </summary>
    public int ActiveMetadataWords => GlobalWords + 3 * checked((int)Decode(memory[Count]));
    /// <summary>Detached diagnostic copy, including inactive zero-filled slots.</summary>
    /// <returns>Read-only copy of the entire reserved metadata array in address order, without recording transfer work.</returns>
    public IReadOnlyList<TritNumber> MetadataSnapshot() => Array.AsReadOnly((TritNumber[])memory.Clone());

    /// <summary>
    /// Find a first-fit extent, split if necessary and allocate a fresh generation-bearing
    /// handle.
    /// </summary>
    /// <param name="words">Positive contiguous payload word count.</param>
    /// <param name="handle">Receives the fresh allocation identity, or default when no extent fits.</param>
    /// <param name="pinned">True to create a pinned extent with zero tracked owners, otherwise one managed owner.</param>
    /// <returns>True after an allocation succeeds; false when no free extent fits, recording the failed request. Does not initialize guest payload.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Requested length is nonpositive.</exception>
    /// <exception cref="OverflowException">Generation, allocation or failure accounting exceeds Int64.</exception>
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
    /// <summary>
    /// Locate and validate a live block with the handle's address and generation.
    /// </summary>
    /// <param name="handle">Exact candidate base and generation.</param>
    /// <returns>Zero-based active descriptor index of the matching live extent.</returns>
    /// <exception cref="InvalidOperationException">No live allocation matches this identity.</exception>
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
    /// <summary>
    /// Implement the allocator interface's one-word authority query.
    /// </summary>
    /// <param name="address">Candidate word address, including interior addresses.</param>
    /// <returns>True if a managed or pinned extent contains the address.</returns>
    bool ITernaryHeapAllocator.ContainsLiveWord(long address) => ContainsLiveWord(address);
    /// <summary>
    /// Implement the allocator interface's contiguous live-span authority query.
    /// </summary>
    /// <param name="address">Candidate exact allocation base.</param>
    /// <param name="words">Requested nonnegative length in words, including zero.</param>
    /// <returns>True if a live extent begins at this address and covers the count.</returns>
    bool ITernaryHeapAllocator.ContainsLiveSpan(long address, long words) => ContainsLiveSpan(address, words);

    /// <summary>
    /// Check whether a word lies inside any live allocated or pinned extent.
    /// </summary>
    /// <param name="address">Candidate numeric word address.</param>
    /// <returns>True for a word inside any managed or pinned extent; the scan is charged when profiling.</returns>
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
    /// <summary>
    /// Check whether the entire span lies inside one live allocated or pinned extent.
    /// </summary>
    /// <param name="address">Candidate exact base of one live extent.</param>
    /// <param name="words">Requested nonnegative word span, including an empty span.</param>
    /// <returns>True only if an allocated or pinned extent starts there and covers the count.</returns>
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
    /// <summary>
    /// Return the extent length for a validated live handle.
    /// </summary>
    /// <param name="handle">Exact live allocation identity.</param>
    /// <returns>Decoded extent length in words.</returns>
    /// <exception cref="InvalidOperationException">Unknown or stale handle.</exception>
    public int GetSize(HeapHandle handle)
    {
        using var scope = Begin(Operation.Size);
        return Block(FindLive(handle)).Words;
    }
    /// <summary>
    /// Increase a managed block's reference count according to the lifetime rules.
    /// </summary>
    /// <param name="handle">Exact live allocation identity; pinned blocks are validated but unchanged.</param>
    /// <exception cref="InvalidOperationException">Unknown or stale handle.</exception>
    /// <exception cref="OverflowException">Managed reference count would exceed Int32.MaxValue.</exception>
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
    /// <summary>
    /// Release a handle, coalescing adjacent free blocks when the final managed owner is
    /// removed.
    /// </summary>
    /// <param name="handle">Exact live identity whose owner is being released.</param>
    /// <returns>True only after final managed reclamation; false for pinned blocks or remaining owners. Caller handles payload clearing.</returns>
    /// <exception cref="InvalidOperationException">Unknown or stale handle.</exception>
    /// <exception cref="OverflowException">Cumulative reclamation arithmetic exceeds Int64.</exception>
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
    /// <summary>
    /// Decode the current ordered extent partition into detached inspection records.
    /// </summary>
    /// <returns>Read-only logical records in ascending extent order; active metadata reads count unless inside Inspect.</returns>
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
    /// <summary>
    /// Compute heap capacity, live and free space, fragmentation and lifetime statistics from
    /// metadata.
    /// </summary>
    /// <returns>Current logical heap statistics and cumulative lifetime counts; metadata traffic is profiled unless inspecting.</returns>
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
    /// <summary>
    /// Verify descriptor canonicality, ordered extent coverage, ownership and accounting
    /// invariants.
    /// </summary>
    /// <exception cref="InvalidOperationException">Bounds, partition, identity, accounting or inactive-slot invariants fail.</exception>
    /// <exception cref="FormatException">An active packed descriptor is malformed.</exception>
    /// <exception cref="OverflowException">Decoded global state exceeds its semantic host integer range.</exception>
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
