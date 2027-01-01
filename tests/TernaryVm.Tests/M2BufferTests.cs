using Triad.Architecture;
using Triad.Language;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains m2 buffer behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M2BufferTests
{
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="peak">The peak the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="tirBudget">The tir budget the scenario value supplied by this test or contract helper.</param>
        private static void Check(ValidatedProgram program, int peak, int pages = 8,
        M1ExecutionStatus expected = M1ExecutionStatus.Success, long tirBudget = 100_000)
    {
        string image = M1ScalarBackend.Compile(program, tirBudget);
        long? steps = null;
        foreach (var mode in new[] { M1PageMode.Host, M1PageMode.Modeled })
        foreach (bool profile in new[] { false, true })
        {
            var kernel = new M1MemoryKernel(pages * ExpandedMemoryGeometry.PageWords, mode, profile);
            Assert.AreEqual(M1MemoryStatus.Success, kernel.TryLoad(1, image, out var context));
            Assert.IsNotNull(context);
            int baseline = kernel.CommittedPages;
            var cpu = kernel.Processor;
            Assert.AreEqual(M1ExecutionStatus.Success, cpu.TryRegister(context, M1ProcessorMode.User, 1, 100_000));
            Assert.AreEqual(M1ExecutionStatus.Success, cpu.TrySchedule(context));
            int live = 0;
            M1ExecutionStatus status;
            M1ProcessorObservation state;
            do
            {
                status = cpu.TryStep();
                state = M1ProcessorTests.Observe(cpu, context);
                live = Math.Max(live, context.Handles.LiveCount);
            } while (status == M1ExecutionStatus.Success && !state.Halted);
            Assert.AreEqual(expected, status);
            Assert.AreEqual(peak, live);
            steps ??= state.Steps;
            Assert.AreEqual(steps.Value, state.Steps);
            if (expected == M1ExecutionStatus.Success)
            {
                var result = new TirInterpreter().Run(program);
                long word = result.Float is { } f ? M1FloatCodec.Encode(f) : (long)result.Number;
                Assert.AreEqual(word, state.Registers[0].Word);
                Assert.IsFalse(state.Registers.Any(r => r.Tagged));
                Assert.AreEqual(0, context.Handles.LiveCount);
                Assert.AreEqual(0, context.Handles.BackingCount);
                Assert.AreEqual(baseline, kernel.CommittedPages);
                Assert.AreEqual(ExpandedMemoryGeometry.LogicalWords, state.Sp);
            }
            kernel.ValidateInvariants();
            kernel.Exit(1, context);
            Assert.AreEqual(0, kernel.CommittedPages);
            Assert.AreEqual(0, kernel.ResidentPages);
            kernel.ValidateInvariants();
        }
    }
    /// <summary>Verifies bound array matches interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("var a: [ti<12>] = [10,20]; a[1] = 32; return a[0]+a[1];")]
    [DataRow("let a: [float] = [1.5,2.5]; return a[1];")]
    [DataRow("var a: [tf<21,6>] = [3.0]; a[0] = 1.5; return a[0];")]
    [DataRow("let a: [bool] = [true,false]; return a[0];")]
    [DataRow("let i: ti<12> = 1; var a: [ti<12>] = [-7,9]; return a[i];")]
    [DataRow("var a: [ti<12>] = [1,2,3]; return a.count;")]
    [DataRow("let a: [trit] = [1 <=> 2, 2 <=> 2]; return a[0];")]
    public void BoundArrayMatchesInterpreter(string source) => Check(TriadCompiler.Compile(source).Validated, 2);
    /// <summary>Verifies buffer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Buffer(int count, string body) => TirParser.ParseAndValidate(
        $"func @f() -> ti<27> {{ entry: %n: ti<27> = const {count} %z: ti<27> = const 0 " +
        $"%a: buf<ti<27>> = mem.alloc %n {body} }}");
    /// <summary>Verifies copy has independent storage behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CopyHasIndependentStorage() => Check(Buffer(2,
        "%v: ti<27> = const 42 mem.store %a,%z,%v %b: buf<ti<27>> = mem.copy %a " +
        "mem.store %b,%z,%z %x: ti<27> = mem.load %a,%z %y: ti<27> = mem.load %b,%z " +
        "%r: ti<27> = tadd.checked %x,%y ret %r"), 2);
    /// <summary>Verifies no handle for empty buffer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NoHandleForEmptyBuffer() => Check(Buffer(0,
        "%b: buf<ti<27>> = mem.copy %a %r: ti<27> = mem.len %b ret %r"), 0, 2);
    /// <summary>Verifies cross page and default zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CrossPageAndDefaultZero() => Check(Buffer(730,
        "%i: ti<27> = const 729 mem.store %a,%i,%n %x: ti<27> = mem.load %a,%i " +
        "%y: ti<27> = mem.load %a,%z %r: ti<27> = tadd.checked %x,%y ret %r"), 1, 4);
    /// <summary>Verifies denials and exit cleanup behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DenialsAndExitCleanup()
    {
        Check(Buffer(-1, "ret %z"), 0, 3, M1ExecutionStatus.InvalidAllocationSize);
        Check(Buffer(730, "ret %z"), 0, 3, M1ExecutionStatus.MemoryLimitExceeded);
        Check(Buffer(729, "%b: buf<ti<27>> = mem.copy %a ret %z"), 1, 3, M1ExecutionStatus.MemoryLimitExceeded);
        Check(Buffer(0, "%v: ti<27> = mem.load %a,%z ret %v"), 0, 2, M1ExecutionStatus.IndexOutOfBounds);
        Check(Buffer(2, "mem.store %a,%n,%z ret %z"), 1, 3, M1ExecutionStatus.IndexOutOfBounds);
        Check(Buffer(2, "%i: ti<27> = const -1 %x: ti<27> = mem.load %a,%i ret %x"), 1, 3, M1ExecutionStatus.IndexOutOfBounds);
        Check(Buffer(1, "ret %n"), 1, 3, M1ExecutionStatus.TirInstructionLimit, 3);
    }
    /// <summary>Verifies excess owners rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("%b: buf<ti<27>> = mem.alloc %n ret %z")]
    [DataRow("%b: buf<ti<27>> = mem.copy %a %c: buf<ti<27>> = mem.copy %b ret %z")]
    public void ExcessOwnersRejected(string body)
    {
        var program = Buffer(2, body);
        Assert.ThrowsExactly<NotSupportedException>(() => M1ScalarBackend.Compile(program));
    }
}
