using System.Runtime.InteropServices;
using System.Text.Json;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using static Triad.TernaryVm.TernaryVmInteger;

internal static partial class StringBulkResearch
{
    private const int PressurePage = ExpandedVmMemoryProfile.PageWords;
    private const int PressureFrames = ExpandedVmMemoryProfile.FrameCount;
    private const int RoomyPages = 128;

    private sealed record PressureOutcome(string Stop, string? Trap, string? AccessFault,
        long? Actual, int ProgramCounter, int StackPointer, long Steps, string RegisterWords,
        int ImageFrames, int StackFrames, int HeapFrames, int FreeFrames,
        int StackPages, int HeapPages, int LiveCount, int LiveWords, int ReservedTableEntries);

    private static int RoundPages(int words) => (words + PressurePage - 1) / PressurePage;

    private static PressureOutcome CaptureOutcome(ExpandedVmMachine vm, TernaryVmStopReason stop, long expected)
    {
        if (stop == TernaryVmStopReason.Halted) Verify(vm, stop, expected);
        else
        {
            Require(stop == TernaryVmStopReason.Trapped && vm.Trap == TernaryVmTrap.MemoryLimitExceeded,
                $"unexpected pressure result: {stop}, {vm.Trap}, {vm.MachineSteps} steps");
            // Terminal traps may retain roots; validate real allocator state
            // rather than claiming a failed execution performed teardown.
            vm.Heap.ValidateAllocationInvariants();
        }
        var s = vm.Snapshot();
        Require(s.ImageFrames + s.StackFrames + s.HeapFrames + s.FreeFrames == PressureFrames,
            "pressure frame accounting");
        return new(stop.ToString(), vm.Trap?.ToString(), vm.AccessFault?.ToString(),
            stop == TernaryVmStopReason.Halted ? ToInt64(s.Registers[0]) : null,
            s.ProgramCounter, s.StackPointer, s.MachineSteps,
            string.Join(",", s.Registers.Select(r => ToInt64(r))),
            s.ImageFrames, s.StackFrames, s.HeapFrames, s.FreeFrames, s.StackPages,
            s.HeapPages, vm.Heap.LiveCount, vm.Heap.LiveWords, s.ReservedTableEntries);
    }

    private static void PressureProbe(Prepared c, string axis, int pages, int? workingBudget,
        TernaryVmImage image, long vmBudget, StreamWriter log, bool exact = false)
    {
        var p = c.Profile;
        int imagePages = RoundPages(image.Words.Count);
        int initialFree = PressureFrames - imagePages;
        Require(workingBudget is null ? image.Words.Count == c.Image.Words.Count : workingBudget == initialFree,
            "pressure image configuration");
        Require(imagePages + pages + 1 < ExpandedVmMemoryProfile.LogicalPages,
            "pressure arena exceeds logical geometry");
        int stackLimit = (imagePages + pages + 1) * PressurePage;
        ExpandedVmMachine Create(bool profile)
        {
            var vm = new ExpandedVmMachine(image, stackLimit: stackLimit, profileGrowth: profile,
                enableAdaptivePush: p.Policy == "adaptive", enableStringServices: true,
                enableStringOwnership: true, enableStringArrays: true, enableStringArrayBulkMutation: p.Bulk);
            if (exact)
            {
                Require(p.Workload == "accumulate" && p.Bulk && p.Policy == "adaptive",
                    "unexpected H1 site");
                vm.Heap.ResearchFirstGrowth = new(p.Size, checked(p.Size * Rounds));
            }
            var start = vm.Snapshot();
            Require(start.FreeFrames == initialFree && start.ImageFrames == imagePages &&
                start.StackFrames == 0 && start.HeapFrames == 0 &&
                vm.Layout.GuardStart - vm.Layout.HeapStart == pages * PressurePage &&
                vm.StackPointer == vm.Layout.StackBase, "initial pressure budget");
            return vm;
        }
        var profiled = Create(true);
        var measured = CaptureOutcome(profiled, profiled.Run(vmBudget), p.Expected);
        var m = profiled.GrowthMetrics!;
        var plain = Create(false);
        var unprofiled = CaptureOutcome(plain, plain.Run(vmBudget), p.Expected);
        Require(measured == unprofiled && plain.GrowthMetrics is null, "profile/plain pressure state differs");

        bool success = measured.Stop == nameof(TernaryVmStopReason.Halted);
        long expectedPops = p.Workload == "self-cycle" ? Rounds : 1;
        Require(m.ManagedStringArrayParentAllocations >= m.ManagedStringArrayParentReleases &&
            m.ManagedStringArrayParentInitialWords >= 4 * m.ManagedStringArrayParentAllocations &&
            m.ManagedStringArrayBulkRelocations <= m.ManagedStringArrayBulkPushSuccesses &&
            m.ManagedStringArrayBulkFallbackRelocations <= m.ManagedStringArrayBulkRelocations &&
            m.ManagedStringArrayBulkCandidateAttempts == m.ManagedStringArrayBulkLogicalRejects +
                m.ManagedStringArrayBulkPhysicalRejects + m.ManagedStringArrayBulkRelocations,
            "pressure counter reconciliation");
        if (p.Bulk)
        {
            Require(m.ManagedStringArrayBulkPushSuccesses <= Rounds && m.ManagedStringArrayBulkPopSuccesses <= expectedPops,
                "bulk success upper bounds");
            if (p.Policy != "adaptive")
                Require(m.ManagedStringArrayBulkFallbackRelocations == 0, "fixed policy fallback");
            if (success)
                Require(m.ManagedStringArrayBulkPushSuccesses == Rounds &&
                    m.ManagedStringArrayBulkPopSuccesses == expectedPops, "bulk success reconciliation");
        }
        else Require(m.ManagedStringArrayBulkCandidateAttempts == 0 && m.ManagedStringArrayBulkPushSuccesses == 0
            && m.ManagedStringArrayBulkPopSuccesses == 0 && m.ManagedStringArrayBulkReplacementWords == 0,
            "copy variant used bulk services");
        if (success)
            Require(m.ManagedStringArrayParentAllocations == m.ManagedStringArrayParentReleases,
                "successful parent teardown");
        Require(m.PeakLogicalHeapWords <= pages * PressurePage && measured.LiveWords <= m.PeakLogicalHeapWords &&
            m.PeakAllocatedFrames >= imagePages && m.PeakAllocatedFrames <= PressureFrames,
            "pressure peaks exceed imposed bounds");
        if (exact)
        {
            var a = profiled.Heap.ResearchFirstGrowth!;
            var b = plain.Heap.ResearchFirstGrowth!;
            Require(a.Attempted == b.Attempted && a.Accepted == b.Accepted && a.Rejection == b.Rejection,
                "first growth decision differs");
            if (success) Require(a.Attempted && measured.Steps == p.MachineSteps, "H1 completion");
            if (axis == "roomy") Require(success && a.Accepted, "roomy H1 failed");
            if (a.Accepted)
                Require(m.ManagedStringArrayBulkRelocations == 1 &&
                    m.ManagedStringArrayBulkReplacementWords == a.Target + 4, "exact relocation");
            log.WriteLine(JsonSerializer.Serialize(new {
                workload = p.Workload, pattern = p.Pattern, n = p.Size, policy = p.Policy, bulk = p.Bulk,
                expected = p.Expected, sourceHash = p.SourceHash, imageHash = p.ImageHash,
                axis, pages, workingBudget, initialFree, imagePages,
                paddingWords = image.Words.Count - c.Image.Words.Count,
                peakWorkingFrames = m.PeakAllocatedFrames - imagePages,
                profiled = measured, unprofiled, metrics = m, failure = m.TerminalArrayFailure,
                target = a.Target, attempted = a.Attempted, accepted = a.Accepted, rejection = a.Rejection
            }));
            return;
        }
        if (axis == "roomy")
            Require(success && measured.Steps == p.MachineSteps &&
                m.ManagedStringArrayParentAllocations == p.Parents &&
                m.ManagedStringArrayParentInitialWords == p.InitialParentWords &&
                m.ManagedStringArrayBulkRelocations == p.BulkRelocations &&
                m.ManagedStringArrayBulkReplacementWords == p.BulkReplacementWords &&
                m.PeakLogicalHeapWords == p.PeakLogicalHeapWords &&
                m.PeakAllocatedFrames == p.PeakAllocatedFrames,
                "roomy logical control differs from unrestricted control");

        log.WriteLine(JsonSerializer.Serialize(new {
            workload = p.Workload, pattern = p.Pattern, n = p.Size, policy = p.Policy, bulk = p.Bulk,
            expected = p.Expected, sourceHash = p.SourceHash, imageHash = p.ImageHash,
            axis, pages, workingBudget, initialFree, imagePages,
            paddingWords = image.Words.Count - c.Image.Words.Count,
            peakWorkingFrames = m.PeakAllocatedFrames - imagePages,
            profiled = measured, unprofiled, metrics = m, failure = m.TerminalArrayFailure
        }));
    }

    private static TernaryVmImage PadForBudget(TernaryVmImage image, int workingBudget, Triad.TernaryAlu.TritNumber halt)
    {
        int padding = (PressureFrames - workingBudget) * PressurePage - image.Words.Count;
        Require(padding >= 0, "pressure padded image cannot fit requested budget");
        return new TernaryVmImage(image.Words.Concat(Enumerable.Repeat(halt, padding)),
            image.EntryPoint, 5, image.ResultFormat);
    }

    public static void RunPressure(string output, string revision, string mode, long tirBudget, long vmBudget)
    {
        bool pilot = mode == "string-bulk-pressure-pilot";
        int[] sizes = pilot ? [64] : [64, 243];
        string[] workloads = pilot ? ["accumulate"] : Workloads;
        int groupCount = sizes.Length * workloads.Length * Patterns.Length;
        int expectedProfiles = groupCount * Policies.Length * 2;
        Write(Path.Combine(output, "manifest.json"), new {
            revision, mode, schemaVersion = 1, sizes, workloads, patterns = Patterns, policies = Policies,
            rounds = Rounds, groups = groupCount, profiles = expectedProfiles, tirBudget, vmBudget,
            pageWords = PressurePage, installedFrames = PressureFrames, roomyPages = RoomyPages,
            runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(), processors = Environment.ProcessorCount,
            staticReclamation = false, countReturnProbe = "D2D checked ti<27> conversion on each count return",
            padding = "append unreachable HALT up to (installedFrames - workingBudget) pages",
            grid = "inclusive control-peak minimum minus one through maximum plus one, plus roomy and one combined probe",
            combined = "smallest rounded logical peak and smallest working peak",
            timing = false
        });
        string status = Path.Combine(output, "status.json");
        Write(status, new { state = "running" });
        int profiles = 0, groups = 0, attempts = 0;
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        using var profileLog = new StreamWriter(Path.Combine(output, "profiles.jsonl")) { AutoFlush = true };
        using var groupLog = new StreamWriter(Path.Combine(output, "groups.jsonl")) { AutoFlush = true };
        using var exactLog = mode == "string-bulk-pressure-h1"
            ? new StreamWriter(Path.Combine(output, "h1.jsonl")) { AutoFlush = true } : null;
        using var attemptLog = new StreamWriter(Path.Combine(output, "attempts.jsonl")) { AutoFlush = true };
        try
        {
            foreach (int n in sizes)
            foreach (string workload in workloads)
            foreach (string pattern in Patterns)
            {
                string source = Source(n, workload, pattern);
                long expected = workload == "self-cycle" ? n : 0;
                Require((long)new TirInterpreter().Run(TriadCompiler.Compile(source).Validated, tirBudget).Number == expected,
                    "ordinary source oracle");
                string group = Path.Combine(output, $"{workload}-{pattern}-{n}");
                Directory.CreateDirectory(group);
                File.WriteAllText(Path.Combine(group, "source.triad"), source);
                var cases = new List<Prepared>();
                foreach (string policy in Policies)
                foreach (bool bulk in new[] { false, true })
                {
                    string directory = Path.Combine(group, policy, bulk ? "atomic" : "copy");
                    Directory.CreateDirectory(directory);
                    var prepared = Profile(directory, source, workload, pattern, n, policy, bulk, expected, tirBudget, vmBudget);
                    cases.Add(prepared);
                    profileLog.WriteLine(JsonSerializer.Serialize(prepared.Profile));
                    profiles++;
                }
                int lowPage = cases.Min(c => RoundPages(c.Profile.PeakLogicalHeapWords));
                int highPage = cases.Max(c => RoundPages(c.Profile.PeakLogicalHeapWords));
                int lowFrame = cases.Min(c => c.Profile.PeakAllocatedFrames - RoundPages(c.Profile.ImageWords));
                int highFrame = cases.Max(c => c.Profile.PeakAllocatedFrames - RoundPages(c.Profile.ImageWords));
                int startPage = Math.Max(0, lowPage - 1), startFrame = Math.Max(0, lowFrame - 1);
                int[] logical = Enumerable.Range(startPage, highPage + 2 - startPage).ToArray();
                int[] physical = Enumerable.Range(startFrame, highFrame + 2 - startFrame).ToArray();
                Require(highPage + 1 < RoomyPages && highFrame + 1 < PressureFrames,
                    "control grid exceeds experiment envelope");

                groupLog.WriteLine(JsonSerializer.Serialize(new {
                    workload, pattern, n, logical, physical,
                    combinedPages = lowPage, combinedFrames = lowFrame,
                    configurations = cases.Count, expectedAttempts = cases.Count * (2 + logical.Length + physical.Length)
                }));
                foreach (var c in cases)
                {
                    void Probe(string axis, int pages, int? workingBudget, TernaryVmImage image)
                    {
                        try
                        {
                            PressureProbe(c, axis, pages, workingBudget, image, vmBudget, attemptLog);
                            if (exactLog is not null && workload == "accumulate" &&
                                c.Profile.Policy == "adaptive" && c.Profile.Bulk)
                                PressureProbe(c, axis, pages, workingBudget, image, vmBudget, exactLog, true);
                            attempts++;
                        }
                        catch (Exception e)
                        {
                            throw new InvalidOperationException(
                                $"{workload}/{pattern}/{n}/{c.Profile.Policy}/bulk={c.Profile.Bulk}/{axis}/{pages}p/{workingBudget}f", e);
                        }
                    }
                    Probe("roomy", RoomyPages, null, c.Image);
                    foreach (int pages in logical) Probe("logical", pages, null, c.Image);
                    foreach (int budget in physical)
                    {
                        var padded = PadForBudget(c.Image, budget, halt);
                        Probe("physical", RoomyPages, budget, padded);
                        if (budget == lowFrame) Probe("combined", lowPage, budget, padded);
                    }
                    Console.WriteLine($"{workload}/{pattern}/{n}/{c.Profile.Policy}/bulk={c.Profile.Bulk}: {attempts} pressure probes");
                }
                groups++;
                Write(status, new { state = "running", groups, profiles, attempts });
            }
            Require(groups == groupCount && profiles == expectedProfiles, "incomplete pressure matrix");
            Write(status, new { state = "complete", groups, profiles, attempts });
        }
        catch (Exception e)
        {
            Write(status, new { state = "failed", groups, profiles, attempts, error = e.ToString() });
            throw;
        }
    }
}
