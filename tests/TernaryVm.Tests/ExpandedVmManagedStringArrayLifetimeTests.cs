using System.Text;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static TernaryVm.Tests.ExpandedVmManagedStringArraySnapshotCostTests;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array lifetime behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayLifetimeTests
{
    /// <summary>Verifies workload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="slots">The slots the scenario value supplied by this test or contract helper.</param>
    /// <param name="populated">The populated the scenario value supplied by this test or contract helper.</param>
    /// <param name="writers">The writers the scenario value supplied by this test or contract helper.</param>
    /// <param name="writes">The writes the scenario value supplied by this test or contract helper.</param>
    /// <param name="early">The early the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Workload(int slots, int populated, int writers, int writes, bool early)
    {
        var tir = new StringBuilder();
        tir.AppendLine($$"""
            func @lifetime() -> ti<12> {
            entry:
                %n: ti<12> = const {{slots}}
                %limit: ti<12> = const {{populated}}
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %three: ti<12> = const 3
                %old: string = text.const "A"
                %new: string = text.const "BB"
                %a0: buf<string> = mem.alloc %n
                br fill(%zero)
            fill(%i: ti<12>):
                mem.store %a0,%i,%old
                %next: ti<12> = tadd.checked %i,%one
                %cmp: trit = tcmp3 %next,%limit
                switch3 %cmp, fill(%next), ready, ready
            ready:
            """);
        for (int i = 1; i <= 4; i++) tir.AppendLine($"    %a{i}: buf<string> = mem.snapshot %a0");
        string previous = "%zero";
        // Executes a local helper step used by the surrounding test scenario.
                void Observe(int i)
        {
            tir.AppendLine($"    %s{i}: string = mem.load %a{i},%zero");
            tir.AppendLine($"    %len{i}: ti<12> = text.count %s{i}");
            tir.AppendLine($"    %shift{i}: ti<12> = tmul.checked {previous},%three");
            tir.AppendLine($"    %acc{i}: ti<12> = tadd.checked %shift{i},%len{i}");
            previous = $"%acc{i}";
        }
        if (early) Observe(0);
        for (int i = 1; i <= 4; i++)
        {
            if (i <= writers)
                for (int j = 0; j < writes; j++)
                    tir.AppendLine($"    mem.store %a{i},%zero,%{(j % 2 == 0 ? "new" : "old")}");
            Observe(i);
        }
        if (!early) Observe(0);
        tir.AppendLine($"    ret {previous}\n}}");
        return tir.ToString();
    }
    /// <summary>Verifies snapshot lifetime and repeated writes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SnapshotLifetimeAndRepeatedWrites()
    {
        string? path = Environment.GetEnvironmentVariable("TRIAD_4D4B_CSV");
        using var report = string.IsNullOrWhiteSpace(path) ? null : new StreamWriter(
            new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false)) { AutoFlush = true };
        report?.WriteLine("slots,populated,writers,writes,early,last_use,representation,result,guest_steps,peak_heap_words,peak_machine_frames,allocations,releases,allocated_words,released_words,eager_copies,snapshots,detachments,predicted_detachments,constructed_slots,protected_reads,protected_writes,tir_sha256,image_sha256");
        int rows = 0;
        foreach (int slots in report is null ? new[] { 6 } : new[] { 6, 100, 725 })
        foreach (int populated in new[] { 1, slots })
        foreach (int writers in new[] { 1, 3, 4 })
        foreach (int writes in report is null ? new[] { 1, 4 } : new[] { 1, 4, 16 })
        foreach (bool early in new[] { false, true })
        {
            string tir = Workload(slots, populated, writers, writes, early);
            var p = TirParser.ParseAndValidate(tir);
            long expected = early ? 1 : 0;
            for (int i = 1; i <= 4; i++) expected = 3 * expected + (i <= writers && writes % 2 == 1 ? 2 : 1);
            if (!early) expected = 3 * expected + 1;
            Assert.AreEqual(expected, (long)new TirInterpreter().Run(p).Number);
            foreach (bool lastUse in new[] { false, true })
            foreach (bool identity in new[] { false, true })
            {
                string key = $"{slots},{populated},{writers},{writes},{early},{lastUse},{(identity ? "identity" : "eager")}";
                var artifact = TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true,
                    enableStringOwnership: true, enableStringArrays: true,
                    enableStringArrayIdentities: identity, expandedStringLastUse: lastUse);
                string serialized = TernaryVmImageCodec.Serialize(artifact.Image);
                var image = TernaryVmImageCodec.Parse(serialized);
                long steps = Execute(image, identity, false, expected, key).MachineSteps;
                var vm = new ExpandedVmMachine(image, profileGrowth: true, enableStringServices: true,
                    enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: identity);
                var w = new SnapshotServiceWork();
                vm.Heap.SnapshotWork = w;
                var stop = vm.Run(1_000_000);
                vm.Heap.SnapshotWork = null;
                CheckExit(vm, stop, expected, key);
                Assert.AreEqual(steps, vm.MachineSteps, key);
                long detach = identity ? writers - (early && lastUse && writers == 4 ? 1 : 0) : 0;
                long copies = identity ? 0 : 4;
                Assert.AreEqual(detach, w.Detachments, key);
                Assert.AreEqual(copies, w.EagerCopies, key);
                Assert.AreEqual(identity ? 4L : 0L, w.Snapshots, key);
                Assert.AreEqual((copies + detach) * populated, w.ConstructedSlots, key);
                Assert.AreEqual(w.Allocations, w.Releases, key);
                Assert.AreEqual(w.AllocatedWords, w.ReleasedWords, key);
                Assert.AreEqual(10 + (1 + copies + detach) * (slots + 4) + (identity ? 10 : 0), w.AllocatedWords, key);
                var g = vm.GrowthMetrics!;
                long reads = w.CountReads + w.HeaderReads + w.PayloadReads + w.CopyScanReads + w.ReleaseScanReads;
                long stores = w.CountWrites + w.HeaderWrites + w.PayloadWrites + w.ClearWrites;
                report?.WriteLine(FormattableString.Invariant($"{key},{expected},{steps},{g.PeakLogicalHeapWords},{g.PeakAllocatedFrames},{w.Allocations},{w.Releases},{w.AllocatedWords},{w.ReleasedWords},{w.EagerCopies},{w.Snapshots},{w.Detachments},{detach},{w.ConstructedSlots},{reads},{stores},{Digest(tir)},{Digest(serialized)}"));
                rows++;
            }
        }
        Assert.AreEqual(report is null ? 96 : 432, rows);
    }
}
