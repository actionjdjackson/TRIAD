using System.Collections.ObjectModel;

namespace Triad.TernaryVm;

// Cumulative, detached snapshot. Counts attempts, including operations that trap.
/// <summary>
/// Detached cumulative execution-attempt profile for legacy VM images; logical work is recorded
/// separately from host timing.
/// </summary>
/// <param name="MachineSteps">Cumulative instruction attempts, including faulting steps.</param>
/// <param name="FetchFaults">Out-of-image instruction fetch attempts.</param>
/// <param name="DecodeFaults">Fetches that reach decoding but fail it.</param>
/// <param name="Opcodes">Dispatch occurrences by primary opcode, including operations that trap.</param>
/// <param name="FieldFunctions">Decoded field-operation dispatch counts by function.</param>
/// <param name="FloatFunctions">Decoded float-operation dispatch counts by function.</param>
/// <param name="SystemCalls">Monitor call occurrences by service ID.</param>
/// <param name="ExtendedSelectors">Extended monitor dispatch occurrences by selector.</param>
/// <param name="BranchTaken">Count of taken branches.</param>
/// <param name="BranchNotTaken">Count of non-taken conditional branches.</param>
/// <param name="HandlePacks">Compact handle pack attempts.</param>
/// <param name="HandleUnpacks">Compact handle unpack attempts.</param>
public sealed record TernaryVmProfile(
    long MachineSteps,
    long FetchFaults,
    long DecodeFaults,
    IReadOnlyDictionary<TernaryVmOpcode, long> Opcodes,
    IReadOnlyDictionary<TernaryVmFieldFunction, long> FieldFunctions,
    IReadOnlyDictionary<TernaryVmFloatFunction, long> FloatFunctions,
    IReadOnlyDictionary<long, long> SystemCalls,
    IReadOnlyDictionary<long, long> ExtendedSelectors,
    long BranchTaken,
    long BranchNotTaken,
    long HandlePacks,
    long HandleUnpacks)
{
    /// <summary>
    /// Logical memory, routing and allocator-boundary counters associated with this snapshot.
    /// </summary>
    public TernaryVmWorkProfile Work { get; init; } = new();
}

// Completed logical transfers; subsets are not additional traffic.
/// <summary>
/// Completed logical payload and routing work, plus allocator-boundary call counts;
/// initialization, copy and reclamation are subsets of monitor transfers, not additional
/// traffic.
/// </summary>
public sealed record TernaryVmWorkProfile
{
    /// <summary>
    /// In-range instruction fetch words, including invalid instruction encodings.
    /// </summary>
    public long FetchWords { get; init; }
    /// <summary>
    /// Completed guest LD word transfers, regardless of address region.
    /// </summary>
    public long GuestReadWords { get; init; }
    /// <summary>
    /// Completed guest ST word transfers, regardless of address region.
    /// </summary>
    public long GuestWriteWords { get; init; }
    /// <summary>
    /// Completed LDSP word transfers.
    /// </summary>
    public long StackReadWords { get; init; }
    /// <summary>
    /// Completed STSP word transfers.
    /// </summary>
    public long StackWriteWords { get; init; }
    /// <summary>
    /// Completed monitor RAM word reads, including repeated traversal visits and bulk payload
    /// reads.
    /// </summary>
    public long MonitorReadWords { get; init; }
    /// <summary>
    /// Completed monitor RAM word writes, including bulk and initialization writes.
    /// </summary>
    public long MonitorWriteWords { get; init; }
    /// <summary>
    /// Managed allocation zeroing and canonical float initialization words, a subset of monitor
    /// writes.
    /// </summary>
    public long InitializationWords { get; init; }
    /// <summary>
    /// Copied compact buffer payload length, included in both monitor reads and writes.
    /// </summary>
    public long CopyPayloadWords { get; init; }
    /// <summary>
    /// Cleared words on actual heap reclamation, a subset of monitor writes.
    /// </summary>
    public long ReclamationWords { get; init; }
    /// <summary>
    /// Selected field widths in trits for successful guest extract operations.
    /// </summary>
    public long GuestExtractTrits { get; init; }
    /// <summary>
    /// Selected field widths in trits for successful guest insert operations.
    /// </summary>
    public long GuestInsertTrits { get; init; }
    /// <summary>
    /// Selected field width of 27 trits per successfully completed compact reference pack.
    /// </summary>
    public long HandlePackTrits { get; init; }
    /// <summary>
    /// Selected field width of 27 trits per successfully completed compact reference unpack.
    /// </summary>
    public long HandleUnpackTrits { get; init; }
    /// <summary>
    /// VM-to-allocator allocation calls, including failed requests.
    /// </summary>
    public long AllocatorAllocateCalls { get; init; }
    /// <summary>
    /// VM-to-allocator size queries, including failed calls.
    /// </summary>
    public long AllocatorSizeCalls { get; init; }
    /// <summary>
    /// VM-to-allocator retain calls, including failed calls.
    /// </summary>
    public long AllocatorRetainCalls { get; init; }
    /// <summary>
    /// VM-to-allocator release calls, including failed calls.
    /// </summary>
    public long AllocatorReleaseCalls { get; init; }
    /// <summary>
    /// Guest-triggered allocator diagnostics calls; host inspection excluded.
    /// </summary>
    public long AllocatorDiagnosticsCalls { get; init; }
    /// <summary>
    /// Guest-triggered allocator snapshot calls; host inspection excluded.
    /// </summary>
    public long AllocatorSnapshotCalls { get; init; }
    /// <summary>
    /// Guest-triggered allocator invariant validation calls.
    /// </summary>
    public long AllocatorValidateCalls { get; init; }
    /// <summary>
    /// VM allocator initialization calls.
    /// </summary>
    public long AllocatorInitCalls { get; init; }
    /// <summary>
    /// Fetch, numeric guest, explicit stack and monitor read words summed without subset
    /// double-counting.
    /// </summary>
    public long TotalReadWords => FetchWords + GuestReadWords + StackReadWords + MonitorReadWords;
    /// <summary>
    /// Numeric guest, explicit stack and monitor write words summed without subset
    /// double-counting.
    /// </summary>
    public long TotalWriteWords => GuestWriteWords + StackWriteWords + MonitorWriteWords;
}

/// <summary>
/// Accumulates the mutable instruction, memory and monitor counters used to build a legacy VM
/// profile.
/// </summary>
internal sealed class TernaryVmProfileCounters
{
    internal long FetchWords, GuestReadWords, GuestWriteWords, StackReadWords, StackWriteWords, MonitorReadWords, MonitorWriteWords;
    internal long InitializationWords, CopyPayloadWords, ReclamationWords, GuestExtractTrits, GuestInsertTrits, HandlePackTrits, HandleUnpackTrits;
    internal long AllocatorAllocateCalls, AllocatorSizeCalls, AllocatorRetainCalls, AllocatorReleaseCalls, AllocatorDiagnosticsCalls, AllocatorSnapshotCalls, AllocatorValidateCalls, AllocatorInitCalls;
    internal long FetchFaults, DecodeFaults, BranchTaken, BranchNotTaken, HandlePacks, HandleUnpacks;
    internal readonly Dictionary<TernaryVmOpcode, long> Opcodes = new();
    internal readonly Dictionary<TernaryVmFieldFunction, long> FieldFunctions = new();
    internal readonly Dictionary<TernaryVmFloatFunction, long> FloatFunctions = new();
    internal readonly Dictionary<long, long> SystemCalls = new();
    internal readonly Dictionary<long, long> ExtendedSelectors = new();

    /// <summary>
    /// Increment the occurrence count for the supplied key.
    /// </summary>
    /// <param name="counts">Mutable counter dictionary updated in place.</param>
    /// <param name="key">Category key whose count is incremented, starting from zero.</param>
    /// <typeparam name="TKey">Non-null category key type.</typeparam>
    /// <exception cref="OverflowException">Counter exceeds the signed host range.</exception>
    internal static void Count<TKey>(Dictionary<TKey, long> counts, TKey key) where TKey : notnull
        => counts[key] = checked(counts.GetValueOrDefault(key) + 1);

    /// <summary>
    /// Account for an instruction dispatch and its applicable opcode or function category.
    /// </summary>
    /// <param name="instruction">Decoded instruction to record in primary and applicable extended function counters.</param>
    internal void Dispatch(TernaryVmInstruction instruction)
    {
        Count(Opcodes, instruction.Opcode);
        if (instruction.Opcode == TernaryVmOpcode.Field) Count(FieldFunctions, instruction.FieldFunction);
        if (instruction.Opcode == TernaryVmOpcode.Float) Count(FloatFunctions, instruction.FloatFunction);
    }

    /// <summary>
    /// Create a detached read-only copy of the counter dictionary.
    /// </summary>
    /// <param name="counts">Mutable accumulated counter dictionary.</param>
    /// <typeparam name="TKey">Non-null category key type.</typeparam>
    /// <returns>Detached read-only copy of category counts.</returns>
    private static IReadOnlyDictionary<TKey, long> Freeze<TKey>(Dictionary<TKey, long> counts) where TKey : notnull
        => new ReadOnlyDictionary<TKey, long>(new Dictionary<TKey, long>(counts));

    /// <summary>
    /// Capture accumulated counters and the supplied instruction count as a profile.
    /// </summary>
    /// <param name="steps">Cumulative attempted machine-step count from the VM.</param>
    /// <returns>Detached profile containing current occurrence and logical work counters.</returns>
    internal TernaryVmProfile Snapshot(long steps) => new(steps, FetchFaults, DecodeFaults,
        Freeze(Opcodes), Freeze(FieldFunctions), Freeze(FloatFunctions), Freeze(SystemCalls),
        Freeze(ExtendedSelectors), BranchTaken, BranchNotTaken, HandlePacks, HandleUnpacks)
        { Work = new TernaryVmWorkProfile
            {
                FetchWords = FetchWords,
                GuestReadWords = GuestReadWords,
                GuestWriteWords = GuestWriteWords,
                StackReadWords = StackReadWords,
                StackWriteWords = StackWriteWords,
                MonitorReadWords = MonitorReadWords,
                MonitorWriteWords = MonitorWriteWords,
                InitializationWords = InitializationWords,
                CopyPayloadWords = CopyPayloadWords,
                ReclamationWords = ReclamationWords,
                GuestExtractTrits = GuestExtractTrits,
                GuestInsertTrits = GuestInsertTrits,
                HandlePackTrits = HandlePackTrits,
                HandleUnpackTrits = HandleUnpackTrits,
                AllocatorAllocateCalls = AllocatorAllocateCalls,
                AllocatorSizeCalls = AllocatorSizeCalls,
                AllocatorRetainCalls = AllocatorRetainCalls,
                AllocatorReleaseCalls = AllocatorReleaseCalls,
                AllocatorDiagnosticsCalls = AllocatorDiagnosticsCalls,
                AllocatorSnapshotCalls = AllocatorSnapshotCalls,
                AllocatorValidateCalls = AllocatorValidateCalls,
                AllocatorInitCalls = AllocatorInitCalls,
            }
        };
}
