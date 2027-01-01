using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm heap service behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmHeapServiceTests
{
    private const string Allocate = "LI r5, 3646\nSYS 13\n";
    private const string Free = "LI r5, 3647\nSYS 13\n";
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="limit">The limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(string code, int limit = ExpandedVmLayout.DefaultStackLimit) =>
        new(new TernaryVmImage(new TernaryVmAssembler().Assemble(code).Words, version: 5), limit);
    /// <summary>Verifies fault behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="setup">The setup the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Fault(ExpandedVmMachine vm, int setup, TernaryVmTrap expected)
    {
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(setup));
        var before = vm.Snapshot();
        int live = vm.Heap.LiveCount;
        int words = vm.Heap.LiveWords;
        vm.Step();
        vm.Step();
        var after = vm.Snapshot();
        Assert.AreEqual(TernaryVmState.Trapped, after.State);
        Assert.AreEqual(expected, after.Trap);
        Assert.IsNull(after.UnsupportedOpcode);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.HeapPages, after.HeapPages);
        Assert.AreEqual(before.HeapFrames, after.HeapFrames);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
        Assert.AreEqual(live, vm.Heap.LiveCount);
        Assert.AreEqual(words, vm.Heap.LiveWords);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
    }
    /// <summary>Verifies allocate and release resume at instruction boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllocateAndReleaseResumeAtInstructionBoundaries()
    {
        var vm = Machine("LI r0, 730\nLI r1, -1\nLI r2, 42\n" + Allocate + "LI r1, 9\n" + Free + "HALT");
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(5));
        var s = vm.Snapshot();
        Assert.AreEqual(5, s.ProgramCounter);
        Assert.AreEqual(730, vm.Heap.LiveWords);
        Assert.AreEqual(2, s.HeapPages);
        Assert.AreEqual(0, s.HeapFrames);
        Assert.AreEqual(728, s.FreeFrames);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(s.Registers[1]));
        Assert.AreEqual(3646L, TernaryVmInteger.ToInt64(s.Registers[5]));
        var handle = ExpandedVmHandle.Unpack(s.Registers[0]);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 729)));
        vm.Heap.Write(handle, 729, s.Registers[2]);
        Assert.AreEqual(727, vm.Snapshot().FreeFrames);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(4));
        var end = vm.Snapshot();
        Assert.AreEqual(9L, end.MachineSteps);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, end.HeapPages);
        Assert.AreEqual(728, end.FreeFrames);
        Assert.AreEqual(s.Registers[0], end.Registers[0]);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(end.Registers[1]));
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(end.Registers[2]));
        Assert.AreEqual(3647L, TernaryVmInteger.ToInt64(end.Registers[5]));
    }
    /// <summary>Verifies nonpositive sizes trap before allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NonpositiveSizesTrapBeforeAllocation()
    {
        foreach (int count in new[] { 0, -1 })
            Fault(Machine($"LI r0, {count}\nLI r1, 7\n" + Allocate), 3, TernaryVmTrap.InvalidAllocationSize);
    }
    /// <summary>Verifies large count cannot wrap to one word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LargeCountCannotWrapToOneWord()
    {
        Fault(Machine("LI r0, 4294967297\n" + Allocate), 2, TernaryVmTrap.MemoryLimitExceeded);
    }
    /// <summary>Verifies full logical heap preserves first allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullLogicalHeapPreservesFirstAllocation()
    {
        var vm = Machine("LI r0, 729\n" + Allocate + "LI r0, 1\nSYS 13", 3 * 729);
        Fault(vm, 4, TernaryVmTrap.MemoryLimitExceeded);
        Assert.AreEqual(729, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Snapshot().HeapFrames);
    }
    /// <summary>Verifies null malformed and unknown handles trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NullMalformedAndUnknownHandlesTrap()
    {
        foreach (int packed in new[] { 0, 1, -1, 531441 })
            Fault(Machine($"LI r0, {packed}\n" + Free), 2, TernaryVmTrap.MemoryBounds);
    }
    /// <summary>Verifies double free traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DoubleFreeTraps()
    {
        var vm = Machine("LI r0, 1\n" + Allocate + Free + "SYS 13");
        Fault(vm, 5, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(0, vm.Heap.LiveCount);
    }
    /// <summary>Verifies stale stack copy cannot release replacement behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleStackCopyCannotReleaseReplacement()
    {
        var vm = Machine("ADJSP -1\nLI r0, 1\n" + Allocate + "STSP r0, 0\n" + Free +
            "LI r0, 1\n" + Allocate + "LDSP r0, 0\n" + Free);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(4));
        var old = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(6));
        var current = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        Assert.AreEqual(old.Identifier, current.Identifier);
        Assert.AreNotEqual(old.Generation, current.Generation);
        vm.Heap.Write(current, 0, TernaryVmInteger.FromInt64(42));
        Fault(vm, 2, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Heap.Read(current, 0)));
    }
    /// <summary>Verifies unsupported services and selectors never enter legacy monitor behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedServicesAndSelectorsNeverEnterLegacyMonitor()
    {
        Fault(Machine("LI r5, 3646\nSYS 2"), 1, TernaryVmTrap.InvalidSystemCall);
        foreach (long selector in new long[] { 2188, 3645, 3650, 4294970942 })
            Fault(Machine($"LI r5, {selector}\nSYS 13"), 1, TernaryVmTrap.InvalidSystemCall);
    }
}
