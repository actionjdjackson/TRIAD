using System.Collections.ObjectModel;

namespace Triad.TernaryVm;

// Cumulative, detached snapshot. Counts attempts, including operations that trap.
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
    public TernaryVmWorkProfile Work { get; init; } = new();
}

// Completed logical transfers; subsets are not additional traffic.
public sealed record TernaryVmWorkProfile
{
    public long FetchWords { get; init; }
    public long GuestReadWords { get; init; }
    public long GuestWriteWords { get; init; }
    public long StackReadWords { get; init; }
    public long StackWriteWords { get; init; }
    public long MonitorReadWords { get; init; }
    public long MonitorWriteWords { get; init; }
    public long InitializationWords { get; init; }
    public long CopyPayloadWords { get; init; }
    public long ReclamationWords { get; init; }
    public long GuestExtractTrits { get; init; }
    public long GuestInsertTrits { get; init; }
    public long HandlePackTrits { get; init; }
    public long HandleUnpackTrits { get; init; }
    public long AllocatorAllocateCalls { get; init; }
    public long AllocatorSizeCalls { get; init; }
    public long AllocatorRetainCalls { get; init; }
    public long AllocatorReleaseCalls { get; init; }
    public long AllocatorDiagnosticsCalls { get; init; }
    public long AllocatorSnapshotCalls { get; init; }
    public long AllocatorValidateCalls { get; init; }
    public long AllocatorInitCalls { get; init; }
    public long TotalReadWords => FetchWords + GuestReadWords + StackReadWords + MonitorReadWords;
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
    internal static void Count<TKey>(Dictionary<TKey, long> counts, TKey key) where TKey : notnull
        => counts[key] = checked(counts.GetValueOrDefault(key) + 1);

    /// <summary>
    /// Account for an instruction dispatch and its applicable opcode or function category.
    /// </summary>
    internal void Dispatch(TernaryVmInstruction instruction)
    {
        Count(Opcodes, instruction.Opcode);
        if (instruction.Opcode == TernaryVmOpcode.Field) Count(FieldFunctions, instruction.FieldFunction);
        if (instruction.Opcode == TernaryVmOpcode.Float) Count(FloatFunctions, instruction.FloatFunction);
    }

    /// <summary>
    /// Create a detached read-only copy of the counter dictionary.
    /// </summary>
    private static IReadOnlyDictionary<TKey, long> Freeze<TKey>(Dictionary<TKey, long> counts) where TKey : notnull
        => new ReadOnlyDictionary<TKey, long>(new Dictionary<TKey, long>(counts));

    /// <summary>
    /// Capture accumulated counters and the supplied instruction count as a profile.
    /// </summary>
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
