using Triad.Language;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains r6 a register behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class R6ARegisterTests
{
    /// <summary>Verifies count stack instructions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <param name="expectedSteps">The expected steps the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("sum", "var s: ti<12> = 0; for n in 1...24 { s += n; } return s;", false, 1171)]
    [DataRow("buffer", "var a: [ti<12>] = [10,20]; a[1]=32; return a[0]+a[1];", false, 184)]
    [DataRow("spill", "var a: [ti<12>] = [1,2]; var b: [ti<12>] = [3,4]; var c: [ti<12>] = [5,6]; c[1]=38; return a[0]+b[0]+c[1];", true, 424)]
    [DataRow("reuse", "var sum: ti<12> = 0; for i in 1...128 { var a: [ti<12>] = [i,1,2,3,4,5,6]; sum += a[0]; } return sum;", true, 39443)]
    public void CountStackInstructions(string name, string source, bool reclaim, int expectedSteps)
    {
        var program = TriadCompiler.Compile(source).Validated;
        long expected = (long)new TirInterpreter().Run(program).Number;
        string image = M1ScalarBackend.Compile(program, lastUse: reclaim);
        // Decode a separate copy to avoid extra guest fetches during observation.
        var words = image.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(4)
            .Select(line => line.Aggregate(0L, (n, t) => 3*n + (t == '+' ? 1 : t == '-' ? -1 : 0))).ToArray();
        string? baseline = null;
        foreach (var mode in new[] { M1PageMode.Host, M1PageMode.Modeled })
        {
            var k = new M1MemoryKernel(2187, mode, false);
            Assert.AreEqual(M1MemoryStatus.Success, k.TryLoad(1, image, out var c));
            Assert.IsNotNull(c);
            var cpu = k.Processor;
            Assert.AreEqual(M1ExecutionStatus.Success, cpu.TryRegister(c, M1ProcessorMode.User, 1, 100_000));
            Assert.AreEqual(M1ExecutionStatus.Success, cpu.TrySchedule(c));
            int loads = 0, stores = 0, spills = 0, borrows = 0, takes = 0;
            var state = M1ProcessorTests.Observe(cpu, c);
            while (!state.Halted)
            {
                Assert.AreEqual(M1ExecutionStatus.Success, M1Instruction.Decode(words[state.Pc], out var op));
                if (op.Opcode == M1Opcode.LoadStack) loads++;
                if (op.Opcode == M1Opcode.StoreStack) stores++;
                if (op.Opcode == M1Opcode.SystemCall && op.Immediate == 13)
                    switch (state.Registers[5].Word)
                    {
                        case 4394: spills++; break;
                        case 4395: borrows++; break;
                        case 4396: takes++; break;
                    }
                Assert.AreEqual(M1ExecutionStatus.Success, cpu.TryStep());
                state = M1ProcessorTests.Observe(cpu, c);
            }
            Assert.AreEqual(expected, state.Registers[0].Word);
            Assert.AreEqual((long)expectedSteps, state.Steps);
            Assert.AreEqual(spills, takes);
            Assert.AreEqual(name == "spill", spills > 0);
            string row = $"R6A {name} steps={state.Steps} LDSP={loads} STSP={stores} spill={spills} borrow={borrows} take={takes}";
            baseline ??= row;
            Assert.AreEqual(baseline, row);
            k.Exit(1, c);
        }
        Console.WriteLine(baseline);
    }
}
