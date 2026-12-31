namespace Triad.TernaryVm;

/// <summary>Payload RAM for images 1–4. No mutable view escapes this class.
/// The machine owns trap selection and object validation. The allocator owns metadata.</summary>
internal sealed class LegacyVmMemory
{
    private const int Capacity = TernaryVmMachine.RamWordCount;
    private readonly TritNumber[] words = new TritNumber[Capacity];
    private readonly TernaryVmProfileCounters? profile;

    internal int ImageEnd { get; }
    internal int StackPointer { get; private set; } = Capacity;
    internal bool LegacyHeapWritten { get; private set; }
    internal Action? CountTextRead { get; }

    /// <summary>
    /// Initialize unified legacy RAM from an image, zero-fill unused words and connect
    /// optional word-transfer profiling.
    /// </summary>
    internal LegacyVmMemory(TernaryVmImage image, TritNumber zero, TernaryVmProfileCounters? profile)
    {
        this.profile = profile;
        if (profile is { } counters) CountTextRead = () => counters.MonitorReadWords++;
        ImageEnd = image.Words.Count;
        Array.Fill(words, zero);
        for (int i = 0; i < ImageEnd; i++) words[i] = image.Words[i];
    }

    // Image installation and detached diagnostics are outside the execution profile.
    internal IReadOnlyList<TritNumber> Snapshot() => Array.AsReadOnly((TritNumber[])words.Clone());

    /// <summary>
    /// Check whether an instruction PC lies in the loaded image, not merely in RAM.
    /// </summary>
    internal bool IsCode(long pc) => pc >= 0 && pc < ImageEnd;

    /// <summary>
    /// Fetch an instruction inside the image and update fetch/fault counters when enabled.
    /// </summary>
    internal bool TryFetch(int pc, out TritNumber instruction)
    {
        if (!IsCode(pc))
        {
            if (profile is not null) profile.FetchFaults++;
            instruction = null!;
            return false;
        }
        instruction = words[pc];
        if (profile is not null) profile.FetchWords++;
        return true;
    }

    /// <summary>
    /// Validate numeric guest access; managed mode protects code stores and restricts other
    /// traffic to active stack or live heap words.
    /// </summary>
    private bool GuestAllowed(long address, ITernaryHeapAllocator? heap, bool write)
    {
        if (address < 0 || address >= Capacity) return false;
        if (heap is null) return true;
        if (address < ImageEnd) return !write;
        // Preserve short-circuiting. Packed live-word checks themselves incur metadata traffic.
        return address >= StackPointer || heap.ContainsLiveWord(address);
    }

    /// <summary>
    /// Read a permitted numeric guest word and count successful guest traffic.
    /// </summary>
    internal bool TryLoad(long address, ITernaryHeapAllocator? heap, out TritNumber value)
    {
        if (!GuestAllowed(address, heap, write: false))
        {
            value = null!;
            return false;
        }
        value = words[(int)address];
        if (profile is not null) profile.GuestReadWords++;
        return true;
    }

    /// <summary>
    /// Write a permitted numeric guest word; track unmanaged heap use and successful guest
    /// traffic.
    /// </summary>
    internal bool TryStore(long address, ITernaryHeapAllocator? heap, TritNumber value)
    {
        if (!GuestAllowed(address, heap, write: true)) return false;
        if (heap is null && address >= ImageEnd && address < StackPointer)
            LegacyHeapWritten = true;
        words[(int)address] = value;
        if (profile is not null) profile.GuestWriteWords++;
        return true;
    }

    /// <summary>
    /// Adjust SP only within the supplied heap floor and RAM's exclusive top.
    /// </summary>
    internal bool TryAdjustStack(long adjustment, int floor)
    {
        if (adjustment < floor - StackPointer || adjustment > Capacity - StackPointer) return false;
        StackPointer += (int)adjustment;
        return true;
    }

    /// <summary>
    /// Validate a positive stack-relative span and resolve its absolute word address.
    /// </summary>
    internal bool TryStackSpan(long offset, int length, out int address)
    {
        address = 0;
        if (offset < 0 || length <= 0 || offset > Capacity - StackPointer - length) return false;
        address = StackPointer + (int)offset;
        return true;
    }

    /// <summary>
    /// Load an active stack slot and count the stack-specific read.
    /// </summary>
    internal bool TryLoadStack(long offset, out TritNumber value)
    {
        if (!TryStackSpan(offset, 1, out int address))
        {
            value = null!;
            return false;
        }
        value = words[address];
        if (profile is not null) profile.StackReadWords++;
        return true;
    }

    /// <summary>
    /// Store an active stack slot and count the stack-specific write.
    /// </summary>
    internal bool TryStoreStack(long offset, TritNumber value)
    {
        if (!TryStackSpan(offset, 1, out int address)) return false;
        words[address] = value;
        if (profile is not null) profile.StackWriteWords++;
        return true;
    }

    /// <summary>
    /// Verify a caller's heap span and end boundary, requiring allocator authority in managed
    /// mode.
    /// </summary>
    internal bool ValidHeapSpan(long address, long end, long count, ITernaryHeapAllocator? heap, int ceiling)
    {
        if (end < ImageEnd || end > StackPointer || address < ImageEnd || count < 0 || address > end - count)
            return false;
        return heap is null || (end == ceiling && heap.ContainsLiveSpan(address, count));
    }

    /// <summary>
    /// Check space for an unmanaged bump allocation at the supplied heap end and record
    /// legacy heap use.
    /// </summary>
    internal bool TryReserveLegacy(long end, int count, out int start)
    {
        start = 0;
        if (end < ImageEnd || count < 0 || end > StackPointer - count) return false;
        start = (int)end;
        LegacyHeapWritten = true;
        return true;
    }

    // Monitor callers first validate the full descriptor, allocator result or stack slot.
    // These physical range checks defend the backing store without repeating heap lookups.
    private Span<TritNumber> Range(int start, int count) => words.AsSpan(start, count);

    /// <summary>
    /// Read one prevalidated monitor word and charge monitor traffic.
    /// </summary>
    internal TritNumber MonitorRead(int address)
    {
        var value = words[address];
        if (profile is not null) profile.MonitorReadWords++;
        return value;
    }

    /// <summary>
    /// Store one prevalidated monitor word and charge monitor traffic.
    /// </summary>
    internal void MonitorWrite(int address, TritNumber value)
    {
        words[address] = value;
        if (profile is not null) profile.MonitorWriteWords++;
    }

    // Traversal calls CountTextRead per word actually visited, including repeated visits.
    internal ReadOnlySpan<TritNumber> TextPayload(int address, int length) => Range(address, length);

    /// <summary>
    /// Write an already validated payload span and count the actual monitor words written.
    /// </summary>
    internal void WritePayload(int address, ReadOnlySpan<TritNumber> source)
    {
        source.CopyTo(Range(address, source.Length));
        if (profile is not null) profile.MonitorWriteWords += source.Length;
    }

    /// <summary>
    /// Copy a complete checked payload range with overlap-safe span semantics, charging
    /// reads, writes and copy traffic.
    /// </summary>
    internal void CopyPayload(int source, int destination, int length)
    {
        // Validate both complete ranges before touching the first destination word.
        var from = Range(source, length);
        var to = Range(destination, length);
        from.CopyTo(to);
        if (profile is null) return;
        profile.MonitorReadWords += length;
        profile.MonitorWriteWords += length;
        profile.CopyPayloadWords += length;
    }

    /// <summary>
    /// Fill a validated extent with its initial word and charge initialization traffic.
    /// </summary>
    internal void InitializeWords(int address, int length, TritNumber value)
    {
        Range(address, length).Fill(value);
        if (profile is null) return;
        profile.MonitorWriteWords += length;
        profile.InitializationWords += length;
    }

    /// <summary>
    /// Clear a reclaimed extent and count reclamation and monitor writes.
    /// </summary>
    internal void ReclaimWords(int address, int length, TritNumber zero)
    {
        Range(address, length).Fill(zero);
        if (profile is null) return;
        profile.MonitorWriteWords += length;
        profile.ReclamationWords += length;
    }
}
