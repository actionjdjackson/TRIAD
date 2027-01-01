using Triad.Tir;

namespace Triad.TernaryVm;

// Closed, block-local lifetimes. Both operands and destination of a copy
// must fit simultaneously. A buffer can be reused only on the next instruction.
/// <summary>
/// Compile-time planner for bounded local M1 buffer placement and last-use cleanup; uses closed
/// instruction lifetimes to keep copy sources disjoint from results until cleanup.
/// </summary>
internal sealed class M1LocalPlan
{
    /// <summary>
    /// Records a block-local buffer's word address, length, owner-home number and final
    /// instruction of use.
    /// </summary>
    /// <param name="Address">Planned logical base word address.</param>
    /// <param name="Length">Known length in words, or a sentinel indicating negative/excessive allocation length.</param>
    /// <param name="Owner">Positive reusable owner-home index for valid nonempty buffers; zero otherwise.</param>
    /// <param name="Last">Inclusive last instruction index using this buffer.</param>
    internal sealed record Home(int Address, int Length, int Owner, int Last);
    /// <summary>
    /// SSA buffer names mapped to their compile-time extent and owner homes.
    /// </summary>
    internal Dictionary<string, Home> Homes { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// Last-use instruction indices mapped to the owner homes to release after each
    /// instruction.
    /// </summary>
    internal Dictionary<int, List<Home>> Releases { get; } = new();

    /// <summary>
    /// Compute closed block-local lifetimes and first-fit address and owner homes, keeping
    /// copies' input and output simultaneously live until cleanup.
    /// </summary>
    /// <param name="block">Validated TIR block whose buffer uses must be local.</param>
    /// <param name="first">First permitted logical buffer word address.</param>
    /// <param name="capacity">Available local arena size in words.</param>
    /// <exception cref="NotSupportedException">A buffer is used outside its defining block or allocation count is not a local constant.</exception>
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
