using Triad.Tir;

namespace Triad.TernaryVm;

// Closed, block-local lifetimes. Both operands and destination of a copy
// must fit simultaneously. A buffer can be reused only on the next instruction.
internal sealed class M1LocalPlan
{
    /// <summary>
    /// Records a block-local buffer's word address, length, owner-home number and final
    /// instruction of use.
    /// </summary>
    internal sealed record Home(int Address, int Length, int Owner, int Last);
    internal Dictionary<string, Home> Homes { get; } = new(StringComparer.Ordinal);
    internal Dictionary<int, List<Home>> Releases { get; } = new();

    /// <summary>
    /// Compute closed block-local lifetimes and first-fit address and owner homes, keeping
    /// copies' input and output simultaneously live until cleanup.
    /// </summary>
    internal M1LocalPlan(TirBlock block, int first, int capacity)
    {
        var ops = block.Instructions;
        var last = new Dictionary<string, int>(StringComparer.Ordinal);
        var constants = ops.OfType<ConstOp>().ToDictionary(c => c.Dest!, c => c.Value.Number);
        for (int i = 0; i < ops.Count; ++i)
        {
            string? source = ops[i] switch
            {
                BufferCopyOp c => c.Buffer, LoadOp l => l.Buffer,
                StoreOp s => s.Buffer, LengthOp n => n.Buffer, _ => null
            };
            if (source is not null)
            {
                if (!last.ContainsKey(source))
                    throw new NotSupportedException("M2B2 requires all buffer uses in their defining block.");
                last[source] = i;
            }
            if (ops[i] is AllocOp or BufferCopyOp) last.Add(ops[i].Dest!, i);
        }

        var live = new List<Home>();
        for (int i = 0; i < ops.Count; ++i)
        {
            if (ops[i] is not (AllocOp or BufferCopyOp)) continue;
            string dest = ops[i].Dest!;
            int length;
            if (ops[i] is AllocOp a)
            {
                if (!constants.TryGetValue(a.Count, out var count))
                    throw new NotSupportedException("M2B2 requires a local constant allocation length.");
                length = count.Sign < 0 ? -1 : count > capacity ? capacity + 1 : (int)count;
            }
            else length = Homes[((BufferCopyOp)ops[i]).Buffer].Length;

            live.RemoveAll(h => h.Last < i);
            int address = first;
            foreach (var h in live.OrderBy(h => h.Address))
            {
                if (h.Address - address >= length) break;
                address = h.Address + h.Length;
            }
            if (length > first + capacity - address) length = capacity + 1;
            int owner = 0;
            if (length > 0 && length <= capacity)
            {
                owner = 1;
                while (live.Any(h => h.Owner == owner)) ++owner;
            }
            var home = new Home(address, length, owner, last[dest]);
            Homes.Add(dest, home);
            if (owner == 0) continue;
            live.Add(home);
            if (!Releases.TryGetValue(home.Last, out var list)) Releases.Add(home.Last, list = new());
            list.Add(home);
        }
    }
}
