using System.Security.Cryptography;
using System.Text;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmManagedStringArraySnapshotCostTests
{
    private const int Snapshots = 4;

    private static string Workload(int slots, int writers)
    {
        var tir = new StringBuilder();
        tir.AppendLine("func @snapshots() -> ti<12> {");
        tir.AppendLine("entry:");
        tir.AppendLine($"    %n: ti<12> = const {slots}");
        tir.AppendLine("    %zero: ti<12> = const 0");
        tir.AppendLine("    %three: ti<12> = const 3");
        tir.AppendLine("    %old: string = text.const \"A\"");
        tir.AppendLine("    %new: string = text.const \"BB\"");
        tir.AppendLine("    %a0: buf<string> = mem.alloc %n");
        tir.AppendLine("    mem.store %a0,%zero,%old");
        for (int i = 1; i <= Snapshots; i++)
            tir.AppendLine($"    %a{i}: buf<string> = mem.snapshot %a0");
        for (int i = 1; i <= writers; i++)
            tir.AppendLine($"    mem.store %a{i},%zero,%new");
        // Delay every read until all writes complete. The result encodes
        // the source and each snapshot separately, in that order.
        string previous = "%zero";
        for (int i = 0; i <= Snapshots; i++)
        {
            tir.AppendLine($"    %s{i}: string = mem.load %a{i},%zero");
            tir.AppendLine($"    %len{i}: ti<12> = text.count %s{i}");
            tir.AppendLine($"    %shift{i}: ti<12> = tmul.checked {previous},%three");
            tir.AppendLine($"    %acc{i}: ti<12> = tadd.checked %shift{i},%len{i}");
            previous = $"%acc{i}";
        }
        tir.AppendLine($"    ret {previous}");
        tir.AppendLine("}");
        return tir.ToString();
    }

    internal static string Digest(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal static ExpandedVmMachine Execute(TernaryVmImage image, bool identity, bool profile,
        long expected, string context)
    {
        var vm = new ExpandedVmMachine(image, profileGrowth: profile, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: identity);
        var stop = vm.Run(1_000_000);
        CheckExit(vm, stop, expected, $"{context}, profile={profile}");
        return vm;
    }

    internal static void CheckExit(ExpandedVmMachine vm, TernaryVmStopReason stop, long expected, string context)
    {
        Assert.AreEqual(TernaryVmStopReason.Halted, stop, $"{context}, trap={vm.Trap}");
        var end = vm.Snapshot();
        Assert.IsNull(end.Trap, context);
        Assert.AreEqual(expected, ToInt64(end.Registers[0]), context);
        Assert.AreEqual(end.Layout.StackBase, end.StackPointer, context);
        Assert.AreEqual(0, end.StackFrames, context);
        Assert.AreEqual(0, vm.Heap.LiveCount, context);
        Assert.AreEqual(0, vm.Heap.LiveWords, context);
        Assert.AreEqual(0, vm.Heap.MappedPages, context);
        Assert.AreEqual(0, vm.Heap.ResidentPages, context);
        vm.Heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void FourLiveSnapshotsMatchPredictedPeakDifference()
    {
        string? path = Environment.GetEnvironmentVariable("TRIAD_4D1_CSV");
        using var report = string.IsNullOrWhiteSpace(path) ? null :
            new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
        report?.WriteLine("slots,writers,last_use,representation,result,peak_heap_words,peak_machine_frames,guest_steps,image_words,stack_words,tir_sha256,image_sha256");
        int rows = 0;
        foreach (int slots in new[] { 1, 6, 100, 725 })
        for (int writers = 0; writers <= Snapshots; writers++)
        {
            string tir = Workload(slots, writers);
            var program = TirParser.ParseAndValidate(tir);
            // Base-three digits 11111, 12111, 12211, 12221, 12222.
            long expected = new long[] { 121, 148, 157, 160, 161 }[writers];
            string fixture = $"slots={slots}, writers={writers}";
            Assert.AreEqual(expected, (long)new TirInterpreter().Run(program).Number, fixture);
            foreach (bool lastUse in new[] { false, true })
            {
                int Measure(bool identity)
                {
                    string mode = identity ? "identity" : "eager";
                    string context = $"{fixture}, lastUse={lastUse}, mode={mode}";
                    var artifact = TernaryVmBackend.Compile(program, expandedV5: true,
                        enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
                        enableStringArrayIdentities: identity, expandedStringLastUse: lastUse);
                    string serialized = TernaryVmImageCodec.Serialize(artifact.Image);
                    var image = TernaryVmImageCodec.Parse(serialized);
                    long steps = Execute(image, identity, false, expected, context).MachineSteps;
                    var vm = Execute(image, identity, true, expected, context);
                    Assert.AreEqual(steps, vm.MachineSteps, context);
                    var metrics = vm.GrowthMetrics!;
                    report?.WriteLine(FormattableString.Invariant(
                        $"{slots},{writers},{lastUse},{mode},{ToInt64(vm.Snapshot().Registers[0])},{metrics.PeakLogicalHeapWords},{metrics.PeakAllocatedFrames},{steps},{image.Words.Count},{artifact.StackWords},{Digest(tir)},{Digest(serialized)}"));
                    report?.Flush();
                    rows++;
                    return metrics.PeakLogicalHeapWords;
                }

                int eager = Measure(false);
                int shared = Measure(true);
                int predicted = (Snapshots - writers) * (slots + 4) - 2 * (Snapshots + 1);
                Assert.AreEqual(predicted, eager - shared,
                    $"{fixture}, lastUse={lastUse}, eager={eager}, identity={shared}");
            }
        }
        Assert.AreEqual(80, rows);
    }
}
