using System.Text;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static TernaryVm.Tests.ExpandedVmManagedStringArraySnapshotCostTests;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array snapshot density behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArraySnapshotDensityTests
{
    private const int Copies = 4;
    /// <summary>Verifies workload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="slots">The slots the scenario value supplied by this test or contract helper.</param>
    /// <param name="dense">The dense the scenario value supplied by this test or contract helper.</param>
    /// <param name="batch">The batch the scenario value supplied by this test or contract helper.</param>
    /// <param name="writers">The writers the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static string Workload(int slots, bool dense, int batch, int writers) =>
        Workload(slots, dense ? slots : 1, batch, writers);
    /// <summary>Verifies workload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="slots">The slots the scenario value supplied by this test or contract helper.</param>
    /// <param name="populated">The populated the scenario value supplied by this test or contract helper.</param>
    /// <param name="batch">The batch the scenario value supplied by this test or contract helper.</param>
    /// <param name="writers">The writers the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static string Workload(int slots, int populated, int batch, int writers)
    {
        var tir = new StringBuilder();
        tir.AppendLine($$"""
            func @density() -> ti<12> {
            entry:
                %n: ti<12> = const {{slots}}
                %limit: ti<12> = const {{populated}}
                %last: ti<12> = const {{slots - 1}}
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
        string previous = "%zero";
        // Executes a local helper step used by the surrounding test scenario.
                void Observe(int id)
        {
            foreach (string index in new[] { "zero", "last" })
            {
                string tag = $"{id}{index}";
                tir.AppendLine($"    %s{tag}: string = mem.load %a{id},%{index}");
                tir.AppendLine($"    %len{tag}: ti<12> = text.count %s{tag}");
                tir.AppendLine($"    %shift{tag}: ti<12> = tmul.checked {previous},%three");
                tir.AppendLine($"    %acc{tag}: ti<12> = tadd.checked %shift{tag},%len{tag}");
                previous = $"%acc{tag}";
            }
        }
        for (int first = 1; first <= Copies; first += batch)
        {
            int stop = first + batch;
            for (int id = first; id < stop; id++)
                tir.AppendLine($"    %a{id}: buf<string> = mem.snapshot %a0");
            for (int id = first; id < stop && id <= writers; id++)
                tir.AppendLine($"    mem.store %a{id},%zero,%new");
            for (int id = first; id < stop; id++) Observe(id);
        }
        Observe(0);
        tir.AppendLine($"    ret {previous}");
        tir.AppendLine("}");
        return tir.ToString();
    }
    /// <summary>Verifies expected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="dense">The dense the scenario value supplied by this test or contract helper.</param>
    /// <param name="writers">The writers the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static long Expected(bool dense, int writers)
    {
        // Pair of ternary digits per array. The source always comes last.
        long result = 0;
        for (int i = 1; i <= Copies + 1; i++)
            result = 9 * result + (i <= writers ? 6 : 3) + (dense ? 1 : 0);
        return result;
    }
    /// <summary>Verifies snapshot peaks follow batch lifetime and density behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SnapshotPeaksFollowBatchLifetimeAndDensity()
    {
        string? path = Environment.GetEnvironmentVariable("TRIAD_4D2_CSV");
        using var report = string.IsNullOrWhiteSpace(path) ? null :
            new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(false));
        report?.WriteLine("slots,density,batch,writers,last_use,representation,result,peak_heap_words,predicted_heap_words,peak_machine_frames,guest_steps,image_words,stack_words,tir_sha256,image_sha256");
        int[] sizes = report is null ? [100] : [6, 100, 725];
        int[] writerCounts = report is null ? [0, 4] : [0, 1, 2, 3, 4];
        int rows = 0;
        foreach (int slots in sizes)
        foreach (bool dense in new[] { false, true })
        foreach (int batch in new[] { 1, 2, 4 })
        foreach (int writers in writerCounts)
        {
            string tir = Workload(slots, dense, batch, writers);
            var program = TirParser.ParseAndValidate(tir);
            long expected = Expected(dense, writers);
            string density = dense ? "dense" : "sparse";
            string fixture = $"slots={slots}, density={density}, batch={batch}, writers={writers}";
            Assert.AreEqual(expected, (long)new TirInterpreter().Run(program).Number, fixture);
            foreach (bool lastUse in new[] { false, true })
            foreach (bool identity in new[] { false, true })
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
                int live = lastUse ? batch : Copies;
                int predicted = 10 + (identity
                    ? 2 * (live + 1) + (1 + Math.Min(live, writers)) * (slots + 4)
                    : (live + 1) * (slots + 4));
                report?.WriteLine(FormattableString.Invariant(
                    $"{slots},{density},{batch},{writers},{lastUse},{mode},{ToInt64(vm.Snapshot().Registers[0])},{metrics.PeakLogicalHeapWords},{predicted},{metrics.PeakAllocatedFrames},{steps},{image.Words.Count},{artifact.StackWords},{Digest(tir)},{Digest(serialized)}"));
                report?.Flush();
                rows++;
                Assert.AreEqual(predicted, metrics.PeakLogicalHeapWords, context);
            }
        }
        Assert.AreEqual(report is null ? 48 : 360, rows);
    }
}
