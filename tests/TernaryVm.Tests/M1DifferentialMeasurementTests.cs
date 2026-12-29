using System.Diagnostics;
using System.Text.Json;
using Triad.Architecture;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.TernaryVmOpcode;

namespace TernaryVm.Tests;

[TestClass]
[DoNotParallelize]
public sealed class M1DifferentialMeasurementTests
{
    private const int W = ExpandedMemoryGeometry.PageWords, N = 8192, First = W * (W - 1);
    private const int Pages = 1 + (3 * N + W - 1) / W;
    private const int Limit = 100000;
    private sealed record Guest(string Name, int Budget, long Steps, long Result, string[] Code);
    private sealed record Run(M1MemoryKernel Kernel, M1ContextMemory Memory, bool Modeled, bool Profile)
    {
        internal M1Processor Cpu => Kernel.Processor;
        internal M1ProcessorObservation State => M1ProcessorTests.Observe(Cpu, Memory);
    }

    private static string E(TernaryVmOpcode op, int d = 0, int a = 0, int b = 0, long imm = 0) =>
        TernaryVmInstructionCodec.Encode(new(op, d, a, b, imm)).ToString();
    private static string Li(int d, long value) => E(LoadImmediate, d, imm: value);

    private static IEnumerable<Guest> Guests()
    {
        string sys = E(SystemCall, imm: 13), halt = E(Halt);
        yield return new("vector", Limit, 10 * N + 5, (long)N * (N - 1), [
            Li(1, First), Li(2, First + N), Li(3, First + 2 * N), Li(4, N),
            E(Load, 5, 1), E(Load, 6, 2), E(Add, 7, 5, 6), E(Store, 7, 3),
            E(Add, 0, 0, 7), E(AddImmediate, 1, 1, imm: 1), E(AddImmediate, 2, 2, imm: 1),
            E(AddImmediate, 3, 3, imm: 1), E(AddImmediate, 4, 4, imm: -1),
            E(BranchPositive, a: 4, imm: -10), halt]);
        yield return new("handle", Limit, 9, 42, [
            Li(0, 27), Li(2, 1), Li(3, W), Li(5, 4378), sys, Li(5, 4380), sys, Li(0, 42), halt]);
        yield return new("shared", Limit, 12, 1, [
            Li(0, 1), Li(2, W), Li(5, 4385), sys, Li(5, 4390), sys,
            Li(5, 4391), sys, Li(5, 4388), sys, E(Move, 0, 3), halt]);
        yield return new("budget", 1, 1, -42, [Li(0, -42), halt]);
    }

    private static Run Start(Guest g, int variant)
    {
        bool modeled = variant >= 2, profile = variant % 2 == 1;
        var k = new M1MemoryKernel(Pages * W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        string image = $"TRIADVM 5\nprofile M1\nentry 0\nwords {g.Code.Length}\n" + string.Join('\n', g.Code) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success, k.TryLoad(1, image, out var c));
        Assert.IsNotNull(c);
        if (g.Name == "vector")
        {
            Assert.AreEqual(M1MemoryStatus.Success, c.TryReserve(First, Pages - 1, M1DataRights.ReadWrite, false, out _));
            for (int i = 0; i < N; i++)
            {
                Assert.AreEqual(M1MemoryStatus.Success, c.TryWrite(First + i, i));
                Assert.AreEqual(M1MemoryStatus.Success, c.TryWrite(First + N + i, N - 1 - i));
            }
        }
        Assert.AreEqual(M1ExecutionStatus.Success, k.Processor.TryRegister(c, M1ProcessorMode.User, 1, g.Budget));
        Assert.AreEqual(M1ExecutionStatus.Success, k.Processor.TrySchedule(c));
        return new(k, c, modeled, profile);
    }

    private static void Same(M1ProcessorObservation expected, M1ProcessorObservation actual)
    {
        Assert.AreEqual(expected, actual with { Registers = expected.Registers });
        Assert.IsTrue(expected.Registers.SequenceEqual(actual.Registers));
    }

    private static void Finish(Guest g, Run r)
    {
        if (g.Name == "vector")
            for (int i = 0; i < N; i++)
            {
                Assert.AreEqual(M1MemoryStatus.Success, r.Memory.TryRead(First + 2 * N + i, out long word));
                Assert.AreEqual(N - 1L, word);
            }
        Assert.AreEqual(g.Name == "vector" ? Pages : 1, r.Kernel.ResidentPages);
        r.Kernel.ValidateInvariants();
        r.Kernel.Exit(1, r.Memory);
        r.Kernel.ValidateInvariants();
        Assert.AreEqual((0, 0), (r.Kernel.CommittedPages, r.Kernel.ResidentPages));
    }

    // No timing or traffic sampling here. Observation itself touches modeled storage.
    private static M1ProcessorObservation Trace(Guest g)
    {
        var runs = Enumerable.Range(0, 4).Select(i => Start(g, i)).ToArray();
        int attempts = g.Name == "budget" ? 2 : (int)g.Steps;
        for (int i = 0; i < attempts; i++)
        {
            long pc = g.Name == "vector" && i >= 4 && i < attempts - 1 ? 4 + (i - 4) % 10 :
                g.Name == "vector" && i == attempts - 1 ? 14 : i;
            var before = runs[0].State;
            Assert.AreEqual(pc, before.Pc);
            Assert.AreEqual((long)i, before.Steps);
            bool denied = i == g.Budget;
            foreach (var r in runs)
            {
                if (r != runs[0]) Same(before, r.State);
                Assert.AreEqual(denied ? M1ExecutionStatus.VmInstructionLimit : M1ExecutionStatus.Success,
                    r.Cpu.TryStep());
            }
        }
        var final = runs[0].State;
        Assert.AreEqual(g.Result, final.Registers[0].Word);
        Assert.AreEqual(g.Steps, final.Steps);
        Assert.AreEqual(g.Code.Length - 1L, final.Pc);
        Assert.AreEqual(g.Name != "budget", final.Halted);
        Assert.AreEqual(g.Name == "budget" ? new M1Fault(M1ExecutionStatus.VmInstructionLimit, 1, null) :
            (M1Fault?)null, final.Fault);
        foreach (var r in runs)
        {
            Same(final, r.State);
            Finish(g, r);
        }
        return final;
    }

    private static Dictionary<string, M1MetadataUsage> Snapshot(Run r) => !r.Modeled ? [] : new()
    {
        ["map"] = r.Memory.Map!.Store.Usage,
        ["backing"] = r.Kernel.Backings!.Store.Usage,
        ["handle"] = r.Memory.HandleMap!.Store.Usage,
        ["control"] = r.Memory.Control!.Store.Usage,
        ["sequence"] = r.Kernel.Sequences!.Store.Usage,
        ["execution"] = r.Memory.Execution!.Store.Usage
    };

    private static void Measure(Guest g, Run r, M1ProcessorObservation expected, int round)
    {
        var before = Snapshot(r);
        long? walks = r.Memory.Map?.Walks, checks = r.Memory.HandleMap?.Checks;
        int resident = r.Kernel.ResidentPages;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var status = r.Cpu.TryRun();
        long ticks = Stopwatch.GetTimestamp() - start;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        var after = Snapshot(r);
        var row = new Dictionary<string, object?>
        {
            ["guest"] = g.Name, ["mode"] = r.Modeled ? "modeled" : "host", ["profile"] = r.Profile,
            ["round"] = round, ["ticks"] = ticks, ["frequency"] = Stopwatch.Frequency, ["allocatedBytes"] = bytes,
            ["installedPages"] = Pages, ["pageWords"] = W, ["handleLimit"] = M1LocalHandle.MaximumSlot,
            ["budget"] = g.Budget, ["residentBefore"] = resident, ["residentAfter"] = r.Kernel.ResidentPages,
            ["committedAfter"] = r.Kernel.CommittedPages, ["walks"] = r.Memory.Map?.Walks - walks,
            ["handleChecks"] = r.Memory.HandleMap?.Checks - checks, ["status"] = status.ToString()
        };
        foreach (var (name, usage) in after)
        {
            var initial = before[name];
            Assert.AreEqual(r.Profile, usage.Reads.HasValue);
            Assert.AreEqual(r.Profile, usage.Writes.HasValue);
            row[name + "Reads"] = usage.Reads - initial.Reads;
            row[name + "Writes"] = usage.Writes - initial.Writes;
            row[name + "Reserved"] = usage.ReservedWords;
            row[name + "Peak"] = usage.PeakActiveWords;
            row[name + "BlockPeak"] = usage.PeakBlockWords;
        }
        Assert.AreEqual(expected.Fault?.Status ?? M1ExecutionStatus.Success, status);
        var actual = r.State;
        Same(expected, actual);
        row["steps"] = actual.Steps;
        row["result"] = actual.Registers[0].Word;
        row["pc"] = actual.Pc;
        Finish(g, r);
        if (round > 0) Console.WriteLine("M1JD " + JsonSerializer.Serialize(row));
    }

    [TestMethod]
    public void EncodedGuestsAgreeAtEveryBoundaryAndAcrossMeasurementRuns()
    {
        int rounds = int.Parse(Environment.GetEnvironmentVariable("TRIAD_M1JD_ROUNDS") ?? "1",
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.IsTrue(rounds is >= 1 and <= 100);
        foreach (var g in Guests())
        {
            var expected = Trace(g);
            for (int round = 0; round <= rounds; round++)
                for (int i = 0; i < 4; i++)
                    Measure(g, Start(g, (i + round) % 4), expected, round);
        }
    }
}
