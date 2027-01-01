using Triad.Tir;

namespace Triad.TernaryVm;

/// <summary>Deterministic interference coloring of single-word SSA spill homes.</summary>
internal static class ScalarSpillSlots
{
    /// <summary>
    /// Color mutually interfering scalar spill homes and reserve a disjoint reference region,
    /// optionally reusing proven block-local owner homes.
    /// </summary>
    /// <param name="report">Ownership/liveness analysis for the same program.</param>
    /// <param name="program">Input TIR containing definitions, use points and block parameters.</param>
    /// <param name="slots">Mutable SSA-to-word-offset map, replaced with colored offsets.</param>
    /// <param name="owned">Whether reference homes use protected owner representations.</param>
    /// <param name="reuseReferences">Whether eligible block-local owned homes can share reference slots.</param>
    /// <param name="referenceWidth">Word width per owned reference home.</param>
    /// <returns>Total reserved spill words including the disjoint scalar and reference regions.</returns>
    internal static int Assign(OwnershipReport report, TirProgram program, Dictionary<string, int> slots, bool owned, bool reuseReferences = false, int referenceWidth = 2)
    {
        string[] names = slots.Keys.ToArray();
        var graph = names.Where(n => !report.Values[n].IsReference)
            .ToDictionary(n => n, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        // Add an undirected edge for each distinct scalar that must not share a spill word
        // with the given definition.
        void Interfere(string name, IEnumerable<string> live)
        {
            if (!graph.TryGetValue(name, out var neighbors)) return;
            foreach (string other in live)
                if (name != other && graph.TryGetValue(other, out var reverse))
                {
                    neighbors.Add(other);
                    reverse.Add(name);
                }
        }
        // Mark all distinct simultaneously live scalar homes as mutually interfering.
        void Clique(IEnumerable<string> live)
        {
            string[] scalars = live.Where(graph.ContainsKey).Distinct(StringComparer.Ordinal).ToArray();
            foreach (string name in scalars) Interfere(name, scalars);
        }
        foreach (var (label, block) in program.Blocks)
        {
            var life = report.Blocks[label];
            // Even unused parameters are written by the parallel-copy emitter.
            // Their writes must preserve every directly live value at entry.
            Clique(life.Entry.Concat(block.Parameters.Select(p => p.Name)));
            Clique(life.BeforeTerminator);
            for (int i = 0; i < block.Instructions.Count; i++)
            {
                var point = life.Instructions[i];
                Clique(point.Before);
                Clique(point.After);
                // A dead definition still writes its home. Conservatively keep
                // operands distinct from the result throughout lowering, too.
                if (block.Instructions[i].Dest is { } dest)
                {
                    Interfere(dest, point.Before);
                    Interfere(dest, point.After);
                }
            }
        }
        // Reserve the disjoint reference region first. Only the explicit
        // reference-reuse mode may share eligible block-local pairs.
        int reserved = 0;
        if (reuseReferences && owned)
            reserved = ReferenceSpillSlots.Assign(report, program, slots, referenceWidth);
        else
            foreach (string name in names.Where(n => report.Values[n].IsReference))
            {
                slots[name] = reserved;
                reserved = checked(reserved + (owned ? referenceWidth : 1));
            }
        var colors = new Dictionary<string, int>(StringComparer.Ordinal);
        int count = 0;
        // Largest degree first; stable original definition order breaks ties.
        foreach (string name in names.Where(graph.ContainsKey).OrderByDescending(n => graph[n].Count))
        {
            var used = graph[name].Where(colors.ContainsKey).Select(n => colors[n]).ToHashSet();
            int color = 0;
            while (used.Contains(color)) color++;
            colors.Add(name, color);
            slots[name] = checked(reserved + color);
            count = Math.Max(count, color + 1);
        }
        return checked(reserved + count);
    }
}
