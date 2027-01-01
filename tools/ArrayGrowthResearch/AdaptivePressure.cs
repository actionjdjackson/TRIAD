using System.Text.Json;
using Triad.Language;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

/// <summary>
/// Compares adaptive and fixed growth candidate policies under matched logical page and physical
/// frame limits.
/// </summary>
internal static class AdaptivePressure
{
    /// <summary>
    /// Runs the selected workload matrix, validates outcomes and records attempts plus optional
    /// unprofiled timing samples.
    /// </summary>
    /// <param name="output">Existing directory for fresh experiment artifacts.</param>
    /// <param name="revision">Source revision recorded in the manifest.</param>
    /// <param name="tirBudget">Maximum TIR instructions supplied to compilation.</param>
    /// <param name="vmBudget">Maximum guest steps per run.</param>
    /// <param name="expanded">Include the larger matrix of lengths and workloads.</param>
    /// <param name="legacyComparison">Include original unfused fixed-growth compiler paths.</param>
    /// <param name="timing">Collect separate fresh-machine timing samples on successful cases.</param>
    public static void Run(string output, string revision, long tirBudget, long vmBudget, bool expanded = false, bool legacyComparison = false, bool timing = false)
    {
        const int page = ExpandedVmMemoryProfile.PageWords;
        const int frames = ExpandedVmMemoryProfile.FrameCount;
        int[] lengths = expanded ? [243, 486, 726, 972] : [726];
        string[] workloads = expanded ? ["equal", "three", "asymmetric", "mixed", "phased"] : ["equal", "three"];
        string[] policies = ["adaptive", "triple", "double", "three-halves", "direct"];
        if (legacyComparison) policies = [.. policies, "legacy-triple", "legacy-double", "legacy-three-halves"];
        File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
        { revision, schemaVersion = 1, mode = legacyComparison ? "adaptive-legacy" : expanded ? "adaptive-expanded" : "adaptive-pilot", n = expanded ? (int?)null : 726, lengths, workloads, policies, page, frames, tirBudget, vmBudget,
          method = legacyComparison ? "Fused and original fixed-growth compiler paths; matched budgets; no timing" : "Same fused adaptive instruction and preflight; host-only candidate filters; paired budgets; no timing" }));
        using var log = new StreamWriter(Path.Combine(output, "attempts.jsonl")) { AutoFlush = true };
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        int runs = 0;
        const int trials = 7;
        using var timingLog = timing ? new StreamWriter(Path.Combine(output, "timing.jsonl")) { AutoFlush = true } : null;
        if (timing) File.WriteAllText(Path.Combine(output, "timing-manifest.json"), JsonSerializer.Serialize(new { trials, warmups = 2, runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, os = System.Runtime.InteropServices.RuntimeInformation.OSDescription, architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(), method = "Run only; fresh VM; profiling disabled; rotating policy order per configuration; successful cases only" }));
        foreach (int n in lengths)
        foreach (string workload in workloads)
        {
            string source = InterleavedPressure.Source(workload, n, (n + 2) / 3);
            File.WriteAllText(Path.Combine(output, (expanded ? $"{workload}-{n}" : workload) + ".triad"), source);
            long expected = n * (n + 1L) / 2;
            expected += workload switch
            {
                "three" => 5 * expected,
                "mixed" => 0,
                "asymmetric" => Enumerable.Range(0, n).Where(i => i % 3 == 0).Sum(i => 2L * (i + 1)),
                _ => 2 * expected
            };
            var tir = TriadCompiler.CompileWithAdaptivePush(source).Validated;
            foreach (bool reclaim in new[] { false, true })
            {
                var image = TernaryVmBackend.Compile(tir, maxInstructions: tirBudget, expandedV5: true,
                    expandedStaticReclamation: reclaim, enableAdaptivePush: true).Image;
                int center = workload == "three" ? 4 : 3;
                if (expanded) center = Math.Max(2, (center * n + 725) / 726);
                foreach (int pages in new[] { center - 1, center, center + 1 })
                foreach (int budget in new[] { center, center + 1, center + 2 })
                {
                    foreach (string policy in policies.Skip(timing ? runs / policies.Length % policies.Length : 0).Concat(policies.Take(timing ? runs / policies.Length % policies.Length : 0)).ToArray())
                    {
                    bool legacy = policy.StartsWith("legacy-", StringComparison.Ordinal);
                    var selectedImage = legacy ? TernaryVmBackend.Compile(
                        TriadCompiler.CompileWithGrowingPush(source, policy switch
                        { "legacy-triple" => ArrayGrowthPolicy.Triple, "legacy-double" => ArrayGrowthPolicy.Double, _ => ArrayGrowthPolicy.ThreeHalves }).Validated,
                        maxInstructions: tirBudget, expandedV5: true, expandedStaticReclamation: reclaim).Image : image;
                    int pad = (frames - budget) * page - selectedImage.Words.Count;
                    var padded = new TernaryVmImage(selectedImage.Words.Concat(Enumerable.Repeat(halt, pad)), selectedImage.EntryPoint, 5);
                    int imagePages = (padded.Words.Count + page - 1) / page;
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
                            enableAdaptivePush: !legacy, profileGrowth: legacy);
                        if (!legacy && policy != "adaptive") vm.Heap.ResearchCandidates = Candidates;
                        if (vm.Snapshot().FreeFrames != budget || (vm.Layout.GuardStart - vm.Layout.HeapStart) / page != pages)
                            throw new InvalidOperationException("Budget mismatch.");
                        if (!legacy) vm.Heap.AdaptiveMetrics = new();
                        var stop = vm.Run(vmBudget);
                        var s = vm.Snapshot();
                        var m = vm.Heap.AdaptiveMetrics;
                        bool success = stop == TernaryVmStopReason.Halted;
                        long? value = success ? ToInt64(s.Registers[0]) : null;
                        vm.Heap.ValidateAllocationInvariants();
                        log.WriteLine(JsonSerializer.Serialize(new { workload, n, policy, reclaim, pages, budget,
                            success, stop = stop.ToString(), trap = vm.Trap?.ToString(), expected, value,
                            s.MachineSteps, s.ImageFrames, s.StackFrames, s.HeapFrames, s.FreeFrames,
                            vm.Heap.LiveCount, vm.Heap.LiveWords, metrics = m, legacyMetrics = vm.GrowthMetrics, codeWords = selectedImage.Words.Count }));
                        if ((success ? value != expected : stop != TernaryVmStopReason.Trapped || vm.Trap != TernaryVmTrap.MemoryLimitExceeded) ||
                            (!legacy && (m!.Attempts != m.SpareSuccesses + m.GrowthSuccesses + m.Failures ||
                            m.Candidates != m.LogicalRejects + m.StagingRejects + m.AppendRejects + m.GrowthSuccesses ||
                            m.AppendStores != m.SpareSuccesses + m.GrowthSuccesses)) ||
                            (legacy && vm.GrowthMetrics!.Requests != vm.GrowthMetrics.Relocations + vm.GrowthMetrics.NoOps + vm.GrowthMetrics.Failures))
                            throw new InvalidOperationException($"Unexpected result: {workload}/{policy}/{reclaim}/{pages}/{budget}");
                        if (timing && success)
                        {
                            var samples = new double[trials];
                            for (int trial = -2; trial < trials; trial++)
                            {
                                var fresh = new ExpandedVmMachine(padded, stackLimit: (imagePages + pages + 1) * page,
                                    enableAdaptivePush: !legacy, profileGrowth: false);
                                if (!legacy && policy != "adaptive") fresh.Heap.ResearchCandidates = Candidates;
                                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                                var timedStop = fresh.Run(vmBudget);
                                double ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                                var snapshot = fresh.Snapshot();
                                if (timedStop != stop || ToInt64(snapshot.Registers[0]) != expected || snapshot.MachineSteps != s.MachineSteps)
                                    throw new InvalidOperationException("Unprofiled execution mismatch.");
                                fresh.Heap.ValidateAllocationInvariants();
                                if (trial >= 0) samples[trial] = ms;
                            }
                            timingLog!.WriteLine(JsonSerializer.Serialize(new { workload, n, policy, reclaim, pages, budget, samples, medianMs = samples.OrderBy(x => x).ElementAt(trials / 2), s.MachineSteps }));
                        }
                        runs++;
                    }
                }
            }
        }
        File.WriteAllText(Path.Combine(output, "complete.json"), JsonSerializer.Serialize(new { runs }));
        Console.WriteLine($"Adaptive experiment completed: {runs} runs.");
    }
}
