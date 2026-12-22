using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using static Triad.TernaryVm.TernaryVmInteger;

/// <summary>Matched source pairs; all historic growth modes are left unchanged.</summary>
internal static partial class StringBulkResearch
{
    private const int Rounds = 20;
    private const int Warmups = 2;
    private const int Trials = 5;
    private static readonly string[] Workloads = ["self-cycle", "accumulate"];
    private static readonly string[] Patterns = ["mixed", "sparse"];
    private static readonly string[] Policies = ["three-halves", "double", "triple", "adaptive"];
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static string Element(string pattern, int i) => pattern == "sparse"
        ? (i == 0 ? "😀" : "")
        : (i % 3 == 0 ? "A" : i % 3 == 1 ? "😀" : "BB");

    private static string Source(int n, string workload, string pattern)
    {
        string values = string.Join(",", Enumerable.Range(0, n).Select(i => "\"" + Element(pattern, i) + "\""));
        string verifySeed = pattern == "sparse" ? """
            if (j == 0) { if (sample[j] != "😀") { return -1; } }
            else { if (sample[j] != "") { return -1; } }
            """ : """
            if (j % 3 == 0) { if (sample[j] != "A") { return -1; } }
            if (j % 3 == 1) { if (sample[j] != "😀") { return -1; } }
            if (j % 3 == 2) { if (sample[j] != "BB") { return -1; } }
            """;
        string body = workload == "self-cycle" ? $$"""
            var a: [string] = sample;
            var i: ti<27> = 0;
            while i < {{Rounds}} {
                a.push(a);
                let tail: [string] = a.pop({{n}});
                j = 0;
                while j < {{n}} {
                    if (tail[j] != sample[j]) { return -1; }
                    if (a[j] != sample[j]) { return -1; }
                    j = j + 1;
                }
                i = i + 1;
            }
            """ : $$"""
            var a: [string] = [];
            var i: ti<27> = 0;
            while i < {{Rounds}} {
                a.push(sample);
                i = i + 1;
            }
            let tail: [string] = a.pop({{n * Rounds}});
            j = 0;
            while j < {{n * Rounds}} {
                if (tail[j] != sample[j % {{n}}]) { return -1; }
                j = j + 1;
            }
            """;
        return $$"""
            func main() -> ti<40> {
                let sample: [string] = [{{values}}];
                var j: ti<27> = 0;
                while j < {{n}} {
                    {{verifySeed}}
                    j = j + 1;
                }
                {{body}}
                return a.count;
            }
            """;
    }

    private static Compilation Compile(string source, string policy, bool bulk) =>
        policy == "adaptive" ? TriadCompiler.CompileWithAdaptivePush(source, bulk)
        : TriadCompiler.CompileWithGrowingPush(source, policy switch
        {
            "three-halves" => ArrayGrowthPolicy.ThreeHalves,
            "double" => ArrayGrowthPolicy.Double,
            "triple" => ArrayGrowthPolicy.Triple,
            _ => throw new ArgumentOutOfRangeException(nameof(policy))
        }, bulk);

    // The source count type is ti<40>, while expanded scalar returns must
    // fit one word. Narrow only the returns, using a checked TIR conversion.
    // Every source success returns an exact length, every failure returns -1.
    private static ValidatedProgram WordResult(TirProgram program)
    {
        Require(program.ReturnType == TirType.Ti(40), "source must return the count type");
        var blocks = program.Blocks.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        int index = 0;
        foreach (var (key, block) in program.Blocks)
        {
            if (block.Terminator is not Return ret) continue;
            string result = "%bulk_research_result_" + index++;
            blocks[key] = block with {
                Instructions = [.. block.Instructions, new ConvertOp(result, TirType.Ti(27), ret.Value)],
                Terminator = new Return(result)
            };
        }
        Require(index > 0, "no source return");
        return TirValidator.Validate(program with { ReturnType = TirType.Ti(27), Blocks = blocks });
    }

    private sealed record Case(string Workload, string Pattern, int Size, string Policy, bool Bulk,
        long Expected, long Actual, long UnprofiledActual, long UnprofiledSteps, string SourceHash, string TirHash, string ImageHash, int ImageWords, int StackWords,
        long MachineSteps, long Parents, long ParentReleases, long InitialParentWords,
        long BulkRelocations, long BulkReplacementWords, long GrossParentWords,
        long BulkPushes, long BulkPops, int PeakLogicalHeapWords, int PeakAllocatedFrames,
        int FinalLiveCount, int FinalLiveWords, int FinalHeapPages, int FinalHeapFrames);

    private sealed record Prepared(Case Profile, TernaryVmImage Image);

    private static ExpandedVmMachine Machine(TernaryVmImage image, string policy, bool bulk, bool profile) =>
        new(image, profileGrowth: profile, enableAdaptivePush: policy == "adaptive",
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableStringArrayBulkMutation: bulk);

    private static void Verify(ExpandedVmMachine vm, TernaryVmStopReason stop, long expected, long? expectedSteps = null)
    {
        Require(stop == TernaryVmStopReason.Halted && vm.Trap is null,
            $"Guest did not halt: {stop}, {vm.Trap}, {vm.MachineSteps} steps");
        var snapshot = vm.Snapshot();
        Require(ToInt64(snapshot.Registers[0]) == expected, "guest content or final count mismatch");
        Require(expectedSteps is null || vm.MachineSteps == expectedSteps, "profile/timing step mismatch");
        Require(vm.Heap.LiveCount == 0 && vm.Heap.LiveWords == 0 && vm.Heap.MappedPages == 0
            && vm.Heap.ResidentPages == 0 && vm.StackPointer == vm.Layout.StackBase, "guest root leak");
        vm.Heap.ValidateAllocationInvariants();
    }

    private static Prepared Profile(string directory, string source, string workload, string pattern,
        int n, string policy, bool bulk, long expected, long tirBudget, long vmBudget)
    {
        var compilation = Compile(source, policy, bulk);
        var ops = compilation.Program.Blocks.Values.SelectMany(b => b.Instructions).ToArray();
        Require(bulk ? ops.OfType<PushManyOp>().Count() == 1 && ops.OfType<PopManyOp>().Count() == 1
            : ops.OfType<PushManyOp>().Count() == 0 && ops.OfType<PopManyOp>().Count() == 0, "bulk source selection");
        if (bulk)
        {
            int selectorPolicy = policy == "adaptive" ? -1 : Array.IndexOf(Policies, policy) + 1;
            Require(ops.OfType<PushManyOp>().Single().Policy == selectorPolicy, "bulk policy mismatch");
        }
        else Require(ops.OfType<BufferConcatOp>().Count() == 1 && ops.OfType<BufferSliceOp>().Count() == 2,
            "copy-source selection");

        var p = WordResult(compilation.Program);
        File.WriteAllText(Path.Combine(directory, "source.tir"), compilation.TirText);
        Require((long)new TirInterpreter().Run(compilation.Validated, tirBudget).Number == expected,
            "source TIR oracle");
        Require((long)new TirInterpreter().Run(p, tirBudget).Number == expected, "word-return TIR oracle");

        var artifact = TernaryVmBackend.Compile(p, maxInstructions: tirBudget, expandedV5: true,
            enableAdaptivePush: policy == "adaptive", enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableStringArrayBulkMutation: bulk);
        string imageText = TernaryVmImageCodec.Serialize(artifact.Image);
        File.WriteAllText(Path.Combine(directory, "program.tvm"), imageText);
        File.WriteAllText(Path.Combine(directory, "program.asm"), artifact.Assembly);
        var image = TernaryVmImageCodec.Parse(imageText);

        var vm = Machine(image, policy, bulk, true);
        Verify(vm, vm.Run(vmBudget), expected);
        var m = vm.GrowthMetrics!;
        Require(m.ManagedStringArrayParentAllocations == m.ManagedStringArrayParentReleases,
            "parent creation/release reconciliation");
        Require(m.ManagedStringArrayParentInitialWords >= 4 * m.ManagedStringArrayParentAllocations,
            "parent header reconciliation");
        Require(m.ManagedStringArrayBulkPushSuccesses == (bulk ? Rounds : 0)
            && m.ManagedStringArrayBulkPopSuccesses == (bulk ? workload == "self-cycle" ? Rounds : 1 : 0),
            "bulk success count");
        Require(bulk ? m.ManagedStringArrayBulkRelocations > 0 && m.ManagedStringArrayBulkRelocations <= Rounds
            : m.ManagedStringArrayBulkRelocations == 0 && m.ManagedStringArrayBulkReplacementWords == 0,
            "bulk relocation count");
        if (bulk && workload == "self-cycle")
            Require(m.ManagedStringArrayBulkRelocations == 1, "self-cycle should grow only once");

        var plain = Machine(image, policy, bulk, false);
        Verify(plain, plain.Run(vmBudget), expected, vm.MachineSteps);
        Require(plain.GrowthMetrics is null, "unexpected unprofiled counters");

        var row = new Case(workload, pattern, n, policy, bulk, expected, ToInt64(vm.Snapshot().Registers[0]),
            ToInt64(plain.Snapshot().Registers[0]), plain.MachineSteps, Hash(source), Hash(compilation.TirText),
            Hash(imageText), image.Words.Count, artifact.StackWords, vm.MachineSteps,
            m.ManagedStringArrayParentAllocations, m.ManagedStringArrayParentReleases,
            m.ManagedStringArrayParentInitialWords, m.ManagedStringArrayBulkRelocations,
            m.ManagedStringArrayBulkReplacementWords,
            m.ManagedStringArrayParentInitialWords + m.ManagedStringArrayBulkReplacementWords,
            m.ManagedStringArrayBulkPushSuccesses, m.ManagedStringArrayBulkPopSuccesses,
            m.PeakLogicalHeapWords, m.PeakAllocatedFrames, vm.Heap.LiveCount, vm.Heap.LiveWords,
            vm.Heap.MappedPages, vm.Heap.ResidentPages);
        return new(row, image);
    }

    private static void Write(string path, object value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Pretty));

    public static void Run(string output, string revision, string mode, long tirBudget, long vmBudget)
    {
        int[] sizes = mode == "string-bulk-standard" ? [8, 64, 243] : [8];
        bool timing = mode == "string-bulk-timing";
        int total = sizes.Length * Workloads.Length * Patterns.Length * Policies.Length;
        Write(Path.Combine(output, "manifest.json"), new {
            revision, mode, schemaVersion = 1, sizes, rounds = Rounds, workloads = Workloads, patterns = Patterns,
            policies = Policies, pairs = total, profiles = total * 2, tirBudget, vmBudget,
            warmups = timing ? Warmups : 0, trials = timing ? Trials : 0,
            runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(), processors = Environment.ProcessorCount,
            tieredCompilation = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"),
            staticReclamation = false, fullDefaultHeap = true,
            countReturnProbe = "append checked ti<27> conversion to each ti<40> source return only",
            timingDefinition = "unprofiled Run only, fresh machine, alternate order, current-thread managed bytes"
        });
        string status = Path.Combine(output, "status.json");
        Write(status, new { state = "running" });
        int profiles = 0, pairs = 0, samples = 0;
        using var profileLog = new StreamWriter(Path.Combine(output, "profiles.jsonl")) { AutoFlush = true };
        using var pairLog = new StreamWriter(Path.Combine(output, "pairs.jsonl")) { AutoFlush = true };
        using var timingLog = new StreamWriter(Path.Combine(output, "timing.jsonl")) { AutoFlush = true };
        try
        {
            foreach (int n in sizes)
            foreach (string workload in Workloads)
            foreach (string pattern in Patterns)
            {
                string source = Source(n, workload, pattern);
                long expected = workload == "self-cycle" ? n : 0;
                Require((long)new TirInterpreter().Run(TriadCompiler.Compile(source).Validated, tirBudget).Number == expected,
                    "ordinary source oracle");
                string group = Path.Combine(output, $"{workload}-{pattern}-{n}");
                Directory.CreateDirectory(group);
                File.WriteAllText(Path.Combine(group, "source.triad"), source);
                foreach (string policy in Policies)
                {
                    var cases = new Prepared[2];
                    for (int j = 0; j < 2; j++)
                    {
                        bool bulk = (pairs + j) % 2 == 1;
                        string directory = Path.Combine(group, policy, bulk ? "atomic" : "copy");
                        Directory.CreateDirectory(directory);
                        var prepared = Profile(directory, source, workload, pattern, n, policy, bulk,
                            expected, tirBudget, vmBudget);
                        cases[bulk ? 1 : 0] = prepared;
                        profileLog.WriteLine(JsonSerializer.Serialize(prepared.Profile));
                        profiles++;
                    }
                    var copy = cases[0].Profile;
                    var atomic = cases[1].Profile;
                    long saved = copy.Parents - atomic.Parents;
                    Require(saved == (workload == "self-cycle" ? 2 * Rounds : Rounds + 1),
                        $"parent allocation prediction mismatch: {workload}/{pattern}/{n}/{policy}: {saved}");
                    pairLog.WriteLine(JsonSerializer.Serialize(new {
                        workload, pattern, n, policy, expected, sourceSha256 = Hash(source),
                        parentAllocationsSaved = saved, machineStepsSaved = copy.MachineSteps - atomic.MachineSteps,
                        grossParentWordsSaved = copy.GrossParentWords - atomic.GrossParentWords,
                        peakLogicalWordsSaved = copy.PeakLogicalHeapWords - atomic.PeakLogicalHeapWords,
                        peakAllocatedFramesSaved = copy.PeakAllocatedFrames - atomic.PeakAllocatedFrames
                    }));
                    pairs++;
                    if (timing)
                    {
                        var milliseconds = new[] { new double[Trials], new double[Trials] };
                        for (int trial = -Warmups; trial < Trials; trial++)
                        for (int j = 0; j < 2; j++)
                        {
                            int k = (pairs + trial + Warmups + j) % 2;
                            var c = cases[k];
                            var vm = Machine(c.Image, policy, c.Profile.Bulk, false);
                            long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
                            long start = Stopwatch.GetTimestamp();
                            var stop = vm.Run(vmBudget);
                            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            long bytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
                            Verify(vm, stop, expected, c.Profile.MachineSteps);
                            Require(double.IsFinite(ms) && ms > 0 && bytes >= 0, "invalid host sample");
                            if (trial < 0) continue;
                            milliseconds[k][trial] = ms;
                            timingLog.WriteLine(JsonSerializer.Serialize(new {
                                workload, pattern, n, policy, c.Profile.Bulk, trial, order = j,
                                ms, currentThreadManagedBytes = bytes, steps = vm.MachineSteps
                            }));
                            samples++;
                        }
                        for (int k = 0; k < 2; k++)
                        {
                            double first = (milliseconds[k][0] + milliseconds[k][1]) / 2;
                            double last = (milliseconds[k][3] + milliseconds[k][4]) / 2;
                            if (Math.Abs(last / first - 1) > 0.1)
                                Console.WriteLine($"Timing drift >10%: {workload}/{pattern}/{n}/{policy}/bulk={k == 1}");
                        }
                    }
                    Console.WriteLine($"{workload}/{pattern}/{n}/{policy}: {saved} fewer parents; steps saved={copy.MachineSteps - atomic.MachineSteps}");
                    Write(status, new { state = "running", profiles, pairs, samples });
                }
            }
            Require(pairs == total && profiles == 2 * total && samples == (timing ? 2 * Trials * total : 0),
                "incomplete experiment matrix");
            Write(status, new { state = "complete", profiles, pairs, samples });
        }
        catch (Exception e)
        {
            Write(status, new { state = "failed", profiles, pairs, samples, error = e.ToString() });
            throw;
        }
    }
}
