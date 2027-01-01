namespace Triad.TernaryVm;

/// <summary>Payload RAM for images 1–4. No mutable view escapes this class.
/// The machine owns trap selection and object validation. The allocator owns metadata.</summary>
internal sealed class LegacyVmMemory
{
    private const int Capacity = TernaryVmMachine.RamWordCount;
    private readonly TritNumber[] words = new TritNumber[Capacity];
    private readonly TernaryVmProfileCounters? profile;

    /// <summary>
    /// Exclusive end of code installed in unified legacy RAM.
    /// </summary>
    internal int ImageEnd { get; }
    /// <summary>
    /// Current low address of the active stack; starts at exclusive RAM top.
    /// </summary>
    internal int StackPointer { get; private set; } = Capacity;
    /// <summary>
    /// Whether unmanaged heap traffic or reservation has occurred, preventing late managed
    /// initialization.
    /// </summary>
    internal bool LegacyHeapWritten { get; private set; }
    /// <summary>
    /// Optional callback counting one monitor text-word visit when profiling is enabled.
    /// </summary>
    internal Action? CountTextRead { get; }

    /// <summary>
    /// Initialize unified legacy RAM from an image, zero-fill unused words and connect
    /// optional word-transfer profiling.
    /// </summary>
    /// <param name="image">Legacy image to copy into RAM from address zero.</param>
    /// <param name="zero">Canonical 27-trit zero used for unused RAM cells.</param>
    /// <param name="profile">Optional shared execution counters; image installation is excluded.</param>
    internal LegacyVmMemory(TernaryVmImage image, TritNumber zero, TernaryVmProfileCounters? profile)
    {
        this.profile = profile;
        if (profile is { } counters) CountTextRead = () => counters.MonitorReadWords++;
        ImageEnd = image.Words.Count;
        Array.Fill(words, zero);
        for (int i = 0; i < ImageEnd; i++) words[i] = image.Words[i];
    }

    // Image installation and detached diagnostics are outside the execution profile.
    /// <summary>
    /// Return detached read-only RAM contents for inspection without charging execution
    /// traffic.
    /// </summary>
    /// <returns>Read-only view of a cloned 4096-word array.</returns>
    internal IReadOnlyList<TritNumber> Snapshot() => Array.AsReadOnly((TritNumber[])words.Clone());

    /// <summary>
    /// Check whether an instruction PC lies in the loaded image, not merely in RAM.
    /// </summary>
    /// <param name="pc">Candidate program counter in words.</param>
    /// <returns>True if the address lies inside installed code.</returns>
    internal bool IsCode(long pc) => pc >= 0 && pc < ImageEnd;

    /// <summary>
    /// Fetch an instruction inside the image and update fetch/fault counters when enabled.
    /// </summary>
    /// <param name="pc">Logical instruction address.</param>
    /// <param name="instruction">Receives the word on success, null on invalid PC.</param>
    /// <returns>True if the fetch is within the installed image.</returns>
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
    /// <param name="address">Candidate word address.</param>
    /// <param name="heap">Managed allocator when active, otherwise null for unmanaged RAM.</param>
    /// <param name="write">True for a store, false for a load.</param>
    /// <returns>True if the requested access is permitted; managed heap checks can incur metadata work.</returns>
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
    /// <param name="address">Candidate absolute guest word address.</param>
    /// <param name="heap">Optional managed allocator used to check access authority.</param>
    /// <param name="value">Receives loaded word, or null on rejection.</param>
    /// <returns>True if access succeeds.</returns>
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
    /// <param name="address">Candidate absolute guest word address.</param>
    /// <param name="heap">Optional managed allocator used to check access authority.</param>
    /// <param name="value">Word to store into permitted RAM.</param>
    /// <returns>True if the write completes.</returns>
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
    /// <param name="adjustment">Signed stack-pointer change in words.</param>
    /// <param name="floor">Inclusive minimum permitted stack pointer.</param>
    /// <returns>True on adjustment; false if it would cross the floor or RAM top.</returns>
    internal bool TryAdjustStack(long adjustment, int floor)
    {
        if (adjustment < floor - StackPointer || adjustment > Capacity - StackPointer) return false;
        StackPointer += (int)adjustment;
        return true;
    }

    /// <summary>
    /// Validate a positive stack-relative span and resolve its absolute word address.
    /// </summary>
    /// <param name="offset">Nonnegative offset from current SP.</param>
    /// <param name="length">Positive span length in words.</param>
    /// <param name="address">Receives absolute span base on success, zero on failure.</param>
    /// <returns>True when the entire span lies within the active stack.</returns>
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
    /// <param name="offset">Nonnegative word offset from SP.</param>
    /// <param name="value">Receives loaded word or null on failure.</param>
    /// <returns>True if the slot is within active stack.</returns>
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
    /// <param name="offset">Nonnegative word offset from SP.</param>
    /// <param name="value">Word to store.</param>
    /// <returns>True if the slot is within active stack.</returns>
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
    /// <param name="address">Proposed absolute span base.</param>
    /// <param name="end">Caller-specified exclusive heap end.</param>
    /// <param name="count">Nonnegative span length in words.</param>
    /// <param name="heap">Optional managed allocator to establish allocation authority.</param>
    /// <param name="ceiling">Expected managed heap ceiling.</param>
    /// <returns>True when the requested span and authority are valid.</returns>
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
    /// <param name="end">Proposed current unmanaged heap end.</param>
    /// <param name="count">Requested nonnegative word count.</param>
    /// <param name="start">Receives the start or zero on rejection.</param>
    /// <returns>True when the reservation fits before SP; records heap use without writing payload.</returns>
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
    /// <summary>
    /// Obtain an internal mutable span for a physical RAM range already validated at the
    /// VM/monitor boundary.
    /// </summary>
    /// <param name="start">Absolute RAM start.</param>
    /// <param name="count">Number of words.</param>
    /// <returns>Borrowed mutable view of the requested backing words.</returns>
    private Span<TritNumber> Range(int start, int count) => words.AsSpan(start, count);

    /// <summary>
    /// Read one prevalidated monitor word and charge monitor traffic.
    /// </summary>
    /// <param name="address">Prevalidated absolute monitor word address.</param>
    /// <returns>Stored word, with one monitor read charged when enabled.</returns>
    internal TritNumber MonitorRead(int address)
    {
        var value = words[address];
        if (profile is not null) profile.MonitorReadWords++;
        return value;
    }

    /// <summary>
    /// Store one prevalidated monitor word and charge monitor traffic.
    /// </summary>
    /// <param name="address">Prevalidated absolute monitor word address.</param>
    /// <param name="value">Replacement word.</param>
    internal void MonitorWrite(int address, TritNumber value)
    {
        words[address] = value;
        if (profile is not null) profile.MonitorWriteWords++;
    }

    // Traversal calls CountTextRead per word actually visited, including repeated visits.
    /// <summary>
    /// Borrow read-only RAM payload for text traversal; the traversal charges each actual visit
    /// through CountTextRead.
    /// </summary>
    /// <param name="address">Prevalidated absolute payload base.</param>
    /// <param name="length">Length in words.</param>
    /// <returns>Borrowed read-only span, not a detached snapshot.</returns>
    internal ReadOnlySpan<TritNumber> TextPayload(int address, int length) => Range(address, length);

    /// <summary>
    /// Write an already validated payload span and count the actual monitor words written.
    /// </summary>
    /// <param name="address">Absolute destination base of the prevalidated span.</param>
    /// <param name="source">Words to copy into RAM.</param>
    internal void WritePayload(int address, ReadOnlySpan<TritNumber> source)
    {
        source.CopyTo(Range(address, source.Length));
        if (profile is not null) profile.MonitorWriteWords += source.Length;
    }

    /// <summary>
    /// Copy a complete checked payload range with overlap-safe span semantics, charging
    /// reads, writes and copy traffic.
    /// </summary>
    /// <param name="source">Prevalidated source base in RAM.</param>
    /// <param name="destination">Prevalidated destination base in RAM.</param>
    /// <param name="length">Number of words copied; overlap is supported.</param>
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
    /// <param name="address">Prevalidated extent base.</param>
    /// <param name="length">Extent length in words.</param>
    /// <param name="value">Initial word, which may be typed rather than raw zero.</param>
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
    /// <param name="address">Prevalidated reclaimed extent base.</param>
    /// <param name="length">Extent length in words.</param>
    /// <param name="zero">Zero word used to clear payload.</param>
    internal void ReclaimWords(int address, int length, TritNumber zero)
    {
        Range(address, length).Fill(zero);
        if (profile is null) return;
        profile.MonitorWriteWords += length;
        profile.ReclamationWords += length;
    }
}
