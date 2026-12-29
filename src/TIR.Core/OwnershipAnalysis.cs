using System.Collections.Frozen;

namespace Triad.Tir;

// A definition's origin, not a proof of unique ownership or runtime identity.
public enum ReferenceOrigin { Scalar, PinnedLiteral, FreshAllocation, ForwardedReference, Selection, BlockParameter, LoadedReference, TransferredReference }
public sealed record OwnershipValue(ReferenceOrigin Origin, TirType? ReferenceType)
{
    public bool IsReference => ReferenceType is not null;
}
public sealed record InstructionLifetime(IReadOnlySet<string> Before, IReadOnlySet<string> After,
    IReadOnlySet<string> LastUses, string? DeadDefinition);
public sealed record EdgeLifetime(string Target, IReadOnlyList<string> Arguments,
    IReadOnlySet<string> RequiredBeforeTransfer, IReadOnlySet<string> DirectLiveThrough,
    IReadOnlySet<string> EndingNames);
public sealed record BlockLifetime(IReadOnlySet<string> Entry, IReadOnlySet<string> BeforeTerminator,
    IReadOnlyList<InstructionLifetime> Instructions, IReadOnlyList<EdgeLifetime> Edges,
    IReadOnlySet<string> UnusedParameters, string? ReturnedReference);
public sealed record OwnershipReport(IReadOnlyDictionary<string, OwnershipValue> Values,
    IReadOnlyDictionary<string, BlockLifetime> Blocks,
    IReadOnlyDictionary<string, IReadOnlyList<string>> AliasInputs);

/// <summary>Read-only, conservative SSA liveness. No release insertion or ownership transfer decisions.</summary>
public static class OwnershipAnalysis
{
    private static HashSet<string> Set(IEnumerable<string> values) => new(values, StringComparer.Ordinal);
    private static IReadOnlySet<string> Freeze(IEnumerable<string> values) => values.ToFrozenSet(StringComparer.Ordinal);
    private static OwnershipValue Classify(TirType type, ReferenceOrigin origin) =>
        type == TirType.String || type.Kind == "buf" ? new(origin, type) : new(ReferenceOrigin.Scalar, null);
    private static OwnershipValue Definition(TirInstruction op) => op switch
    {
        TextConstOp a => Classify(a.Value.Type, ReferenceOrigin.PinnedLiteral),
        TextConcatOp or TextSliceOp or TextFormatOp or TextCopyOp => Classify(TirType.String, ReferenceOrigin.FreshAllocation),
        CapacityAllocOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        AllocOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        BufferCopyOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        BufferSnapshotOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        BufferDeepCopyOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        BufferConcatOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        BufferSliceOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        PopManyOp a => Classify(a.ResultType, ReferenceOrigin.FreshAllocation),
        Select3Op a => Classify(a.ResultType, ReferenceOrigin.Selection),
        LoadOp a => Classify(a.ResultType, ReferenceOrigin.LoadedReference),
        PopOp a => Classify(a.ResultType, ReferenceOrigin.TransferredReference),
        _ => new(ReferenceOrigin.Scalar, null)
    };
    internal static IEnumerable<string> Uses(TirInstruction op) => op switch
    {
        TextConstOp or FloatConstOp or FloatSpecialOp => [],
        TextConcatOp a => [a.Left, a.Right], TextCompareOp a => [a.Left, a.Right],
        TextCopyOp a => [a.Operand],
        TextSliceOp a => [a.Operand, a.Start, a.Count], TextFormatOp a => [a.Operand],
        TextCountOp a => [a.Operand], TextAtOp a => [a.Operand, a.Index],
        ComplexOp a => a.Right is null ? [a.Left] : [a.Left, a.Right],
        FloatBinaryOp a => [a.Left, a.Right], FloatCompareOp a => [a.Left, a.Right],
        FloatClassOp a => [a.Operand], FloatConvertOp a => [a.Operand], PrintOp a => [a.Value],
        _ => ScalarRegisterAllocator.Uses(op)
    };
    private static IEnumerable<BranchTarget> Edges(TirTerminator op) => op switch
    {
        Branch a => [a.Target], Switch3 a => [a.Less, a.Equal, a.Greater], Return or ReturnVoid => [],
        _ => throw new NotSupportedException(op.GetType().Name)
    };

    public static OwnershipReport Analyze(ValidatedProgram validated)
    {
        ArgumentNullException.ThrowIfNull(validated);
        var program = validated.Program;
        var values = new Dictionary<string, OwnershipValue>(StringComparer.Ordinal);
        foreach (var block in program.Blocks.Values)
        {
            foreach (var p in block.Parameters) values.Add(p.Name, Classify(p.Type, ReferenceOrigin.BlockParameter));
            foreach (var op in block.Instructions)
                if (op.Dest is { } dest) values.Add(dest, Definition(op));
        }
        // The VM forwards string formatting without allocating. Classify after all
        // definitions have been collected (dictionary order need not be dominance order).
        foreach (var op in program.Blocks.Values.SelectMany(b => b.Instructions).OfType<TextFormatOp>())
            if (values[op.Operand].ReferenceType == TirType.String)
                values[op.Dest!] = Classify(TirType.String, ReferenceOrigin.ForwardedReference);
        var entry = program.Blocks.Keys.ToDictionary(k => k, _ => Set([]), StringComparer.Ordinal);
        HashSet<string> Through(BranchTarget edge)
        {
            var live = Set(entry[edge.Block]);
            live.ExceptWith(program.Blocks[edge.Block].Parameters.Select(p => p.Name));
            return live;
        }
        HashSet<string> AtTerminator(TirBlock block)
        {
            var live = Set([]);
            foreach (var edge in Edges(block.Terminator))
            {
                live.UnionWith(Through(edge));
                // All arguments are read by the current parallel-copy ABI, even unused parameters.
                live.UnionWith(edge.Arguments);
            }
            if (block.Terminator is Switch3 s) live.Add(s.Condition);
            if (block.Terminator is Return r) live.Add(r.Value);
            return live;
        }
        bool changed;
        do
        {
            changed = false;
            foreach (var (label, block) in program.Blocks.Reverse())
            {
                var live = AtTerminator(block);
                foreach (var op in block.Instructions.Reverse())
                {
                    var uses = Uses(op); // fail closed on unsupported instruction
                    if (op.Dest is { } dest) live.Remove(dest);
                    live.UnionWith(uses);
                }
                if (!entry[label].SetEquals(live)) { entry[label] = live; changed = true; }
            }
        } while (changed);

        var result = new Dictionary<string, BlockLifetime>(StringComparer.Ordinal);
        foreach (var (label, block) in program.Blocks)
        {
            var term = AtTerminator(block);
            var live = Set(term);
            var points = new InstructionLifetime[block.Instructions.Count];
            for (int i = points.Length - 1; i >= 0; i--)
            {
                var op = block.Instructions[i];
                var after = Freeze(live);
                var uses = Set(Uses(op));
                var last = Freeze(uses.Where(v => !after.Contains(v)));
                string? dead = op.Dest is { } d && !after.Contains(d) ? d : null;
                if (op.Dest is { } dest) live.Remove(dest);
                live.UnionWith(uses);
                points[i] = new(Freeze(live), after, last, dead);
            }
            var edges = Edges(block.Terminator).Select(edge =>
            {
                var through = Through(edge);
                var required = Set(through);
                required.UnionWith(edge.Arguments);
                // Names ending on this edge may still own objects via new parameter names.
                // This is NOT a release list, especially for self-loop parallel copies.
                return new EdgeLifetime(edge.Block, Array.AsReadOnly(edge.Arguments.ToArray()),
                    Freeze(required), Freeze(through), Freeze(term.Except(through)));
            }).ToArray();
            string? returned = block.Terminator is Return r && values[r.Value].IsReference ? r.Value : null;
            result.Add(label, new(Freeze(entry[label]), Freeze(term), Array.AsReadOnly(points),
                Array.AsReadOnly(edges), Freeze(block.Parameters.Select(p => p.Name).Except(entry[label])), returned));
        }
        // Potential sources, not equivalence classes: different dynamic loop
        // iterations of a definition may denote different allocations.
        var aliases = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var block in program.Blocks.Values)
        {
            foreach (var op in block.Instructions)
            {
                if (op.Dest is not { } d || !values[d].IsReference) continue;
                string[] inputs = op switch
                {
                    Select3Op a => [a.Negative, a.Zero, a.Positive],
                    TextFormatOp a when values[d].Origin == ReferenceOrigin.ForwardedReference => [a.Operand],
                    _ => []
                };
                if (inputs.Length != 0) aliases.Add(d, Array.AsReadOnly(inputs));
            }
        }
        return new(values.ToFrozenDictionary(StringComparer.Ordinal), result.ToFrozenDictionary(StringComparer.Ordinal),
            aliases.ToFrozenDictionary(StringComparer.Ordinal));
    }
}
