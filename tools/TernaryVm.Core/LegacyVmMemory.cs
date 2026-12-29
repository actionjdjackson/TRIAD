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

    internal bool IsCode(long pc) => pc >= 0 && pc < ImageEnd;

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

    private bool GuestAllowed(long address, ITernaryHeapAllocator? heap, bool write)
    {
        if (address < 0 || address >= Capacity) return false;
        if (heap is null) return true;
        if (address < ImageEnd) return !write;
        // Preserve short-circuiting. Packed live-word checks themselves incur metadata traffic.
        return address >= StackPointer || heap.ContainsLiveWord(address);
    }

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

    internal bool TryStore(long address, ITernaryHeapAllocator? heap, TritNumber value)
    {
        if (!GuestAllowed(address, heap, write: true)) return false;
        if (heap is null && address >= ImageEnd && address < StackPointer)
            LegacyHeapWritten = true;
        words[(int)address] = value;
        if (profile is not null) profile.GuestWriteWords++;
        return true;
    }

    internal bool TryAdjustStack(long adjustment, int floor)
    {
        if (adjustment < floor - StackPointer || adjustment > Capacity - StackPointer) return false;
        StackPointer += (int)adjustment;
        return true;
    }

    internal bool TryStackSpan(long offset, int length, out int address)
    {
        address = 0;
        if (offset < 0 || length <= 0 || offset > Capacity - StackPointer - length) return false;
        address = StackPointer + (int)offset;
        return true;
    }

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

    internal bool TryStoreStack(long offset, TritNumber value)
    {
        if (!TryStackSpan(offset, 1, out int address)) return false;
        words[address] = value;
        if (profile is not null) profile.StackWriteWords++;
        return true;
    }

    internal bool ValidHeapSpan(long address, long end, long count, ITernaryHeapAllocator? heap, int ceiling)
    {
        if (end < ImageEnd || end > StackPointer || address < ImageEnd || count < 0 || address > end - count)
            return false;
        return heap is null || (end == ceiling && heap.ContainsLiveSpan(address, count));
    }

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

    internal TritNumber MonitorRead(int address)
    {
        var value = words[address];
        if (profile is not null) profile.MonitorReadWords++;
        return value;
    }

    internal void MonitorWrite(int address, TritNumber value)
    {
        words[address] = value;
        if (profile is not null) profile.MonitorWriteWords++;
    }

    // Traversal calls CountTextRead per word actually visited, including repeated visits.
    internal ReadOnlySpan<TritNumber> TextPayload(int address, int length) => Range(address, length);

    internal void WritePayload(int address, ReadOnlySpan<TritNumber> source)
    {
        source.CopyTo(Range(address, source.Length));
        if (profile is not null) profile.MonitorWriteWords += source.Length;
    }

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

    internal void InitializeWords(int address, int length, TritNumber value)
    {
        Range(address, length).Fill(value);
        if (profile is null) return;
        profile.MonitorWriteWords += length;
        profile.InitializationWords += length;
    }

    internal void ReclaimWords(int address, int length, TritNumber zero)
    {
        Range(address, length).Fill(zero);
        if (profile is null) return;
        profile.MonitorWriteWords += length;
        profile.ReclamationWords += length;
    }
}
