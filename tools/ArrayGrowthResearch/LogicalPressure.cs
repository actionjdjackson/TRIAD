using Triad.Language;
using Triad.TernaryVm;

/// <summary>
/// Replays first-fit array allocations independently of guest execution to predict contiguous
/// logical heap thresholds.
/// </summary>
internal static class LogicalPressure
{
    /// <summary>
    /// Captures the high-water end, peak and remaining live words, completed append count, failed
    /// slot and request size, and free-space geometry from one bounded replay.
    /// </summary>
    /// <param name="HighWater">Highest exclusive end address allocated.</param>
    /// <param name="PeakWords">Peak simultaneously live words, including staging.</param>
    /// <param name="LiveWords">Live words when the replay stopped.</param>
    /// <param name="Completed">Number of committed append events.</param>
    /// <param name="Slot">Slot associated with failure, or -1 on success.</param>
    /// <param name="RequestWords">Rejected extent size including header, or zero on success.</param>
    /// <param name="FreeWords">Aggregate free words at stop.</param>
    /// <param name="LargestGap">Largest contiguous free extent in words.</param>
    internal sealed record Replay(int HighWater, int PeakWords, int LiveWords, int Completed,
        int Slot, int RequestWords, int FreeWords, int LargestGap)
    {
        /// <summary>Classifies success, fragmentation, or aggregate shortage for the recorded request.</summary>
        public string Outcome => RequestWords == 0 ? "success" :
            FreeWords >= RequestWords ? "fragmentation" : "shortage";
    }

    /// <summary>
    /// Pairs the exact word threshold and rounded page threshold with replay results immediately
    /// below and at the page boundary.
    /// </summary>
    /// <param name="Words">Minimum contiguous arena length in words for this trace.</param>
    /// <param name="Pages">Minimum whole pages covering the threshold.</param>
    /// <param name="Below">Replay one page below the threshold.</param>
    /// <param name="At">Replay at the rounded threshold.</param>
    internal sealed record Boundary(int Words, int Pages, Replay Below, Replay At);

    /// <summary>
    /// Replays allocation order and verifies the exact smallest arena and adjacent page budgets for
    /// the trace.
    /// </summary>
    /// <param name="events">Ordered append events containing slot and value; allocation depends on slot, not payload.</param>
    /// <param name="slots">Total number of array slots in the trace.</param>
    /// <param name="phased">Whether declarations occur at phase boundaries.</param>
    /// <param name="policy">Fixed growth factor used for full arrays.</param>
    /// <returns>Exact word and rounded page thresholds with failure and success replays.</returns>
    /// <exception cref="InvalidOperationException">Boundary replay disagrees with the predicted threshold.</exception>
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

        // Simulate the trace in an arena of size words, allocating a new extent before releasing
        // the old one; return the first rejected request or completion snapshot.
        Replay Run(int size)
        {
            var arena = new ExpandedVmLogicalAllocator(0, size);
            int[] addresses = new int[slots], lengths = new int[slots], caps = new int[slots];
            int high = 0, peak = 0, completed = 0, declared = 0;
            // Try allocating amount words, returning success and the out start address; update
            // high-water and peak live-word accounting only on success.
            bool Take(int amount, out int start)
            {
                if (!arena.TryAllocate(amount, out start)) return false;
                high = Math.Max(high, start + amount);
                peak = Math.Max(peak, arena.LiveWords);
                return true;
            }

            // Validate allocator invariants and capture the outcome for slot and request (zero
            // request denotes success); reject an unexpected allocation failure.
            Replay Finish(int slot, int request)
            {
                arena.ValidateInvariants();
                if (request > 0 && arena.LargestFreeExtent >= request)
                    throw new InvalidOperationException("Rejected an available extent.");
                return new(high, peak, arena.LiveWords, completed, slot, request,
                    arena.FreeWords, arena.LargestFreeExtent);
            }

            // Allocate the two empty headers for the next declaration and advance the declaration
            // cursor; fail on an unexpected declaration failure.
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
