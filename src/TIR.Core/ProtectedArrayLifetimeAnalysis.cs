using System.Collections.Frozen;

namespace Triad.Tir;

/// <summary>
/// Conservative candidate for reclaiming one protected scalar-array allocation after a proven
/// instruction-level last use, with a reason for admitted or deferred reclamation.
/// </summary>
/// <param name="Allocation">SSA name of the created buffer reference.</param>
/// <param name="Block">Label of the allocation's defining block.</param>
/// <param name="DefinitionIndex">Zero-based instruction index of the definition.</param>
/// <param name="ReleaseAfterInstruction">Optional zero-based last-use instruction position after which reclamation is admitted.</param>
/// <param name="Reason">Stable reason identifying the proven or deferred reclamation case.</param>
public sealed record ProtectedArrayLifetime(string Allocation, string Block, int DefinitionIndex,
    int? ReleaseAfterInstruction, string Reason)
{
    /// <summary>
    /// Block containing the proposed release site; initially the allocation block, possibly a
    /// different block after cross-block analysis.
    /// </summary>
    public string ReleaseBlock { get; init; } = Block;
}

/// <summary>Conservative reclamation candidates; never emits releases.</summary>
public static class ProtectedArrayLifetimeAnalysis
{
    /// <summary>
    /// Analyze validated allocations using SSA liveness and alias facts. Admit only supported
    /// element types and proven nonpublishing uses, leaving uncertain lifetimes unreclaimed;
    /// the backend, not this pass, emits releases.
    /// </summary>
    /// <param name="validated">Validated TIR graph whose allocations and uses are examined.</param>
    /// <returns>Immutable mapping of candidate allocations to proof facts or conservative deferral reason.</returns>
    /// <exception cref="ArgumentNullException">The validated graph is null.</exception>
    public static IReadOnlyDictionary<string, ProtectedArrayLifetime> Analyze(ValidatedProgram validated)
    {
        ArgumentNullException.ThrowIfNull(validated);
        var program = validated.Program;
        var ownership = OwnershipAnalysis.Analyze(validated);
        var result = new Dictionary<string, ProtectedArrayLifetime>(StringComparer.Ordinal);
        foreach (var (label, block) in program.Blocks)
        {
            var life = ownership.Blocks[label];
            for (int i = 0; i < block.Instructions.Count; i++)
            {
                var op = block.Instructions[i];
                if (op is not (AllocOp or CapacityAllocOp or BufferCopyOp or BufferSnapshotOp or BufferDeepCopyOp)) continue;
                string name = op.Dest!;
                var element = ownership.Values[name].ReferenceType!.ElementType!;
                int? release = null;
                string reason = "local-last-use";
                // Restrict the first proof to the expanded scalar-array subset.
                if (!(element.Kind == "ti" && element.Width <= 27 || element == TirType.Trit || element == TirType.Bool ||
                    element == TirType.Tf(18, 9) || element == TirType.Tf(21, 6) || element == TirType.Char))
                    reason = "unsupported-element";
                else if (life.BeforeTerminator.Contains(name) || ownership.AliasInputs.Values.Any(a => a.Contains(name)))
                    reason = "live-transfer-or-alias";
                else if (program.Blocks.Any(b => b.Key != label && ownership.Blocks[b.Key].Entry.Contains(name)))
                    reason = "cross-block-use";
                else
                {
                    int last = i;
                    for (int j = i + 1; j < block.Instructions.Count; j++)
                    {
                        if (!OwnershipAnalysis.Uses(block.Instructions[j]).Contains(name)) continue;
                        // Only operations known not to publish the handle are allowed.
                        if (block.Instructions[j] is not (LengthOp or CapacityOp or LoadOp or StoreOp or PushInPlaceOp or PushAdaptiveOp or ReserveOp or PopOp or BufferCopyOp or BufferSnapshotOp))
                        { reason = "unproven-use"; break; }
                        if (life.Instructions[j].LastUses.Contains(name)) last = j;
                    }
                    if (reason == "local-last-use") release = last;
                }
                var candidate = new ProtectedArrayLifetime(name, label, i, release, reason);
                // Growing push splits direct uses across blocks without forwarding
                // the handle. Admit only a unique instruction-level last use;
                // paths that bypass it remain conservatively unreclaimed.
                if (release is null && (reason is "live-transfer-or-alias" or "cross-block-use") &&
                    (element.Kind == "ti" && element.Width <= 27 || element == TirType.Trit || element == TirType.Bool ||
                        element == TirType.Tf(18, 9) || element == TirType.Tf(21, 6) || element == TirType.Char) &&
                    !ownership.AliasInputs.Values.Any(a => a.Contains(name)) &&
                    !ownership.Blocks.Values.Any(b => b.ReturnedReference == name ||
                        b.Edges.Any(e => e.Arguments.Contains(name))))
                {
                    var uses = program.Blocks.SelectMany(b => b.Value.Instructions
                        .Select((instruction, index) => (Block: b.Key, Index: index, Op: instruction)))
                        .Where(u => OwnershipAnalysis.Uses(u.Op).Contains(name)).ToArray();
                    if (uses.Any(u => u.Op is ReserveOp or PushAdaptiveOp) && uses.All(u => u.Op is
                        LengthOp or CapacityOp or LoadOp or StoreOp or PushInPlaceOp or PushAdaptiveOp or ReserveOp or PopOp or BufferCopyOp or BufferSnapshotOp))
                    {
                        var last = uses.Where(u => ownership.Blocks[u.Block].Instructions[u.Index].LastUses.Contains(name)).ToArray();
                        if (last.Length == 1)
                            candidate = candidate with { ReleaseBlock = last[0].Block,
                                ReleaseAfterInstruction = last[0].Index, Reason = "direct-cross-block-last-use" };
                    }
                }
                result.Add(name, candidate);
            }
        }
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
