using Triad.Language;
using Triad.TernaryVm;

internal static class LogicalPressure
{
    internal sealed record Replay(int HighWater, int PeakWords, int LiveWords, int Completed,
        int Slot, int RequestWords, int FreeWords, int LargestGap)
    {
        public string Outcome => RequestWords == 0 ? "success" :
            FreeWords >= RequestWords ? "fragmentation" : "shortage";
    }

    internal sealed record Boundary(int Words, int Pages, Replay Below, Replay At);

    internal static Boundary Predict(List<(int Slot, int Value)> events, int slots,
        bool phased, ArrayGrowthPolicy policy)
    {
        const int page = ExpandedVmMemoryProfile.PageWords;
        const int header = ExpandedVmMemoryProfile.ArrayHeaderWords;
        var full = Run(ExpandedVmMemoryProfile.LogicalWords);
        int words = full.HighWater;
        int pages = (words + page - 1) / page;
        var below = Run((pages - 1) * page);
        var at = Run(pages * page);
        if (full.RequestWords != 0 || Run(words - 1).RequestWords == 0 ||
            Run(words).RequestWords != 0 || below.RequestWords == 0 || at.RequestWords != 0 ||
            at.HighWater != words || at.PeakWords != full.PeakWords)
            throw new InvalidOperationException("Logical boundary replay disagrees.");
        return new(words, pages, below, at);

        Replay Run(int size)
        {
            var arena = new ExpandedVmLogicalAllocator(0, size);
            int[] addresses = new int[slots], lengths = new int[slots], caps = new int[slots];
            int high = 0, peak = 0, completed = 0, declared = 0;
            bool Take(int amount, out int start)
            {
                if (!arena.TryAllocate(amount, out start)) return false;
                high = Math.Max(high, start + amount);
                peak = Math.Max(peak, arena.LiveWords);
                return true;
            }

            Replay Finish(int slot, int request)
            {
                arena.ValidateInvariants();
                if (request > 0 && arena.LargestFreeExtent >= request)
                    throw new InvalidOperationException("Rejected an available extent.");
                return new(high, peak, arena.LiveWords, completed, slot, request,
                    arena.FreeWords, arena.LargestFreeExtent);
            }

            void Declare()
            {
                if (!Take(header, out _) || !Take(header, out addresses[declared]))
                    throw new InvalidOperationException("Unexpected declaration failure at boundary.");
                declared++;
            }

            while (declared < (phased ? 2 : slots)) Declare();
            foreach (var (k, _) in events)
            {
                // A new phase declares its local B before appending to persistent A.
                if (phased && k == 0 && events[completed + 1].Slot == declared) Declare();
                if (lengths[k] == caps[k])
                {
                    int c = caps[k];
                    int next = c == 0 ? 1 : policy switch
                    {
                        ArrayGrowthPolicy.ThreeHalves => c + (c + 1) / 2,
                        ArrayGrowthPolicy.Double => 2 * c,
                        ArrayGrowthPolicy.Triple => 3 * c,
                        _ => throw new ArgumentOutOfRangeException(nameof(policy))
                    };
                    if (!Take(next + header, out int destination)) return Finish(k, next + header);
                    arena.Release(addresses[k]);
                    addresses[k] = destination;
                    caps[k] = next;
                }
                lengths[k]++;
                completed++;
            }
            return Finish(-1, 0);
        }
    }
}
