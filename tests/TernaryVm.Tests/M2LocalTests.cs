using Triad.Language;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains m2 local behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M2LocalTests
{
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="peak">The peak the scenario value supplied by this test or contract helper.</param>
    /// <param name="created">The created the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
        private static void Check(ValidatedProgram program, int peak, int created,
        M1ExecutionStatus expected = M1ExecutionStatus.Success, int pages = 3)
    {
        var image = M1ScalarBackend.Compile(program, lastUse: true);
        long? steps = null;
        foreach (var mode in new[] { M1PageMode.Host, M1PageMode.Modeled })
        foreach (bool profile in new[] { false, true })
        {
            var kernel = new M1MemoryKernel(pages * 729, mode, profile);
            Assert.AreEqual(M1MemoryStatus.Success, kernel.TryLoad(1, image, out var c));
            Assert.IsNotNull(c);
            var cpu = kernel.Processor;
            Assert.AreEqual(M1ExecutionStatus.Success, cpu.TryRegister(c, M1ProcessorMode.User, 1, 100_000));
            Assert.AreEqual(M1ExecutionStatus.Success, cpu.TrySchedule(c));
            int previous = 0, count = 0, high = 0;
            M1ExecutionStatus status;
            M1ProcessorObservation state;
            do
            {
                status = cpu.TryStep();
                state = M1ProcessorTests.Observe(cpu, c);
                int live = c.Handles.LiveCount;
                if (live > previous) count++;
                previous = live;
                high = Math.Max(high, live);
            } while (status == M1ExecutionStatus.Success && !state.Halted);
            Assert.AreEqual(expected, status);
            Assert.AreEqual(peak, high);
            Assert.AreEqual(created, count);
            steps ??= state.Steps;
            Assert.AreEqual(steps.Value, state.Steps);
            if (state.Halted)
            {
                Assert.AreEqual((long)new TirInterpreter().Run(program).Number, state.Registers[0].Word);
                Assert.AreEqual(0, c.Handles.LiveCount);
                Assert.AreEqual(0, c.Handles.BackingCount);
                Assert.AreEqual(1, kernel.CommittedPages);
                Assert.IsFalse(state.Registers.Any(r => r.Tagged));
            }
            kernel.ValidateInvariants();
            kernel.Exit(1, c);
            Assert.AreEqual(0, kernel.CommittedPages);
            Assert.AreEqual(0, kernel.ResidentPages);
            kernel.ValidateInvariants();
        }
    }
    /// <summary>Verifies tir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Tir(string body) => TirParser.ParseAndValidate(
        "func @f() -> ti<27> { entry: %n: ti<27> = const 729 %z: ti<27> = const 0 " + body + " }");
    /// <summary>Verifies loop reclaims every iteration behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopReclaimsEveryIteration() => Check(TriadCompiler.Compile(
        "var sum: ti<12> = 0; for i in 1...128 { var a: [ti<12>] = [i,1,2,3,4,5,6]; sum += a[0]; } return sum;").Validated, 2, 256);
    /// <summary>Verifies reuses whole page and scrubs old data behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReusesWholePageAndScrubsOldData() => Check(Tir(
        "%a: buf<ti<27>> = mem.alloc %n mem.store %a,%z,%n " +
        "%b: buf<ti<27>> = mem.alloc %n %v: ti<27> = mem.load %b,%z ret %v"), 1, 2);
    /// <summary>Verifies overlap fails before source release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OverlapFailsBeforeSourceRelease() => Check(Tir(
        "%a: buf<ti<27>> = mem.alloc %n %b: buf<ti<27>> = mem.copy %a ret %n"),
        1, 1, M1ExecutionStatus.MemoryLimitExceeded);
    /// <summary>Verifies reuses hole while neighbor lives behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReusesHoleWhileNeighborLives() => Check(Tir(
        "%k: ti<27> = const 364 %a: buf<ti<27>> = mem.alloc %k " +
        "%b: buf<ti<27>> = mem.alloc %k mem.store %b,%z,%n mem.store %a,%z,%k " +
        "%c: buf<ti<27>> = mem.alloc %k %x: ti<27> = mem.load %c,%z " +
        "%y: ti<27> = mem.load %b,%z %r: ti<27> = tadd.checked %x,%y ret %r"), 2, 3);
    /// <summary>Verifies empty and dead buffers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyAndDeadBuffers() => Check(Tir(
        "%a: buf<ti<27>> = mem.alloc %z %b: buf<ti<27>> = mem.copy %a " +
        "%c: buf<ti<27>> = mem.alloc %n ret %z"), 1, 1);
    /// <summary>Verifies independent copy preserves original behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentCopyPreservesOriginal() => Check(Tir(
        "%k: ti<27> = const 2 %a: buf<ti<27>> = mem.alloc %k mem.store %a,%z,%n " +
        "%b: buf<ti<27>> = mem.copy %a mem.store %b,%z,%k " +
        "%x: ti<27> = mem.load %a,%z %y: ti<27> = mem.load %b,%z " +
        "%r: ti<27> = tadd.checked %x,%y ret %r"), 2, 2);
    /// <summary>Verifies extended lifetimes rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExtendedLifetimesRejected()
    {
        var p = Tir("%a: buf<ti<27>> = mem.alloc %n br next(%a) " +
            "next(%b: buf<ti<27>>): %v: ti<27> = mem.len %b ret %v");
        Assert.ThrowsExactly<NotSupportedException>(() => M1ScalarBackend.Compile(p, lastUse: true));
    }
    /// <summary>Verifies dynamic sizes fail closed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DynamicSizesFailClosed()
    {
        var p = Tir("%k: ti<27> = tadd.checked %z,%n %a: buf<ti<27>> = mem.alloc %k ret %n");
        Assert.ThrowsExactly<NotSupportedException>(() => M1ScalarBackend.Compile(p, lastUse: true));
    }
    /// <summary>Verifies four owners and spilled store behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FourOwnersAndSpilledStore() => Check(TriadCompiler.Compile(
        "var a: [ti<12>] = [1,2]; var b: [ti<12>] = [3,4]; var c: [ti<12>] = [5,6]; " +
        "c[1] = 38; return a[0] + b[0] + c[1];").Validated, 4, 6);
    /// <summary>Verifies fault with live spills behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FaultWithLiveSpills() => Check(Tir(
        "%k: ti<27> = const 2 %a: buf<ti<27>> = mem.alloc %k " +
        "%b: buf<ti<27>> = mem.copy %a %c: buf<ti<27>> = mem.copy %b " +
        "mem.store %c,%k,%z mem.store %a,%z,%k mem.store %b,%z,%k ret %k"),
        3, 3, M1ExecutionStatus.IndexOutOfBounds);
    /// <summary>Verifies failed transfer keeps both owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(4394)]
    [DataRow(4395)]
    [DataRow(4396)]
    public void FailedTransferKeepsBothOwners(int selector)
    {
        // Executes a local helper step used by the surrounding test scenario.
                static string Word(TernaryVmOpcode op, int reg = 0, long imm = 0) =>
            TernaryVmInstructionCodec.Encode(new(op, reg, 0, 0, imm)).ToString();
        // Executes a local helper step used by the surrounding test scenario.
                static string Li(int r, int n) => Word(TernaryVmOpcode.LoadImmediate, r, n);
        string sys = Word(TernaryVmOpcode.SystemCall, 0, 13);
        string[] code = [
            Word(TernaryVmOpcode.AdjustStack, 0, -1),
            Li(0,27), Li(2,1), Li(3,729), Li(5,4378), sys,
            Li(3,0), Li(5,4394), sys,
            Li(0,27), Li(2,1), Li(3,730), Li(5,4378), sys,
            Li(3,0), Li(5,selector), sys, Word(TernaryVmOpcode.Halt)];
        var k = new M1MemoryKernel(3 * 729, M1PageMode.Modeled, true);
        string text = $"TRIADVM 5\nprofile M1\nentry 0\nwords {code.Length}\n" + string.Join('\n', code) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success, k.TryLoad(1, text, out var c));
        Assert.IsNotNull(c);
        var cpu = k.Processor;
        Assert.AreEqual(M1ExecutionStatus.Success, cpu.TryRegister(c, M1ProcessorMode.User, 1, 100));
        Assert.AreEqual(M1ExecutionStatus.Success, cpu.TrySchedule(c));
        for (int i = 0; i < 16; i++) Assert.AreEqual(M1ExecutionStatus.Success, cpu.TryStep());
        var before = M1ProcessorTests.Observe(cpu, c);
        Assert.IsTrue(before.Registers[0].Owned);
        Assert.AreEqual(M1MemoryStatus.Success, c.TryLoadStackReference(0, out _));
        Assert.AreEqual(M1MemoryStatus.AccessDenied, c.TryWriteStack(0, 0));
        Assert.AreEqual(M1ExecutionStatus.OwnershipViolation, cpu.TryStep());
        var after = M1ProcessorTests.Observe(cpu, c);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        Assert.AreEqual(before.Pc, after.Pc);
        Assert.AreEqual(M1MemoryStatus.Success, c.TryLoadStackReference(0, out _));
        Assert.AreEqual(M1MemoryStatus.AccessDenied, c.TryWriteStack(0, 0));
        Assert.AreEqual(2, c.Handles.LiveCount);
        k.ValidateInvariants();
        k.Exit(1, c);
        Assert.AreEqual(0, k.CommittedPages);
    }
}
