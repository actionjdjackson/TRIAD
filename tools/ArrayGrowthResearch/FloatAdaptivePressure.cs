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
    /// <summary>Generates a float array growth and payload-validation guest program.</summary>
    /// <param name="format">TRIAD float or floatp type spelling.</param>
    /// <param name="workload">Dense, mixed, zero or sparse density pattern.</param>
    /// <returns>Complete TRIAD source with its expected-value checks.</returns>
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

    /// <summary>
    /// Determines whether a generated float array element should be nonzero.
    /// </summary>
    /// <param name="workload">Density pattern: dense, mixed, zero or sparse.</param>
    /// <param name="slot">Array index, zero for A and one for B.</param>
    /// <param name="i">Zero-based append round.</param>
    /// <returns>True when the selected cell contains a nonzero fraction.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Unknown workload.</exception>
    private static bool Nonzero(string workload, int slot, int i) => workload switch
    {
        "dense" => true,
        "mixed" => slot == 0,
        "zero" => false,
        "sparse" => i % Stride == (slot == 0 ? 0 : 121),
        _ => throw new ArgumentOutOfRangeException(nameof(workload))
    };

    /// <summary>
    /// Computes the independent integer checksum of the expected nonzero positions in both arrays.
    /// </summary>
    /// <param name="workload">Density pattern used by the generated guest.</param>
    /// <returns>Signed weighted sum of the positions.</returns>
    private static long Checksum(string workload) => Enumerable.Range(0, Rounds)
        .Sum(i => (Nonzero(workload, 0, i) ? i + 1L : 0) - (Nonzero(workload, 1, i) ? 2L * (i + 1) : 0));

    /// <summary>
    /// Identifies a legacy fixed-growth compiler policy by its name.
    /// </summary>
    /// <param name="policy">Experiment policy label.</param>
    /// <returns>True for labels with the legacy- prefix.</returns>
    private static bool IsLegacy(string policy) => policy.StartsWith("legacy-", StringComparison.Ordinal);

    /// <summary>
    /// Maps a legacy policy label to its compiler growth factor.
    /// </summary>
    /// <param name="policy">Legacy policy name.</param>
    /// <returns>Corresponding fixed growth policy.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Unknown legacy policy.</exception>
    private static ArrayGrowthPolicy Factor(string policy) => policy switch
    {
        "legacy-triple" => ArrayGrowthPolicy.Triple,
        "legacy-double" => ArrayGrowthPolicy.Double,
        "legacy-three-halves" => ArrayGrowthPolicy.ThreeHalves,
        _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };

    /// <summary>
    /// Enumerates the candidate capacities permitted by a fixed or direct fused policy, clamping
    /// and deduplicating them.
    /// </summary>
    /// <param name="policy">Fused policy name.</param>
    /// <param name="capacity">Current capacity in elements.</param>
    /// <returns>Ordered pairs of proposed capacity and twice the growth factor (zero for the initial allocation).</returns>
    /// <exception cref="ArgumentOutOfRangeException">Unknown policy for a nonempty array.</exception>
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

    /// <summary>
    /// Compares float and floatp adaptive and legacy configurations against exact reference values,
    /// logging pressure outcomes and optionally timing.
    /// </summary>
    /// <param name="output">Existing experiment output directory.</param>
    /// <param name="revision">Revision label for the manifest.</param>
    /// <param name="tirBudget">Instruction limit for TIR compilation and reference evaluation.</param>
    /// <param name="vmBudget">Guest instruction limit per run.</param>
    /// <param name="timing">Whether to collect separate unprofiled timing samples.</param>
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
                        // Create a fresh machine for this policy and the padded image; profile
                        // selects growth instrumentation. Return the initialized VM with the
                        // prescribed budget.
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

    /// <summary>
    /// Checks retained heap headers, element encodings and reclamation state after the guest
    /// finishes.
    /// </summary>
    /// <param name="vm">Completed expanded VM.</param>
    /// <param name="reclaim">Whether static reclamation was enabled.</param>
    /// <param name="tag">Expected protected float element type tag.</param>
    /// <param name="workload">Expected density pattern.</param>
    /// <param name="positive">Encoded positive fraction word.</param>
    /// <param name="negative">Encoded negative fraction word.</param>
    private static void VerifyRetained(ExpandedVmMachine vm, bool reclaim, int tag, string workload, long positive, long negative)
    {
        // Reclamation may reuse/release handles; the source checks every typed load regardless.
        if (reclaim) return;
        Require(vm.Heap.LiveCount == 4, "retained literal/array identities");
        long total = 0;
        for (int id = 0; id < 4; id++)
        {
            var handle = new ExpandedVmHandle(id, 1);
            // Read and decode the signed integer representation of the word at offset within the
            // current retained handle.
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

    /// <summary>
    /// Rejects an experiment whose checked invariant is false.
    /// </summary>
    /// <param name="ok">Condition that must hold.</param>
    /// <param name="detail">Failure diagnostic.</param>
    /// <exception cref="InvalidOperationException">The condition is false.</exception>
    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
}
