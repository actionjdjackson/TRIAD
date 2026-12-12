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
    long HandleUnpacks);

internal sealed class TernaryVmProfileCounters
{
    internal long FetchFaults, DecodeFaults, BranchTaken, BranchNotTaken, HandlePacks, HandleUnpacks;
    internal readonly Dictionary<TernaryVmOpcode, long> Opcodes = new();
    internal readonly Dictionary<TernaryVmFieldFunction, long> FieldFunctions = new();
    internal readonly Dictionary<TernaryVmFloatFunction, long> FloatFunctions = new();
    internal readonly Dictionary<long, long> SystemCalls = new();
    internal readonly Dictionary<long, long> ExtendedSelectors = new();

    internal static void Count<TKey>(Dictionary<TKey, long> counts, TKey key) where TKey : notnull
        => counts[key] = checked(counts.GetValueOrDefault(key) + 1);

    internal void Dispatch(TernaryVmInstruction instruction)
    {
        Count(Opcodes, instruction.Opcode);
        if (instruction.Opcode == TernaryVmOpcode.Field) Count(FieldFunctions, instruction.FieldFunction);
        if (instruction.Opcode == TernaryVmOpcode.Float) Count(FloatFunctions, instruction.FloatFunction);
    }

    private static IReadOnlyDictionary<TKey, long> Freeze<TKey>(Dictionary<TKey, long> counts) where TKey : notnull
        => new ReadOnlyDictionary<TKey, long>(new Dictionary<TKey, long>(counts));

    internal TernaryVmProfile Snapshot(long steps) => new(steps, FetchFaults, DecodeFaults,
        Freeze(Opcodes), Freeze(FieldFunctions), Freeze(FloatFunctions), Freeze(SystemCalls),
        Freeze(ExtendedSelectors), BranchTaken, BranchNotTaken, HandlePacks, HandleUnpacks);
}
