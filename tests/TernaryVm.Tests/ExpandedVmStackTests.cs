using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm stack behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStackTests
{
    private const int Top = 387420489;
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="limit">The limit the scenario value supplied by this test or contract helper.</param>
    /// <param name="top">The top the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(string code, int limit = 386889048, int top = Top) =>
        new(new TernaryVmImage(new TernaryVmAssembler().Assemble(code).Words, version: 5), limit, top);
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="sp">The sp the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="frames">The frames the scenario value supplied by this test or contract helper.</param>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    
    private static void Check(ExpandedVmMachine vm, int sp, int pages, int frames, int image = 1)
    {
        var s = vm.Snapshot();
        Assert.AreEqual(sp, s.StackPointer);
        Assert.AreEqual(pages, s.StackPages);
        Assert.AreEqual(frames, s.StackFrames);
        Assert.AreEqual(image, s.ImageFrames);
        Assert.AreEqual(0, s.HeapFrames);
        Assert.AreEqual(729 - image - frames, s.FreeFrames);
    }
    /// <summary>Verifies fault behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    
    private static void Fault(ExpandedVmMachine vm, TernaryVmTrap trap, long address)
    {
        var before = vm.Snapshot();
        vm.Step();
        vm.Step(); // Terminal step cannot charge or retry.
        var after = vm.Snapshot();
        Assert.AreEqual(TernaryVmState.Trapped, after.State);
        Assert.AreEqual(trap, after.Trap);
        Assert.AreEqual(address, after.AccessFault?.Address);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
        Check(vm, before.StackPointer, before.StackPages, before.StackFrames, before.ImageFrames);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
    }
    /// <summary>Verifies first write materializes even zero and complete pop reclaims leaf behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FirstWriteMaterializesEvenZeroAndCompletePopReclaimsLeaf()
    {
        var vm = Machine("ADJSP -730\nLDSP r1, 729\nSTSP r1, 0\nADJSP 730\nHALT");
        vm.Step();
        vm.Step();
        Check(vm, Top - 730, 2, 0);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[1]));
        Assert.AreEqual(2187, vm.Snapshot().ReservedTableEntries);
        vm.Step();
        Check(vm, Top - 730, 2, 1);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(2));
        Check(vm, Top, 0, 0);
        Assert.AreEqual(1458, vm.Snapshot().ReservedTableEntries);
    }
    /// <summary>Verifies partial pop clears only released words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PartialPopClearsOnlyReleasedWords()
    {
        var vm = Machine("ADJSP -2\nLI r0, -57\nSTSP r0, 0\nSTSP r0, 1\nADJSP 1\nADJSP -1\nLDSP r1, 0\nLDSP r2, 1\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(9));
        Check(vm, Top - 2, 1, 1);
        var s = vm.Snapshot();
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(s.Registers[1]));
        Assert.AreEqual(-57L, TernaryVmInteger.ToInt64(s.Registers[2]));
    }
    /// <summary>Verifies crossing pop releases full pages and clears retained prefix behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CrossingPopReleasesFullPagesAndClearsRetainedPrefix()
    {
        var vm = Machine("ADJSP -1460\nLI r0, 91\nSTSP r0, 0\nSTSP r0, 2\nSTSP r0, 731\nSTSP r0, 732\n" +
            "ADJSP 732\nADJSP -732\nLDSP r1, 0\nLDSP r2, 2\nLDSP r3, 731\nLDSP r4, 732\nHALT");
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(6));
        Check(vm, Top - 1460, 3, 3);
        vm.Step();
        Check(vm, Top - 728, 1, 1);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(6));
        Check(vm, Top - 1460, 3, 1);
        var s = vm.Snapshot();
        for (int i = 1; i <= 3; i++) Assert.AreEqual(0L, TernaryVmInteger.ToInt64(s.Registers[i]));
        Assert.AreEqual(91L, TernaryVmInteger.ToInt64(s.Registers[4]));
    }
    /// <summary>Verifies raw and stack transfers use identical words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawAndStackTransfersUseIdenticalWords()
    {
        var vm = Machine("ADJSP -2\nLI r1, 2185\nLI r2, 42\nST r2, r1, 0\nLDSP r3, 0\nSTSP r3, 1\nLD r4, r1, 1\nHALT", 1458, 2187);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(8));
        Check(vm, 2185, 1, 1);
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[4]));
    }
    /// <summary>Verifies raw access cannot reach popped words or guard behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawAccessCannotReachPoppedWordsOrGuard()
    {
        foreach (int address in new[] { 1457, 2185 })
        {
            var vm = Machine($"ADJSP -2\nSTSP r0, 0\nADJSP 1\nLD r0, r1, {address}", 1458, 2187);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(3));
            Fault(vm, TernaryVmTrap.MemoryBounds, address);
            Assert.AreEqual(address == 1457 ? ExpandedVmAccessFailure.GuardPage : ExpandedVmAccessFailure.InactiveStack,
                vm.AccessFault?.Reason);
        }
    }
    /// <summary>Verifies exact stack limit and large adjustments are checked before narrowing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactStackLimitAndLargeAdjustmentsAreCheckedBeforeNarrowing()
    {
        var vm = Machine("ADJSP -729\nADJSP 0\nADJSP -1", 1458, 2187);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(2));
        Check(vm, 1458, 1, 0);
        Fault(vm, TernaryVmTrap.StackBounds, 1457);
        foreach (long delta in new[] { 1L, -4294967296L, 4294967296L })
            Fault(Machine($"ADJSP {delta}"), TernaryVmTrap.StackBounds, Top + delta);
    }
    /// <summary>Verifies relative offsets cannot escape the active stack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RelativeOffsetsCannotEscapeTheActiveStack()
    {
        foreach (string op in new[] { "LDSP", "STSP" })
        foreach (long offset in new[] { -1L, 2L, 4294967296L })
        {
            var vm = Machine($"ADJSP -2\n{op} r0, {offset}");
            vm.Step();
            Fault(vm, TernaryVmTrap.StackBounds, Top - 2L + offset);
        }
    }
    /// <summary>Verifies maximum image allows zero reads but rejects first stack write behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MaximumImageAllowsZeroReadsButRejectsFirstStackWrite()
    {
        var code = new TernaryVmAssembler().Assemble("ADJSP -2\nADJSP 1\nLI r0, 5\nLDSP r0, 0\nSTSP r0, 0").Words;
        var words = code.Concat(Enumerable.Repeat(code[2], 531441 - code.Count));
        var vm = new ExpandedVmMachine(new TernaryVmImage(words, version: 5));
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(4));
        Check(vm, Top - 1, 1, 0, 729);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
        Fault(vm, TernaryVmTrap.MemoryLimitExceeded, Top - 1);
        Assert.AreEqual(ExpandedVmAccessFailure.FrameExhaustion, vm.AccessFault?.Reason);
    }
    /// <summary>Verifies stack round trip agrees with legacy execution behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StackRoundTripAgreesWithLegacyExecution()
    {
        const string code = "ADJSP -730\nLI r1, 81\nSTSP r1, 729\nLDSP r0, 729\nADJSP 730\nHALT";
        var legacy = new TernaryVmMachine(new TernaryVmAssembler().Assemble(code, 4)).Run(6);
        var vm = Machine(code);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(6));
        Assert.AreEqual(legacy.StepsExecuted, vm.MachineSteps);
        CollectionAssert.AreEqual(legacy.Snapshot.Registers.ToArray(), vm.Snapshot().Registers.ToArray());
        Check(vm, Top, 0, 0);
    }
}
