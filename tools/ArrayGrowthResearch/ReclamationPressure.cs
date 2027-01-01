using System.Text.Json;
using Triad.Language;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

/// <summary>
/// Measures paired expanded-VM images with and without static reclamation under physical and
/// contiguous logical constraints.
/// </summary>
internal static class ReclamationPressure
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const int Frames = ExpandedVmMemoryProfile.FrameCount;
    /// <summary>
    /// Captures the successful run's working-frame peak, heap word peak, remaining handles and
    /// words, resident heap frames, steps and relocation traffic.
    /// </summary>
    /// <param name="WorkingFrames">Peak stack-plus-heap frames excluding the image.</param>
    /// <param name="PeakWords">Peak logical heap words.</param>
    /// <param name="Handles">Live handles at halt.</param>
    /// <param name="Words">Live logical heap words at halt.</param>
    /// <param name="ResidentPages">Resident heap frames at halt.</param>
    /// <param name="Steps">Guest execution steps.</param>
    /// <param name="Relocations">Successful growth relocations.</param>
    /// <param name="Copied">Live elements relocated.</param>
    /// <param name="Written">Nonzero payload words written during relocation.</param>
    private sealed record Result(int WorkingFrames, int PeakWords, int Handles, int Words,
        int ResidentPages, long Steps, long Relocations, long Copied, long Written);

    /// <summary>
    /// Runs paired lifetime workloads and checks boundary probes against each unconstrained
    /// control.
    /// </summary>
    /// <param name="output">Existing experiment directory.</param>
    /// <param name="revision">Revision label for the manifest.</param>
    /// <param name="tirBudget">Maximum TIR instructions supplied to compilation.</param>
    /// <param name="vmBudget">Maximum guest steps per run.</param>
    public static void Run(string output, string revision, long tirBudget, long vmBudget)
    {
        int[] targets = [726, 729, 730, 2187, 2188, 10000];
        string[] workloads = ["equal", "asymmetric", "three", "mixed", "phased"];
        var policies = Enum.GetValues<ArrayGrowthPolicy>();
        // Serialize data to a named indented JSON file inside the experiment directory.
        void Save(string file, object data) =>
            File.WriteAllText(Path.Combine(output, file), JsonSerializer.Serialize(data,
                new JsonSerializerOptions { WriteIndented = true }));
        Save("manifest.json", new { revision, mode = "reclamation", schemaVersion = 1,
            targets, workloads, positiveControl = "local-243", policies = policies.Select(p => p.ToString()),
            staticReclamation = new[] { false, true }, tirBudget, vmBudget, pageWords = Page,
            totalFrames = Frames, method = "Paired controls, adjacent physical probes, logical bisection" });
        using var log = new StreamWriter(Path.Combine(output, "attempts.jsonl")) { AutoFlush = true };
        using var csv = new StreamWriter(Path.Combine(output, "thresholds.csv")) { AutoFlush = true };
        csv.WriteLine("Workload,Target,Policy,Reclaim,MinimumFrames,MinimumPages,PeakLogicalWords," +
            "LiveCount,LiveWords,ResidentPages,ImageFrames,Steps,Relocations,ElementsRelocated,NonzeroWritten");
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        int pairs = 0, runs = 0;
        const string local = "func main() -> ti<12> { var i: ti<12> = 0; var sum: ti<12> = 0; " +
            "while (i < 243) { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); " +
            "sum = sum + a[2]; i = i + 1; } return sum; }";
        Measure("local", 243, local, 729);
        foreach (int n in targets)
        foreach (string workload in workloads)
        {
            int chunk = (n + 2) / 3;
            long sum = n * (n + 1L) / 2;
            long expected = workload switch
            {
                "asymmetric" => sum + chunk * (3L * chunk - 1),
                "mixed" => sum,
                "three" => 6 * sum,
                _ => 3 * sum
            };
            Measure(workload, n, InterleavedPressure.Source(workload, n, chunk), expected);
        }
        Save("complete.json", new { pairs, runs });

        // Compile source for each fixed policy and reclamation setting, validate expected checksum,
        // and record the physical and logical thresholds for workload and target.
        void Measure(string workload, int target, string source, long expected)
        {
            File.WriteAllText(Path.Combine(output, $"{workload}-{target}.triad"), source);
            foreach (var policy in policies)
            {
                var tir = TriadCompiler.CompileWithGrowingPush(source, policy).Validated;
                Result? baseline = null;
                foreach (bool reclaim in new[] { false, true })
                {
                    var image = TernaryVmBackend.Compile(tir, maxInstructions: tirBudget,
                        expandedV5: true, expandedStaticReclamation: reclaim).Image;
                    int imageFrames = (image.Words.Count + Page - 1) / Page;
                    string label = $"{workload}/{target}/{policy}/reclaim={reclaim}";
                    // Reject a failed condition ok with diagnostic detail qualified by the current
                    // paired configuration.
                    void Require(bool ok, string detail)
                    {
                        if (!ok) throw new InvalidOperationException($"{label}: {detail}");
                    }

                    // Run a control, physical-frame or logical-page probe as selected by kind and
                    // budget; return the successful measurements or null for an expected memory
                    // trap.
                    Result? Probe(string kind, int budget)
                    {
                        var program = image;
                        int limit = ExpandedVmLayout.DefaultStackLimit;
                        if (kind == "physical")
                        {
                            int pad = (Frames - budget) * Page - image.Words.Count;
                            program = new TernaryVmImage(image.Words.Concat(Enumerable.Repeat(halt, pad)),
                                image.EntryPoint, 5);
                        }
                        if (kind == "logical") limit = (imageFrames + budget + 1) * Page;
                        var vm = new ExpandedVmMachine(program, stackLimit: limit, profileGrowth: true);
                        int available = vm.Snapshot().FreeFrames;
                        int pages = (vm.Layout.GuardStart - vm.Layout.HeapStart) / Page;
                        Require(kind != "physical" || available == budget, "frame budget");
                        Require(kind != "logical" || pages == budget, "page budget");
                        var stop = vm.Run(vmBudget);
                        var s = vm.Snapshot();
                        var m = vm.GrowthMetrics!;
                        bool success = stop == TernaryVmStopReason.Halted;
                        long? value = success ? ToInt64(s.Registers[0]) : null;
                        int peak = m.PeakAllocatedFrames - s.ImageFrames;
                        runs++;
                        log.WriteLine(JsonSerializer.Serialize(new { Workload = workload, Target = target,
                            Policy = policy.ToString(), Reclaim = reclaim, Kind = kind, AvailableFrames = available,
                            HeapPages = pages, Success = success, Stop = stop.ToString(), Trap = vm.Trap?.ToString(),
                            AccessFault = s.AccessFault?.ToString(), Expected = expected, Value = value,
                            s.MachineSteps, s.ImageFrames, s.StackFrames, s.HeapFrames, s.FreeFrames,
                            PeakWorkingFrames = peak, vm.Heap.LiveCount, vm.Heap.LiveWords, Metrics = m }));
                        Require(s.FreeFrames + s.StackFrames + s.HeapFrames == available &&
                            available - s.FreeFrames <= peak && peak <= available, "frames");
                        Require(m.Requests == m.Relocations + m.NoOps + m.Failures && m.NoOps == 0, "requests");
                        if (kind == "logical")
                            Require(available - peak > pages && s.AccessFault == null, "logical isolation");
                        if (!success)
                        {
                            Require(kind != "control" && stop == TernaryVmStopReason.Trapped &&
                                vm.Trap == TernaryVmTrap.MemoryLimitExceeded, $"{kind}/{budget}: {stop}/{vm.Trap}");
                            return null;
                        }
                        Require(value == expected && m.Failures == 0, "checksum or reserve mismatch");
                        return new Result(peak, m.PeakLogicalHeapWords, vm.Heap.LiveCount, vm.Heap.LiveWords,
                            s.HeapFrames, s.MachineSteps, m.Relocations, m.LiveElementsRelocated,
                            m.NonzeroPayloadWordsWritten);
                    }

                    var control = Probe("control", 0) ?? throw new InvalidOperationException(label);
                    if (baseline != null)
                        Require(control.Relocations == baseline.Relocations && control.Copied == baseline.Copied &&
                            control.Written == baseline.Written, "paired relocation mismatch");
                    baseline = control;
                    if (workload == "local")
                        Require(control.Handles == (reclaim ? 0 : 2 * target) &&
                            (!reclaim || (control.Words == 0 && control.ResidentPages == 0)), "local lifetime");
                    int frames = control.WorkingFrames;
                    Require(Probe("physical", frames) == control && Probe("physical", frames - 1) == null,
                        "physical boundary");

                    // Probe a logical limit of pages and return whether it succeeds, requiring any
                    // successful result to match the control.
                    bool Fits(int pages)
                    {
                        var result = Probe("logical", pages);
                        Require(result == null || result == control, $"logical result at {pages}");
                        return result != null;
                    }
                    int high = (control.PeakWords + Page - 1) / Page;
                    int low = high - 1;
                    Require(!Fits(low), "below peak logical words");
                    while (!Fits(high))
                    {
                        low = high;
                        high *= 2;
                    }
                    while (high - low > 1)
                    {
                        int mid = low + (high - low) / 2;
                        if (Fits(mid)) high = mid;
                        else low = mid;
                    }
                    csv.WriteLine($"{workload},{target},{policy},{reclaim},{frames},{high},{control.PeakWords}," +
                        $"{control.Handles},{control.Words},{control.ResidentPages},{imageFrames},{control.Steps}," +
                        $"{control.Relocations},{control.Copied},{control.Written}");
                    Console.WriteLine($"{label}: {frames} working frames, {high} logical pages");
                }
                pairs++;
            }
        }
    }
}
