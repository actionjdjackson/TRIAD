using System.Diagnostics;
using System.Text;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static TernaryVm.Tests.ExpandedVmManagedStringArraySnapshotCostTests;
using static TernaryVm.Tests.ExpandedVmManagedStringArraySnapshotDensityTests;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmManagedStringArrayCrossoverTests
{
    private sealed record Sample(TernaryVmImage Image, bool Identity, long Steps, string Key, string Hash);

    private static ExpandedVmMachine Machine(TernaryVmImage image, bool identity, bool profile) =>
        new(image, profileGrowth: profile, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableStringArrayIdentities: identity);

    private static StreamWriter Output(string dir, string name) =>
        new(new FileStream(Path.Combine(dir, name), FileMode.CreateNew, FileAccess.Write),
            new UTF8Encoding(false)) { AutoFlush = true };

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

    [TestMethod]
    public void SnapshotCrossoverReconcilesWithIndependentCounts()
    {
        string? dir = Environment.GetEnvironmentVariable("TRIAD_4D4A_DIR");
        using var report = string.IsNullOrWhiteSpace(dir) ? null : Output(dir, "work.csv");
        using var times = string.IsNullOrWhiteSpace(dir) ? null : Output(dir, "timing.csv");
        const string keyColumns = "slots,populated,batch,writers,last_use,representation";
        report?.WriteLine(keyColumns + ",result,peak_heap_words,peak_machine_frames,guest_steps,image_words,stack_words,tir_sha256,image_sha256,count_reads,count_writes,header_reads,header_writes,payload_reads,payload_writes,copy_scan_reads,release_scan_reads,clear_writes,allocations,releases,allocated_words,released_words,eager_copies,snapshots,detachments,constructed_slots");
        times?.WriteLine(keyColumns + ",image_sha256,round,position,ticks,frequency,thread_bytes,guest_steps,result");
        int[] sizes = report is null ? [6] : [6, 100, 725];
        int[] batches = [1, 4];
        int[] counts = report is null ? [1, 3] : [0, 1, 2, 3, 4];
        int rows = 0, pairs = 0;
        foreach (int slots in sizes)
        foreach (int populated in (report is null ? new[] { 1, (slots + 1) / 2, slots } : new[] { 1, (slots + 3) / 4, (slots + 1) / 2, slots }).Distinct())
        foreach (int batch in batches)
        foreach (int writers in counts)
        {
            string tir = Workload(slots, populated, batch, writers);
            var p = TirParser.ParseAndValidate(tir);
            long expected = Expected(populated == slots, writers);
            Assert.AreEqual(expected, (long)new TirInterpreter().Run(p).Number);
            foreach (bool lastUse in new[] { false, true })
            {
                Sample Measure(bool identity)
                {
                    string key = FormattableString.Invariant(
                        $"{slots},{populated},{batch},{writers},{lastUse},{(identity ? "identity" : "eager")}");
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
                    CheckWork(w, slots, populated, writers, identity, key);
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
                if (times is not null && slots == 725 && (writers is 1 or 3 || populated == 1 || populated == slots))
                {
                    TimePair(times, eager, shared, expected);
                    pairs++;
                }
            }
        }
        Assert.AreEqual(report is null ? 48 : 480, rows);
        Assert.AreEqual(times is null ? 0 : 56, pairs);
    }

}
