using Triad.Architecture;

namespace Triad.TernaryVm.M1;

// One sparse space per incarnation. The register and frame ranges cannot
// overlap the absolute-address stack tag range.
/// <summary>
/// Per-incarnation protected execution records for counters, registers, faults, service frames
/// and stack tag kinds in disjoint intervals.
/// </summary>
/// <param name="profile">Enable protected word traffic counters when true.</param>
internal sealed class M1ExecutionMap(bool profile)
{
    internal const int StackUsed = 0, Mode = 1, Account = 2, Pc = 3, Budget = 4, Steps = 6,
        Halted = 8, Scheduled = 9, Fault = 10, Registers = 13,
        Frame = Registers + 2 * M1Processor.RegisterCount,
        FrameSize = 17 + 2 * M1Processor.RegisterCount, Tags = Frame + FrameSize;
    private const long Radix = 2_541_865_828_329L; // 3^26
    /// <summary>
    /// Sparse execution metadata store, including one possible tag word per logical address.
    /// </summary>
    internal M1MetadataStore Store { get; } = new(Tags + ExpandedMemoryGeometry.LogicalWords, profile);

    /// <summary>
    /// Publish checked processor metadata words in the protected execution space.
    /// </summary>
    /// <param name="at">First metadata word index.</param>
    /// <param name="words">Signed words to publish.</param>
    internal void Write(int at, ReadOnlySpan<long> words)
    {
        if (!Store.TryWrite(at, words)) throw new InvalidOperationException("Invalid execution record.");
    }

    /// <summary>
    /// Clear an execution metadata interval, such as a consumed service frame or lost tag.
    /// </summary>
    /// <param name="at">First metadata word index.</param>
    /// <param name="length">Length in words.</param>
    internal void Clear(int at, int length)
    {
        if (!Store.TryClear(at, length)) throw new InvalidOperationException("Invalid execution range.");
    }

    /// <summary>
    /// Read a protected execution interval into caller-provided storage.
    /// </summary>
    /// <param name="at">First metadata word index.</param>
    /// <param name="words">Destination span filled with stored words or zeroes for holes.</param>
    internal void Read(int at, Span<long> words)
    {
        if (!Store.TryRead(at, words)) throw new InvalidOperationException("Invalid execution range.");
    }

    /// <summary>
    /// Fetch one protected execution word.
    /// </summary>
    /// <param name="at">Metadata word index.</param>
    /// <returns>Stored protected word.</returns>
    internal long Word(int at)
    {
        Span<long> value = stackalloc long[1];
        Read(at, value);
        return value[0];
    }

    /// <summary>
    /// Reconstruct a nonnegative Int64 counter from two base-3^26 limbs, checking encoding
    /// and overflow.
    /// </summary>
    /// <param name="at">First of the two counter limbs.</param>
    /// <returns>Decoded nonnegative Int64 value.</returns>
    /// <exception cref="InvalidOperationException">Counter digits or reconstructed range are invalid.</exception>
    internal long Counter(int at)
    {
        Span<long> pair = stackalloc long[2];
        Read(at, pair);
        if (pair[0] is < 0 or >= Radix || pair[1] < 0 || pair[1] > (long.MaxValue - pair[0]) / Radix)
            throw new InvalidOperationException("Invalid processor counter.");
        return pair[1] * Radix + pair[0];
    }

    /// <summary>
    /// Split a nonnegative processor counter into two base-3^26 protected words.
    /// </summary>
    /// <param name="at">First of the two counter limbs.</param>
    /// <param name="value">Nonnegative counter value already validated by caller.</param>
    internal void SetCounter(int at, long value) => Write(at, [value % Radix, value / Radix]);

    /// <summary>
    /// Decode the three-word fault record and validate its status and optional continuation
    /// PC.
    /// </summary>
    /// <returns>Decoded fault and optional continuation PC, or null for an all-zero record.</returns>
    internal M1Fault? ReadFault()
    {
        Span<long> f = stackalloc long[3];
        Read(Fault, f);
        if (f.SequenceEqual([0L, 0L, 0L])) return null;
        if (f[0] <= 0 || f[0] > int.MaxValue || !Enum.IsDefined((M1ExecutionStatus)f[0]) ||
            f[2] != -1 && f[2] != f[1] + 1)
            throw new InvalidOperationException("Invalid processor fault.");
        return new((M1ExecutionStatus)f[0], f[1], f[2] == -1 ? null : f[2]);
    }

    /// <summary>
    /// Encode a register or stack witness as numeric, borrowed or owning for the modeled kind
    /// field.
    /// </summary>
    /// <param name="value">Reference word containing optional tag and owner witnesses.</param>
    /// <returns>Kind code 0 for numeric, 1 for borrow, 2 for owner.</returns>
    internal static int Kind(M1ReferenceWord value) =>
        value.Owner is not null ? 2 : value.Tag is not null ? 1 : 0;

    // The opaque tag and token authenticate the protected value, including
    // stale borrows. Liveness is checked separately by the consuming operation.
    /// <summary>
    /// Reconstruct a protected reference word and verify that numeric data and kind agree with
    /// its host capability witness; liveness is checked separately.
    /// </summary>
    /// <param name="word">Authoritative numeric word.</param>
    /// <param name="kind">Authoritative tag-kind code.</param>
    /// <param name="witness">Trusted capability witness, possibly stale.</param>
    /// <returns>Reference word with authoritative numeric data and unchanged witness.</returns>
    /// <exception cref="InvalidOperationException">Numeric handle or tag kind disagrees with the witness.</exception>
    internal static M1ReferenceWord Decode(long word, long kind, M1ReferenceWord witness)
    {
        if (kind != Kind(witness) || (witness.Tag is { } tag ? tag.Handle.Pack() != word : kind != 0))
            throw new InvalidOperationException("Execution provenance mismatch.");
        return witness with { Word = word };
    }

    // Snapshot is compared in full against the frozen caller and trusted
    // dispatch witnesses before any service effect. Harness arguments may
    // span signed Int64 even when the guest ABI uses single words.
    /// <summary>
    /// Encode a full service frame from frozen caller and dispatch state; publish it or compare
    /// it with the authoritative stored snapshot.
    /// </summary>
    /// <param name="install">True to install the snapshot; false to compare.</param>
    /// <param name="pid">Process ID of the caller.</param>
    /// <param name="mode">Saved processor mode.</param>
    /// <param name="account">Saved accounting context ID.</param>
    /// <param name="pc">Saved instruction address.</param>
    /// <param name="continuation">Continuation instruction address.</param>
    /// <param name="sp">Absolute stack pointer in words.</param>
    /// <param name="budget">Saved instruction budget.</param>
    /// <param name="steps">Saved step count.</param>
    /// <param name="request">Trusted request kind and numeric arguments.</param>
    /// <param name="registers">Saved register values with capability witnesses.</param>
    /// <returns>True after installing, or true only when every stored word matches the expected frame.</returns>
    internal bool FrameMatches(bool install, int pid, M1ProcessorMode mode, int account,
        long pc, long continuation, int sp, long budget, long steps, M1HostRequest request,
        M1ReferenceWord[] registers)
    {
        Span<long> expected = stackalloc long[FrameSize];
        ReadOnlySpan<long> header = [pid, (long)mode, account, pc, continuation, sp,
            budget % Radix, budget / Radix, steps % Radix, steps / Radix, (long)request.Kind,
            request.Source % Radix, request.Source / Radix, request.Destination % Radix,
            request.Destination / Radix, request.Count % Radix, request.Count / Radix];
        header.CopyTo(expected);
        int i = header.Length;
        foreach (var value in registers)
        {
            expected[i++] = value.Word;
            expected[i++] = Kind(value);
        }
        if (install)
        {
            Write(Frame, expected);
            return true;
        }
        Span<long> actual = stackalloc long[FrameSize];
        Read(Frame, actual);
        return actual.SequenceEqual(expected);
    }
}

/// <summary>
/// Register bank with host capability witnesses; modeled numeric words and kind fields remain
/// authoritative for access.
/// </summary>
/// <param name="map">Optional protected execution store; null uses host register values directly.</param>
internal sealed class M1RegisterBank(M1ExecutionMap? map) : IReadOnlyList<M1ReferenceWord>
{
    private readonly M1ReferenceWord[] slots = new M1ReferenceWord[M1Processor.RegisterCount];
    /// <summary>
    /// Architectural register slot count.
    /// </summary>
    public int Count => slots.Length;

    /// <summary>
    /// Access or replace one register, reconciling modeled numeric data and kind with its
    /// witness; writes publish both parts in modeled mode.
    /// </summary>
    /// <param name="index">Zero-based architectural register index.</param>
    public M1ReferenceWord this[int index]
    {
        get
        {
            var witness = slots[index];
            if (map is null) return witness;
            Span<long> pair = stackalloc long[2];
            map.Read(M1ExecutionMap.Registers + 2 * index, pair);
            return M1ExecutionMap.Decode(pair[0], pair[1], witness);
        }
        set
        {
            ref var slot = ref slots[index];
            map?.Write(M1ExecutionMap.Registers + 2 * index, [value.Word, M1ExecutionMap.Kind(value)]);
            slot = map is null ? value : value with { Word = 0 };
        }
    }

    /// <summary>
    /// Enumerate register values in architectural order through the checked indexer.
    /// </summary>
    /// <returns>Enumerator over checked register values in ascending index order.</returns>
    public IEnumerator<M1ReferenceWord> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }

    /// <summary>
    /// Provide non-generic register enumeration through the same checked path.
    /// </summary>
    /// <returns>Non-generic enumerator over the same register values.</returns>
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
