using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Triad.Float;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using static Triad.TernaryVm.TernaryVmInteger;

/// <summary>Separate C4H experiment; never changes the archived integer runner.</summary>
internal static class FloatAdaptivePressure
{
    private const int Rounds = 726;
    private const int Stride = 243;
    private const int Trials = 7;
    private const int Warmups = 2;
    private static readonly string[] Formats = ["float", "floatp"];
    private static readonly string[] Workloads = ["dense", "mixed", "zero", "sparse"];
    private static readonly string[] Policies = ["adaptive", "triple", "double", "three-halves", "direct",
        "legacy-triple", "legacy-double", "legacy-three-halves"];
    private static readonly (int Pages, int Budget)[] Budgets = [(2, 3), (3, 4), (4, 5), (16, 16)];

    // Exact ternary fractions exercise a genuinely floating-point payload.
    // Check every element after all growth, including untouched-zero semantics.
    internal static string Source(string format, string workload)
    {
        string a = workload switch { "dense" or "mixed" => "positive", "sparse" => "av", _ => "zero" };
        string b = workload switch { "dense" => "negative", "sparse" => "bv", _ => "zero" };
        string pattern = workload == "sparse" ? """
            var av: TYPE = zero;
            var bv: TYPE = zero;
            if (i % 243 == 0) { av = positive; }
            if (i % 243 == 121) { bv = negative; }
            """.Replace("TYPE", format, StringComparison.Ordinal) : "";
        return $$"""
            func main() -> ti<27> {
                let positive: {{format}} = 1.0 / 3.0;
                let negative: {{format}} = -2.0 / 3.0;
                let zero: {{format}} = 0.0;
                var a: [{{format}}] = [];
                var b: [{{format}}] = [];
                var i: ti<27> = 0;
                while (i < {{Rounds}}) {
                    {{pattern}}
                    a.push({{a}});
                    b.push({{b}});
                    i = i + 1;
                }
                i = 0;
                var sum: ti<27> = 0;
                while (i < {{Rounds}}) {
                    {{pattern}}
                    let x: {{format}} = a[i];
                    let y: {{format}} = b[i];
                    if (x != {{a}}) { return -1; }
                    if (y != {{b}}) { return -1; }
                    if (x != zero) { sum = sum + i + 1; }
                    if (y != zero) { sum = sum - 2 * (i + 1); }
                    i = i + 1;
                }
                return sum;
            }
            """;
    }

    private static bool Nonzero(string workload, int slot, int i) => workload switch
    {
        "dense" => true,
        "mixed" => slot == 0,
        "zero" => false,
        "sparse" => i % Stride == (slot == 0 ? 0 : 121),
        _ => throw new ArgumentOutOfRangeException(nameof(workload))
    };

    private static long Checksum(string workload) => Enumerable.Range(0, Rounds)
        .Sum(i => (Nonzero(workload, 0, i) ? i + 1L : 0) - (Nonzero(workload, 1, i) ? 2L * (i + 1) : 0));

    private static bool IsLegacy(string policy) => policy.StartsWith("legacy-", StringComparison.Ordinal);

    private static ArrayGrowthPolicy Factor(string policy) => policy switch
    {
        "legacy-triple" => ArrayGrowthPolicy.Triple,
        "legacy-double" => ArrayGrowthPolicy.Double,
        "legacy-three-halves" => ArrayGrowthPolicy.ThreeHalves,
        _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };

    private static IEnumerable<(int Capacity, int Factor)> Candidates(string policy, int capacity)
    {
        if (capacity == 0) { yield return (1, 0); yield break; }
        int[] factors = policy switch
        {
            "triple" => [6], "double" => [4], "three-halves" => [3],
            "direct" => [6, 3], _ => throw new ArgumentOutOfRangeException(nameof(policy))
        };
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

    public static void Run(string output, string revision, long tirBudget, long vmBudget, bool timing)
    {
        const int page = ExpandedVmMemoryProfile.PageWords;
        const int frames = ExpandedVmMemoryProfile.FrameCount;
        File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
        {
            revision, schemaVersion = 1, mode = timing ? "float-adaptive-timing" : "float-adaptive-pilot",
            rounds = Rounds, stride = Stride, formats = Formats, workloads = Workloads, policies = Policies,
            budgets = Budgets.Select(b => new { pages = b.Pages, budget = b.Budget }),
            page, frames, tirBudget, vmBudget, runtime = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            trials = timing ? Trials : 0, warmups = timing ? Warmups : 0,
            method = "Paired budgets; exact ternary fractions; verify all guest cells after growth; fixed-factor fusion controls; separate fresh unprofiled Run-only timing"
        }));
        using var attempts = new StreamWriter(Path.Combine(output, "attempts.jsonl")) { AutoFlush = true };
        using var times = timing ? new StreamWriter(Path.Combine(output, "timing.jsonl")) { AutoFlush = true } : null;
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        int runs = 0, halts = 0, timingSamples = 0, group = 0;
        foreach (string format in Formats)
        foreach (string workload in Workloads)
        {
            string source = Source(format, workload);
            File.WriteAllText(Path.Combine(output, $"{format}-{workload}.triad"), source);
            long expected = Checksum(workload);
            var adaptive = TriadCompiler.CompileWithAdaptivePush(source).Validated;
            var t = new TirInterpreter();
            Require((long)t.Run(adaptive, tirBudget).Number == expected, "adaptive TIR oracle");
            var legacyPrograms = Policies.Where(IsLegacy).ToDictionary(p => p,
                p => TriadCompiler.CompileWithGrowingPush(source, Factor(p)).Validated);
            foreach (var program in legacyPrograms.Values)
                Require((long)t.Run(program, tirBudget).Number == expected, "legacy TIR oracle");
            var ff = format == "float" ? new FloatFormat(18, 9) : new FloatFormat(21, 6);
            long positive = ToInt64(TernaryVmFloatCodec.EncodeReference(
                FloatRounder.Round(new Rational(1, 3), ff, TieMode.EvenRank)));
            long negative = ToInt64(TernaryVmFloatCodec.EncodeReference(
                FloatRounder.Round(new Rational(-2, 3), ff, TieMode.EvenRank)));
            int tag = format == "float" ? 30 : 31;
            foreach (bool reclaim in new[] { false, true })
            {
                var fused = TernaryVmBackend.Compile(adaptive, maxInstructions: tirBudget,
                    expandedV5: true, expandedStaticReclamation: reclaim, enableAdaptivePush: true).Image;
                var originals = legacyPrograms.ToDictionary(p => p.Key,
                    p => TernaryVmBackend.Compile(p.Value, maxInstructions: tirBudget,
                        expandedV5: true, expandedStaticReclamation: reclaim).Image);
                foreach (var (pages, budget) in Budgets)
                {
                    // Rotate policy order between groups; if timing, interleave individual trials.
                    var ordered = Policies.Skip(group % Policies.Length).Concat(Policies.Take(group % Policies.Length)).ToArray();
                    group++;
                    var successful = new List<(string Policy, Func<ExpandedVmMachine> Create,
                        ExpandedVmSnapshot Snapshot, int LiveCount, int LiveWords, double[] Samples)>();
                    foreach (string policy in ordered)
                    {
                        bool legacy = IsLegacy(policy);
                        var image = legacy ? originals[policy] : fused;
                        int padding = (frames - budget) * page - image.Words.Count;
                        Require(padding >= 0, "image exceeds controlled budget");
                        var padded = new TernaryVmImage(image.Words.Concat(Enumerable.Repeat(halt, padding)), image.EntryPoint, 5, image.ResultFormat);
                        int imagePages = frames - budget;
                        ExpandedVmMachine Create(bool profile)
                        {
                            var vm = new ExpandedVmMachine(padded, stackLimit: (imagePages + pages + 1) * page,
                                enableAdaptivePush: !legacy, profileGrowth: profile && legacy);
                            if (!legacy && policy != "adaptive") vm.Heap.ResearchCandidates = cap => Candidates(policy, cap);
                            if (profile && !legacy) vm.Heap.AdaptiveMetrics = new();
                            Require(vm.Snapshot().FreeFrames == budget &&
                                vm.Layout.GuardStart - vm.Layout.HeapStart == pages * page, "budget mismatch");
                            return vm;
                        }
                        var vm = Create(true);
                        var stop = vm.Run(vmBudget);
                        var s = vm.Snapshot();
                        bool success = stop == TernaryVmStopReason.Halted;
                        long? value = success ? ToInt64(s.Registers[0]) : null;
                        var m = vm.Heap.AdaptiveMetrics;
                        var g = vm.GrowthMetrics;
                        attempts.WriteLine(JsonSerializer.Serialize(new { format, workload, n = Rounds, policy, reclaim, pages, budget,
                            success, stop = stop.ToString(), trap = vm.Trap?.ToString(), expected, value,
                            s.MachineSteps, s.ImageFrames, s.StackFrames, s.HeapFrames, s.FreeFrames,
                            vm.Heap.LiveCount, vm.Heap.LiveWords, metrics = m, legacyMetrics = g, codeWords = image.Words.Count }));
                        Require(success ? value == expected && vm.Trap is null :
                            stop == TernaryVmStopReason.Trapped && vm.Trap == TernaryVmTrap.MemoryLimitExceeded,
                            $"unexpected guest result: {format}/{workload}/{reclaim}/{pages}/{budget}/{policy}");
                        Require(budget != 16 || success, "ample control must halt");
                        Require(s.ImageFrames == imagePages && s.HeapFrames + s.StackFrames + s.FreeFrames == budget,
                            "frame accounting");
                        vm.Heap.ValidateAllocationInvariants();
                        if (legacy)
                            Require(g is not null && g.Requests == g.Relocations + g.NoOps + g.Failures &&
                                (!success || (g.Failures == 0 && g.NoOps == 0)), "legacy accounting");
                        else
                            Require(m is not null && m.Attempts == m.SpareSuccesses + m.GrowthSuccesses + m.Failures &&
                                m.Candidates == m.LogicalRejects + m.StagingRejects + m.AppendRejects + m.GrowthSuccesses &&
                                m.AppendStores == m.SpareSuccesses + m.GrowthSuccesses &&
                                (!success || (m.Failures == 0 && m.AppendStores == 2L * Rounds)), "adaptive accounting");
                        if (success)
                        {
                            halts++;
                            VerifyRetained(vm, reclaim, tag, workload, positive, negative);
                            if (timing)
                                successful.Add((policy, () => Create(false), s, vm.Heap.LiveCount, vm.Heap.LiveWords, new double[Trials]));
                        }
                        runs++;
                    }
                    if (timing)
                    {
                        // Alternate traversal direction and rotate every trial, rather than timing one policy in a block.
                        for (int trial = -Warmups; trial < Trials; trial++)
                        for (int j = 0; j < successful.Count; j++)
                        {
                            int shift = (trial + Warmups) % successful.Count;
                            int k = (trial + Warmups) % 2 == 0 ? (shift + j) % successful.Count
                                : (shift + successful.Count - j) % successful.Count;
                            var c = successful[k];
                            var fresh = c.Create();
                            long start = Stopwatch.GetTimestamp();
                            var stop = fresh.Run(vmBudget);
                            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            var s = fresh.Snapshot();
                            Require(stop == TernaryVmStopReason.Halted && fresh.Trap is null && ToInt64(s.Registers[0]) == expected &&
                                c.Snapshot.MachineSteps == s.MachineSteps && c.Snapshot.FreeFrames == s.FreeFrames &&
                                c.Snapshot.HeapFrames == s.HeapFrames && c.Snapshot.StackFrames == s.StackFrames &&
                                c.LiveCount == fresh.Heap.LiveCount && c.LiveWords == fresh.Heap.LiveWords, "unprofiled result mismatch");
                            fresh.Heap.ValidateAllocationInvariants();
                            VerifyRetained(fresh, reclaim, tag, workload, positive, negative);
                            if (trial >= 0)
                            {
                                Require(double.IsFinite(ms) && ms > 0, "invalid timing");
                                c.Samples[trial] = ms;
                                timingSamples++;
                            }
                        }
                        foreach (var c in successful)
                            times!.WriteLine(JsonSerializer.Serialize(new { format, workload, n = Rounds, policy = c.Policy, reclaim, pages, budget,
                                samples = c.Samples, medianMs = c.Samples.Order().ElementAt(Trials / 2),
                                c.Snapshot.MachineSteps }));
                    }
                    Console.WriteLine($"{format}/{workload}/reclaim={reclaim}/{pages}p/{budget}f: {runs} profiles");
                }
            }
        }
        File.WriteAllText(Path.Combine(output, "complete.json"), JsonSerializer.Serialize(new { runs, halts, timingSamples }));
        Console.WriteLine($"Float adaptive experiment completed: {runs} profiles, {halts} halts, {timingSamples} recorded samples.");
    }

    private static void VerifyRetained(ExpandedVmMachine vm, bool reclaim, int tag, string workload, long positive, long negative)
    {
        // Reclamation may reuse/release handles; the source checks every typed load regardless.
        if (reclaim) return;
        Require(vm.Heap.LiveCount == 4, "retained literal/array identities");
        long total = 0;
        for (int id = 0; id < 4; id++)
        {
            var handle = new ExpandedVmHandle(id, 1);
            long Read(int offset) => ToInt64(vm.Heap.Read(handle, offset));
            bool literal = id % 2 == 0;
            long capacity = Read(1);
            Require(Read(0) == (literal ? 0 : Rounds) && Read(2) == tag &&
                (literal ? capacity == 0 : capacity >= Rounds), "retained header mismatch");
            total += capacity + 3;
            if (literal) continue;
            int slot = id / 2;
            for (int i = 0; i < Rounds; i++)
                Require(Read(i + 3) == (Nonzero(workload, slot, i) ? (slot == 0 ? positive : negative) : 0),
                    "raw float payload mismatch");
        }
        Require(vm.Heap.LiveWords == total, "retained logical words");
    }

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
}
