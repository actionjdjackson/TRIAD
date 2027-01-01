using Triad.Architecture;
using Triad.Language;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains m2 scalar behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M2ScalarTests
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1ProcessorObservation Run(string image, M1PageMode mode, bool profile,
        M1ExecutionStatus expected = M1ExecutionStatus.Success, long budget = 100_000)
    {
        var kernel = new M1MemoryKernel(729 * 8, mode, profile);
        Assert.AreEqual(M1MemoryStatus.Success, kernel.TryLoad(1, image, out var context));
        Assert.IsNotNull(context);
        var cpu = kernel.Processor;
        Assert.AreEqual(M1ExecutionStatus.Success, cpu.TryRegister(context, M1ProcessorMode.User, 1, budget));
        Assert.AreEqual(M1ExecutionStatus.Success, cpu.TrySchedule(context));
        Assert.AreEqual(expected, cpu.TryRun());
        var state = M1ProcessorTests.Observe(cpu, context);
        Assert.AreEqual(expected == M1ExecutionStatus.Success, state.Halted);
        return state;
    }
    /// <summary>Verifies matches interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("let n: ti<12> = 6; return n * 7;")]
    [DataRow("var s: ti<12> = 0; for n in 1...24 { s += n; } return s;")]
    [DataRow("var s: ti<12> = 0; for n in 1...4 { if n == 2 { continue } s += n; if n == 3 { break } } return s;")]
    [DataRow("let n: ti<12> = -17; return n / 3;")]
    [DataRow("let n: ti<12> = -17; return n % 3;")]
    [DataRow("let n: ti<27> = 3812798742493; return n;")]
    [DataRow("let n: ti<12> = -3; return n <=> 2;")]
    [DataRow("let n: ti<12> = 2; return n == 2;")]
    [DataRow("let x: float = 1.5; return x + 2.25;")]
    [DataRow("let x: tf<21,6> = 1.5; return x * x;")]
    public void MatchesInterpreter(string source)
    {
        var program = TriadCompiler.Compile(source).Validated;
        var result = new TirInterpreter().Run(program);
        long expected = result.Float is { } f ? M1FloatCodec.Encode(f) : (long)result.Number;
        string image = M1ScalarBackend.Compile(program);
        StringAssert.StartsWith(image, "TRIADVM 5\nprofile M1\n");
        long? steps = null;
        foreach (var mode in new[] { M1PageMode.Host, M1PageMode.Modeled })
        foreach (bool profile in new[] { false, true })
        {
            var state = Run(image, mode, profile);
            Assert.IsFalse(state.Registers[0].Tagged);
            Assert.AreEqual(expected, state.Registers[0].Word);
            Assert.AreEqual(ExpandedMemoryGeometry.LogicalWords, state.Sp);
            steps ??= state.Steps;
            Assert.AreEqual(steps.Value, state.Steps);
        }
    }
    /// <summary>Verifies preserves faults and separate budgets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PreservesFaultsAndSeparateBudgets()
    {
        // Executes a local helper step used by the surrounding test scenario.
                static string Emit(string source, long limit = 100_000) =>
            M1ScalarBackend.Compile(TriadCompiler.Compile(source).Validated, limit);
        const string sum = "let n: ti<12> = 3; return n + 1;";
        foreach (var mode in new[] { M1PageMode.Host, M1PageMode.Modeled })
        {
            Run(Emit("let n: ti<12> = 0; return 1 / n;"), mode, false, M1ExecutionStatus.DivideByZero);
            Run(Emit("let n: ti<3> = 13; return n + 1;"), mode, false, M1ExecutionStatus.ArithmeticOverflow);
            Run(Emit(sum, 1), mode, false, M1ExecutionStatus.TirInstructionLimit);
            Run(Emit(sum), mode, false, M1ExecutionStatus.VmInstructionLimit, 1);
        }
    }
    /// <summary>Verifies rejects unsupported programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("var a: [ti<12>] = [1,2]; a.push(3); return a[0];")]
    [DataRow("let z: complex = 3.0 + 2i; return z;")]
    [DataRow("let s: string = \"hello\"; return s;")]
    public void RejectsUnsupportedPrograms(string source)
    {
        var program = TriadCompiler.Compile(source).Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => M1ScalarBackend.Compile(program));
    }
}
