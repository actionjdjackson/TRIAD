using System.Text.Json;
using Triad.Language;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

internal static class AdaptivePressure
{
    public static void Run(string output, string revision, long tirBudget, long vmBudget)
    {
        const int page = ExpandedVmMemoryProfile.PageWords;
        const int frames = ExpandedVmMemoryProfile.FrameCount;
        const int n = 726;
        string[] policies = ["adaptive", "triple", "double", "three-halves", "direct"];
        File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
        { revision, schemaVersion = 1, mode = "adaptive-pilot", n, policies, page, frames, tirBudget, vmBudget,
          method = "Same fused adaptive instruction and preflight; host-only candidate filters; paired budgets; no timing" }));
        using var log = new StreamWriter(Path.Combine(output, "attempts.jsonl")) { AutoFlush = true };
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        int runs = 0;
        foreach (string workload in new[] { "equal", "three" })
        {
            string source = InterleavedPressure.Source(workload, n, (n + 2) / 3);
            File.WriteAllText(Path.Combine(output, workload + ".triad"), source);
            long expected = n * (n + 1L) / 2 * (workload == "equal" ? 3 : 6);
            var tir = TriadCompiler.CompileWithAdaptivePush(source).Validated;
            foreach (bool reclaim in new[] { false, true })
            {
                var image = TernaryVmBackend.Compile(tir, maxInstructions: tirBudget, expandedV5: true,
                    expandedStaticReclamation: reclaim, enableAdaptivePush: true).Image;
                int center = workload == "equal" ? 3 : 4;
                foreach (int pages in new[] { center - 1, center, center + 1 })
                foreach (int budget in new[] { center, center + 1, center + 2 })
                {
                    int pad = (frames - budget) * page - image.Words.Count;
                    var padded = new TernaryVmImage(image.Words.Concat(Enumerable.Repeat(halt, pad)), image.EntryPoint, 5);
                    int imagePages = (padded.Words.Count + page - 1) / page;
                    foreach (string policy in policies)
                    {
                        // Filter before deduplication: a fixed double policy must retain its own clamped candidate.
                        IEnumerable<(int Capacity, int Factor)> Candidates(int capacity)
                        {
                            if (capacity == 0) { yield return (1, 0); yield break; }
                            int[] factors = policy switch
                            { "triple" => [6], "double" => [4], "three-halves" => [3], "direct" => [6, 3], _ => [6, 4, 3] };
                            int previous = -1;
                            foreach (int factor in factors)
                            {
                                int next = (int)Math.Min(((long)capacity * factor + 1) / 2,
                                    ExpandedVmMemoryProfile.MaximumSingleWordArrayCapacity);
                                if (next <= capacity || next == previous) continue;
                                previous = next;
                                yield return (next, factor);
                            }
                        }
                        var vm = new ExpandedVmMachine(padded, stackLimit: (imagePages + pages + 1) * page,
                            enableAdaptivePush: true);
                        if (policy != "adaptive") vm.Heap.ResearchCandidates = Candidates;
                        if (vm.Snapshot().FreeFrames != budget || (vm.Layout.GuardStart - vm.Layout.HeapStart) / page != pages)
                            throw new InvalidOperationException("Budget mismatch.");
                        vm.Heap.AdaptiveMetrics = new();
                        var stop = vm.Run(vmBudget);
                        var s = vm.Snapshot();
                        var m = vm.Heap.AdaptiveMetrics!;
                        bool success = stop == TernaryVmStopReason.Halted;
                        long? value = success ? ToInt64(s.Registers[0]) : null;
                        vm.Heap.ValidateAllocationInvariants();
                        log.WriteLine(JsonSerializer.Serialize(new { workload, n, policy, reclaim, pages, budget,
                            success, stop = stop.ToString(), trap = vm.Trap?.ToString(), expected, value,
                            s.MachineSteps, s.ImageFrames, s.StackFrames, s.HeapFrames, s.FreeFrames,
                            vm.Heap.LiveCount, vm.Heap.LiveWords, metrics = m }));
                        if ((success ? value != expected : stop != TernaryVmStopReason.Trapped || vm.Trap != TernaryVmTrap.MemoryLimitExceeded) ||
                            m.Attempts != m.SpareSuccesses + m.GrowthSuccesses + m.Failures ||
                            m.Candidates != m.LogicalRejects + m.StagingRejects + m.AppendRejects + m.GrowthSuccesses ||
                            m.AppendStores != m.SpareSuccesses + m.GrowthSuccesses)
                            throw new InvalidOperationException($"Unexpected result: {workload}/{policy}/{reclaim}/{pages}/{budget}");
                        runs++;
                    }
                }
            }
        }
        File.WriteAllText(Path.Combine(output, "complete.json"), JsonSerializer.Serialize(new { runs }));
        Console.WriteLine($"Adaptive pilot completed: {runs} runs.");
    }
}
