using Triad.Tir;

namespace Triad.TernaryVm;

/// <summary>Conservative coloring of ownership-bearing, block-local reference pairs.</summary>
internal static class ReferenceSpillSlots
{
    /// <summary>
    /// Describes the inclusive instruction interval in which one block-local reference home
    /// must remain owned.
    /// </summary>
    /// <param name="Name">SSA name identifying the ownership home.</param>
    /// <param name="Start">Inclusive index of its defining instruction.</param>
    /// <param name="End">Inclusive index of its final clearing instruction.</param>
    private sealed record Interval(string Name, int Start, int End);

    /// <summary>
    /// Reserve unique homes for unproven or live-through references and color only fully
    /// local ownership intervals, using the specified reference width in words.
    /// </summary>
    /// <param name="report">Validated ownership and liveness analysis for the program.</param>
    /// <param name="program">Input TIR program with matching block and value definitions.</param>
    /// <param name="slots">Mutable map of SSA values to spill offsets; reference entries are assigned in place.</param>
    /// <param name="referenceWidth">Width of each reference home in VM words.</param>
    /// <returns>Number of words reserved for all unique and reusable reference homes.</returns>
    internal static int Assign(OwnershipReport report, TirProgram program, Dictionary<string, int> slots, int referenceWidth = 2)
    {
        var local = new Dictionary<string, List<Interval>>(StringComparer.Ordinal);
        var eligible = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (label, block) in program.Blocks)
        {
            var life = report.Blocks[label];
            var intervals = new List<Interval>();
            local.Add(label, intervals);
            // Record the exact cleanup sites used by the backend. A name may
            // share a pair only when its complete ownership lifetime is local.
            var clears = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < life.Instructions.Count; i++)
            {
                var point = life.Instructions[i];
                foreach (string name in point.LastUses) clears[name] = i;
                if (point.DeadDefinition is { } dead) clears[dead] = i;
            }
            for (int i = 0; i < block.Instructions.Count; i++)
            {
                if (block.Instructions[i].Dest is not { } name || !report.Values[name].IsReference) continue;
                var origin = report.Values[name].Origin;
                if (origin is not (ReferenceOrigin.FreshAllocation or ReferenceOrigin.ForwardedReference or ReferenceOrigin.Selection)) continue;
                if (life.Entry.Contains(name) || life.BeforeTerminator.Contains(name) ||
                    !clears.TryGetValue(name, out int end) || end < i) continue;
                // Fail closed if a later point still needs the name, or an
                // earlier point in this block could read a previous owner.
                bool outside = false;
                for (int j = 0; j < life.Instructions.Count; j++)
                {
                    var point = life.Instructions[j];
                    if ((j < i || j > end) && (point.Before.Contains(name) || point.After.Contains(name)))
                        outside = true;
                    if (j == end && point.After.Contains(name)) outside = true;
                }
                if (outside) continue;
                intervals.Add(new(name, i, end));
                eligible.Add(name);
            }
        }

        // Pinned caches, block parameters, live-through definitions and any
        // unproven lifetime keep unique homes, never sharing with locals.
        int reserved = 0;
        foreach (string name in slots.Keys.ToArray())
        {
            if (!report.Values[name].IsReference || eligible.Contains(name)) continue;
            slots[name] = reserved;
            reserved = checked(reserved + referenceWidth);
        }
        int colors = 0;
        foreach (var intervals in local.Values)
        {
            // Inclusive intervals: a result must not share its operand's
            // pair on the same instruction, since cleanup follows installation.
            // Separate blocks may reuse colors: each local owner is cleared
            // before its block terminator, including every loop iteration.
            var ends = new List<int>();
            foreach (var interval in intervals)
            {
                int color = ends.FindIndex(end => end < interval.Start);
                if (color < 0) { color = ends.Count; ends.Add(interval.End); }
                else ends[color] = interval.End;
                slots[interval.Name] = checked(reserved + referenceWidth * color);
            }
            colors = Math.Max(colors, ends.Count);
        }
        return checked(reserved + referenceWidth * colors);
    }
}
