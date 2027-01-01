using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm heap access behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmHeapAccessTests
{
    private const string Allocate = "LI r5, 3646\nSYS 13\n";
    private const string Free = "LI r5, 3647\nSYS 13\n";
    private const string Load = "LI r5, 3648\nSYS 13\n";
    private const string Store = "LI r5, 3649\nSYS 13\n";
    private const string One = "LI r0, 1\n" + Allocate;
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(string code) =>
        new(new TernaryVmImage(new TernaryVmAssembler().Assemble(code).Words, version: 5));
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
    /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Read(ExpandedVmSnapshot s, int register) =>
        TernaryVmInteger.ToInt64(s.Registers[register]);
    /// <summary>Verifies fault behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Fault(ExpandedVmMachine vm, TernaryVmTrap expected)
    {
        // Each fault fixture ends with the offending SYS and has no branches.
        int remaining = vm.Layout.ImageEnd - 1 - vm.ProgramCounter;
        if (remaining > 0)
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(remaining));
        var before = vm.Snapshot();
        vm.Step();
        vm.Step();
        var after = vm.Snapshot();
        Assert.AreEqual(TernaryVmState.Trapped, after.State);
        Assert.AreEqual(expected, after.Trap);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.HeapPages, after.HeapPages);
        Assert.AreEqual(before.HeapFrames, after.HeapFrames);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
    }
    /// <summary>Verifies guest round trip across page boundary and release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestRoundTripAcrossPageBoundaryAndRelease()
    {
        var vm = Machine("LI r0, 730\n" + Allocate + "LI r2, 729\nLI r3, -42\nLI r1, 8\n" +
            Store + "LI r3, 0\nLI r1, 9\n" + Load + Free + "HALT");
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(3));
        var handle = vm.Snapshot().Registers[0];
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(5));
        var stored = vm.Snapshot();
        Assert.AreEqual(2, stored.HeapPages);
        Assert.AreEqual(1, stored.HeapFrames);
        Assert.AreEqual(0L, Read(stored, 1));
        Assert.AreEqual(-42L, Read(stored, 3));
        Assert.AreEqual(3649L, Read(stored, 5));
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(4));
        var loaded = vm.Snapshot();
        Assert.AreEqual(handle, loaded.Registers[0]);
        Assert.AreEqual(0L, Read(loaded, 1));
        Assert.AreEqual(729L, Read(loaded, 2));
        Assert.AreEqual(-42L, Read(loaded, 3));
        Assert.AreEqual(3648L, Read(loaded, 5));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(3));
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(728, vm.Snapshot().FreeFrames);
    }
    /// <summary>Verifies demand zero read is sparse and zero store materializes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DemandZeroReadIsSparseAndZeroStoreMaterializes()
    {
        var vm = Machine(One + "LI r3, 99\n" + Load + Store + "HALT");
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(6));
        var s = vm.Snapshot();
        Assert.AreEqual(0L, Read(s, 3));
        Assert.AreEqual(0, s.HeapFrames);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(3));
        Assert.AreEqual(1, vm.Snapshot().HeapFrames);
    }
    /// <summary>Verifies full width payload survives both services behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullWidthPayloadSurvivesBothServices()
    {
        long max = TernaryVmInteger.MaximumForWidth(27);
        foreach (long value in new[] { -max, max })
        {
            // Load a literal from the image to bypass the 22-trit LI field.
            var code = new TernaryVmAssembler().Assemble(One + "LD r3, r4, 10\n" +
                Store + "LI r3, 0\n" + Load + "HALT");
            var literal = TernaryVmInteger.FromInt64(value);
            var vm = new ExpandedVmMachine(new TernaryVmImage([.. code.Words, literal], version: 5));
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10));
            Assert.AreEqual(literal, vm.Snapshot().Registers[3]);
        }
    }
    /// <summary>Verifies signed offsets cannot wrap or reach adjacent allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SignedOffsetsCannotWrapOrReachAdjacentAllocation()
    {
        foreach (string call in new[] { Load, Store })
        foreach (long offset in new long[] { -1, 1, 4294967296, -4294967296 })
        {
            var vm = Machine(One + $"LI r2, {offset}\nLI r3, 77\nLI r1, 8\n" + call);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(3));
            var first = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
            Assert.IsTrue(vm.Heap.TryAllocate(1, out var next));
            vm.Heap.Write(next, 0, TernaryVmInteger.FromInt64(42));
            Fault(vm, TernaryVmTrap.IndexOutOfBounds);
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(first, 0)));
            Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Heap.Read(next, 0)));
        }
    }
    /// <summary>Verifies invalid handle precedes invalid offset behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidHandlePrecedesInvalidOffset()
    {
        foreach (string call in new[] { Load, Store })
        foreach (int packed in new[] { 0, 1, -1, 531441 })
            Fault(Machine($"LI r0, {packed}\nLI r2, -1\n" + call), TernaryVmTrap.MemoryBounds);
    }
    /// <summary>Verifies stale handle cannot access replacement behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleHandleCannotAccessReplacement()
    {
        foreach (string call in new[] { Load, Store })
        {
            var vm = Machine("ADJSP -1\n" + One + "STSP r0, 0\n" + Free + One +
                "LI r3, 17\n" + Store + "LDSP r0, 0\nLI r3, 99\n" + call);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(13));
            var replacement = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
            Fault(vm, TernaryVmTrap.MemoryBounds);
            Assert.AreEqual(17L, TernaryVmInteger.ToInt64(vm.Heap.Read(replacement, 0)));
        }
    }
    /// <summary>Verifies exhaustion allows resident store and sparse read but blocks first write behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExhaustionAllowsResidentStoreAndSparseReadButBlocksFirstWrite()
    {
        // Reserve two complete pages so the filler cannot share the pending page.
        var vm = Machine("LI r0, 1458\n" + Allocate + Store + "LI r3, 42\n" + Store +
            "LI r2, 729\n" + Load + Store);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(5));
        var block = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        Assert.IsTrue(vm.Heap.TryAllocate(727 * 729, out var filler));
        for (int i = 0; i < 727; i++)
            vm.Heap.Write(filler, i * 729, TernaryVmInteger.FromInt64(1));
        Assert.AreEqual(0, vm.Snapshot().FreeFrames);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(6));
        Assert.AreEqual(0L, Read(vm.Snapshot(), 3));
        Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Heap.Read(block, 0)));
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(block, 729)));
    }
}
