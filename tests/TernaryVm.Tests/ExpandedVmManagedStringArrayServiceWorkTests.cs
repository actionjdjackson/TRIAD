using System.Diagnostics;
using System.Text;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static TernaryVm.Tests.ExpandedVmManagedStringArraySnapshotCostTests;
using static TernaryVm.Tests.ExpandedVmManagedStringArraySnapshotDensityTests;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array service work behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayServiceWorkTests
{
    /// <summary>Contains sample behavior and validates the documented test or verification contract.</summary>
    /// <param name="Image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="Identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="Steps">The steps the scenario value supplied by this test or contract helper.</param>
    /// <param name="Key">The key the scenario value supplied by this test or contract helper.</param>
    /// <param name="Hash">The hash the scenario value supplied by this test or contract helper.</param>
        private sealed record Sample(TernaryVmImage Image, bool Identity, long Steps, string Key, string Hash);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmImage image, bool identity, bool profile) =>
        new(image, profileGrowth: profile, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableStringArrayIdentities: identity);
    /// <summary>Verifies output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="dir">The dir the scenario value supplied by this test or contract helper.</param>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static StreamWriter Output(string dir, string name) =>
        new(new FileStream(Path.Combine(dir, name), FileMode.CreateNew, FileAccess.Write),
            new UTF8Encoding(false)) { AutoFlush = true };
    /// <summary>Verifies check work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="w">The w the scenario value supplied by this test or contract helper.</param>
    /// <param name="slots">The slots the scenario value supplied by this test or contract helper.</param>
    /// <param name="populated">The populated the scenario value supplied by this test or contract helper.</param>
    /// <param name="writers">The writers the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="key">The key the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckWork(SnapshotServiceWork w, int slots, int populated,
        int writers, bool identity, string key)
    {
        long copies = identity ? 0 : 4;
        long detach = identity ? writers : 0;
        long parents = 1 + copies + detach;
        long ids = identity ? 5 : 0;
        Assert.AreEqual(copies, w.EagerCopies, key);
        Assert.AreEqual(identity ? 4L : 0L, w.Snapshots, key);
        Assert.AreEqual(detach, w.Detachments, key);
        Assert.AreEqual(parents + ids + 2, w.Allocations, key);
        Assert.AreEqual(w.Allocations, w.Releases, key);
        Assert.AreEqual(10 + parents * (slots + 4) + 2 * ids, w.AllocatedWords, key);
        Assert.AreEqual(w.AllocatedWords, w.ReleasedWords, key);
        Assert.AreEqual((copies + detach) * populated, w.ConstructedSlots, key);
        // Two packed literal words, the fill loop, construction and any
        // ordinary overwrites. A detachment already includes the edit.
        Assert.AreEqual(2L + populated + w.ConstructedSlots + writers - detach, w.PayloadWrites, key);
        Assert.AreEqual(3 * parents + ids + detach + 6, w.HeaderWrites, key);
        if (populated == slots)
        {
            Assert.AreEqual(3 * (copies * slots + detach * (slots - 1)), w.CopyScanReads, key);
            Assert.AreEqual(parents * slots, w.ReleaseScanReads, key);
        }
    }
    /// <summary>Verifies time pair behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="output">The output the scenario value supplied by this test or contract helper.</param>
    /// <param name="eager">The eager the scenario value supplied by this test or contract helper.</param>
    /// <param name="shared">The shared the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void TimePair(StreamWriter output, Sample eager, Sample shared, long expected)
    {
        // Each round uses both representations. Alternate first position,
        // retain warmups and keep creation, reporting and checks outside Run.
        for (int round = -6; round < 16; round++)
        for (int position = 0; position < 2; position++)
        {
            var s = (round & 1) == position ? eager : shared;
            var vm = Machine(s.Image, s.Identity, false);
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var stop = vm.Run(1_000_000);
            long elapsed = Stopwatch.GetTimestamp() - start;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            CheckExit(vm, stop, expected, s.Key);
            Assert.AreEqual(s.Steps, vm.MachineSteps, s.Key);
            output.WriteLine(FormattableString.Invariant(
                $"{s.Key},{s.Hash},{round},{position},{elapsed},{Stopwatch.Frequency},{bytes},{vm.MachineSteps},{ToInt64(vm.Snapshot().Registers[0])}"));
        }
    }
    /// <summary>Verifies snapshot service traffic reconciles with independent counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SnapshotServiceTrafficReconcilesWithIndependentCounts()
    {
        string? dir = Environment.GetEnvironmentVariable("TRIAD_4D3_DIR");
        using var report = string.IsNullOrWhiteSpace(dir) ? null : Output(dir, "work.csv");
        using var times = string.IsNullOrWhiteSpace(dir) ? null : Output(dir, "timing.csv");
        const string keyColumns = "slots,density,batch,writers,last_use,representation";
        report?.WriteLine(keyColumns + ",result,peak_heap_words,peak_machine_frames,guest_steps,image_words,stack_words,tir_sha256,image_sha256,count_reads,count_writes,header_reads,header_writes,payload_reads,payload_writes,copy_scan_reads,release_scan_reads,clear_writes,allocations,releases,allocated_words,released_words,eager_copies,snapshots,detachments,constructed_slots");
        times?.WriteLine(keyColumns + ",image_sha256,round,position,ticks,frequency,thread_bytes,guest_steps,result");
        int[] sizes = report is null ? [6] : [6, 100, 725];
        int[] batches = report is null ? [1, 4] : [1, 2, 4];
        int[] counts = report is null ? [0, 4] : [0, 1, 2, 3, 4];
        int rows = 0, pairs = 0;
        foreach (int slots in sizes)
        foreach (bool dense in new[] { false, true })
        foreach (int batch in batches)
        foreach (int writers in counts)
        {
            string tir = Workload(slots, dense, batch, writers);
            var p = TirParser.ParseAndValidate(tir);
            long expected = Expected(dense, writers);
            Assert.AreEqual(expected, (long)new TirInterpreter().Run(p).Number);
            foreach (bool lastUse in new[] { false, true })
            {
                // Executes a local helper step used by the surrounding test scenario.
                                Sample Measure(bool identity)
                {
                    string key = FormattableString.Invariant(
                        $"{slots},{(dense ? "dense" : "sparse")},{batch},{writers},{lastUse},{(identity ? "identity" : "eager")}");
                    var artifact = TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true,
                        enableStringOwnership: true, enableStringArrays: true,
                        enableStringArrayIdentities: identity, expandedStringLastUse: lastUse);
                    string serialized = TernaryVmImageCodec.Serialize(artifact.Image);
                    string hash = Digest(serialized);
                    var image = TernaryVmImageCodec.Parse(serialized);
                    long steps = Execute(image, identity, false, expected, key).MachineSteps;
                    var vm = Machine(image, identity, true);
                    var w = new SnapshotServiceWork();
                    vm.Heap.SnapshotWork = w;
                    var stop = vm.Run(1_000_000);
                    vm.Heap.SnapshotWork = null;
                    CheckExit(vm, stop, expected, key);
                    Assert.AreEqual(steps, vm.MachineSteps, key);
                    var g = vm.GrowthMetrics!;
                    report?.WriteLine(FormattableString.Invariant(
                        $"{key},{ToInt64(vm.Snapshot().Registers[0])},{g.PeakLogicalHeapWords},{g.PeakAllocatedFrames},{steps},{image.Words.Count},{artifact.StackWords},{Digest(tir)},{hash},{w.CountReads},{w.CountWrites},{w.HeaderReads},{w.HeaderWrites},{w.PayloadReads},{w.PayloadWrites},{w.CopyScanReads},{w.ReleaseScanReads},{w.ClearWrites},{w.Allocations},{w.Releases},{w.AllocatedWords},{w.ReleasedWords},{w.EagerCopies},{w.Snapshots},{w.Detachments},{w.ConstructedSlots}"));
                    CheckWork(w, slots, dense ? slots : 1, writers, identity, key);
                    int live = lastUse ? batch : 4;
                    int predicted = 10 + (identity
                        ? 2 * (live + 1) + (1 + Math.Min(live, writers)) * (slots + 4)
                        : (live + 1) * (slots + 4));
                    Assert.AreEqual(predicted, g.PeakLogicalHeapWords, key);
                    rows++;
                    return new(image, identity, steps, key, hash);
                }

                var eager = Measure(false);
                var shared = Measure(true);
                Assert.AreEqual(eager.Steps, shared.Steps, eager.Key);
                if (times is not null && slots == 725 && batch is 1 or 4 && writers is 0 or 2 or 4)
                {
                    TimePair(times, eager, shared, expected);
                    pairs++;
                }
            }
        }
        Assert.AreEqual(report is null ? 32 : 360, rows);
        Assert.AreEqual(times is null ? 0 : 24, pairs);
    }
    /// <summary>Verifies snapshot counters exclude failed and unchanged stores behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SnapshotCountersExcludeFailedAndUnchangedStores()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.IsNull(heap.SnapshotWork);
        var work = new SnapshotServiceWork();
        heap.SnapshotWork = work;
        Assert.IsNull(heap.CreateArrayIdentity(1, 1, false, out var a));
        Assert.IsNull(heap.SnapshotArrayIdentity(a, out var b));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StoreArrayIdentity(b, 1, FromInt64(0)));
        Assert.IsNull(heap.StoreArrayIdentity(b, 0, FromInt64(0)));
        Assert.AreEqual(0L, work.Detachments);
        Assert.AreEqual(0L, work.PayloadWrites);
        Assert.AreEqual(3L, work.Allocations);
        Assert.IsNull(heap.ArrayIdentityReference(a, -1));
        Assert.IsNull(heap.ArrayIdentityReference(b, -1));
        Assert.AreEqual(3L, work.Releases);
        Assert.AreEqual(9L, work.ReleasedWords);
        heap.ValidateAllocationInvariants();
    }
}
