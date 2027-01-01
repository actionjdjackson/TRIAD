using System.Text;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm memory isolation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmMemoryIsolationTests
{
    private const int Page = 729;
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
    /// <summary>Verifies register behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Register(ExpandedVmMachine vm, int index) =>
        TernaryVmInteger.ToInt64(vm.Snapshot().Registers[index]);
    /// <summary>Verifies full behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tail">The tail the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // All setup runs as guest instructions. The image itself occupies three frames.
    private static ExpandedVmMachine Full(string tail)
    {
        var code = new StringBuilder("ADJSP -729\nLI r4, 91\nSTSP r4, 0\n");
        code.Append($"LI r0, {724 * Page}\n" + Allocate + "LI r3, 17\nLI r5, 3649\n");
        for (int i = 0; i < 724; i++)
            code.Append($"LI r2, {i * Page}\nSYS 13\n");

        // Separate two-page block. Only its first page is resident.
        code.Append("LI r0, 1458\n" + Allocate + "LI r2, 0\nLI r3, 42\n" + Store);
        int setup = new TernaryVmAssembler().Assemble(code.ToString()).Words.Count;
        var vm = Machine(code.Append(tail).ToString());
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(setup));
        var s = vm.Snapshot();
        Assert.AreEqual(3, s.ImageFrames);
        Assert.AreEqual(1, s.StackFrames);
        Assert.AreEqual(726, s.HeapPages);
        Assert.AreEqual(725, s.HeapFrames);
        Assert.AreEqual(0, s.FreeFrames);
        return vm;
    }
    /// <summary>Verifies fault behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    // Each straight-line failure fixture ends at the faulting instruction.
    private static void Fault(ExpandedVmMachine vm, TernaryVmTrap expected)
    {
        int count = vm.Layout.ImageEnd - vm.ProgramCounter - 1;
        if (count > 0)
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(count));
        var before = vm.Snapshot();
        int live = vm.Heap.LiveCount;
        int words = vm.Heap.LiveWords;
        var instruction = vm.InspectImageWord(before.ProgramCounter);
        vm.Step();
        var after = vm.Snapshot();
        Assert.AreEqual(TernaryVmState.Trapped, after.State);
        Assert.AreEqual(expected, after.Trap);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.ImageFrames, after.ImageFrames);
        Assert.AreEqual(before.StackPages, after.StackPages);
        Assert.AreEqual(before.StackFrames, after.StackFrames);
        Assert.AreEqual(before.HeapPages, after.HeapPages);
        Assert.AreEqual(before.HeapFrames, after.HeapFrames);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
        Assert.AreEqual(live, vm.Heap.LiveCount);
        Assert.AreEqual(words, vm.Heap.LiveWords);
        Assert.AreEqual(instruction, vm.InspectImageWord(after.ProgramCounter));
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        vm.Step();
        Assert.AreEqual(after.MachineSteps, vm.MachineSteps);
        Assert.AreEqual(expected, vm.Trap);
    }
    /// <summary>Verifies full pool orders selector handle offset and capacity checks behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullPoolOrdersSelectorHandleOffsetAndCapacityChecks()
    {
        foreach (var (setup, trap) in new[]
        {
            ("LI r5, 3650\nLI r0, 0\nLI r2, -1\n", TernaryVmTrap.InvalidSystemCall),
            ("LI r0, 0\nLI r2, -1\n", TernaryVmTrap.MemoryBounds),
            ("LI r2, 1458\n", TernaryVmTrap.IndexOutOfBounds),
            ("LI r2, 729\n", TernaryVmTrap.MemoryLimitExceeded)
        })
        {
            var vm = Full("LI r1, -1\nLI r3, 99\n" + setup + "SYS 13");
            var block = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
            Fault(vm, trap);
            Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Heap.Read(block, 0)));
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(block, Page)));
        }
    }
    /// <summary>Verifies raw store denial precedes frame exhaustion behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawStoreDenialPrecedesFrameExhaustion()
    {
        // Address the nonresident second page of the final block.
        int address = (3 + 724 + 1) * Page;
        var vm = Full($"LI r6, {address}\nST r4, r6, 0");
        var block = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        Fault(vm, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(ExpandedVmAccessFailure.ProtectedHeap, vm.AccessFault?.Reason);
        Assert.AreEqual((long)address, vm.AccessFault?.Address);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(block, Page)));
    }
    /// <summary>Verifies full pool rejects stack store without losing heap data behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullPoolRejectsStackStoreWithoutLosingHeapData()
    {
        var vm = Full("ADJSP -729\nSTSP r4, 0");
        var block = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
        Assert.AreEqual(ExpandedVmAccessFailure.FrameExhaustion, vm.AccessFault?.Reason);
        Assert.AreEqual(2, vm.Snapshot().StackPages);
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Heap.Read(block, 0)));
    }
    /// <summary>Verifies released stack frame does not leak into heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReleasedStackFrameDoesNotLeakIntoHeap()
    {
        var vm = Full("ADJSP 729\nLI r2, 730\n" + Store + "LI r2, 729\n" + Load + "HALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10));
        Assert.AreEqual(0L, Register(vm, 3));
        var s = vm.Snapshot();
        Assert.AreEqual(0, s.StackFrames);
        Assert.AreEqual(726, s.HeapFrames);
        Assert.AreEqual(0, s.FreeFrames);
        var block = ExpandedVmHandle.Unpack(s.Registers[0]);
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Heap.Read(block, 730)));
    }
    /// <summary>Verifies released heap frame does not leak into stack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReleasedHeapFrameDoesNotLeakIntoStack()
    {
        var vm = Full(Free + "ADJSP -729\nSTSP r4, 1\nLDSP r6, 0\nLDSP r7, 729\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10));
        Assert.AreEqual(0L, Register(vm, 6));
        Assert.AreEqual(91L, Register(vm, 7));
        var s = vm.Snapshot();
        Assert.AreEqual(2, s.StackFrames);
        Assert.AreEqual(724, s.HeapFrames);
        Assert.AreEqual(0, s.FreeFrames);
    }

    private const string Neighbors = "ADJSP -2\n" + One + "STSP r0, 0\nLI r3, 41\n" + Store +
        One + "STSP r0, 1\nLI r3, 83\n" + Store;
    /// <summary>Verifies shared page denies access across both allocation boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedPageDeniesAccessAcrossBothAllocationBoundaries()
    {
        foreach (string call in new[] { Load, Store })
        foreach (int slot in new[] { 0, 1 })
        {
            var vm = Machine(Neighbors + $"LDSP r0, {slot}\nLI r2, {1 - 2 * slot}\nLI r3, 99\n" + call);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(4));
            var first = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(7));
            var second = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
            Fault(vm, TernaryVmTrap.IndexOutOfBounds);
            Assert.AreEqual(41L, TernaryVmInteger.ToInt64(vm.Heap.Read(first, 0)));
            Assert.AreEqual(83L, TernaryVmInteger.ToInt64(vm.Heap.Read(second, 0)));
        }
    }
    /// <summary>Verifies guest reuse clears only released word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestReuseClearsOnlyReleasedWord()
    {
        var vm = Machine(Neighbors + "LDSP r0, 0\n" + Free + One + Load +
            "STSP r3, 0\nLDSP r0, 1\n" + Load + "LDSP r6, 0\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(40));
        Assert.AreEqual(0L, Register(vm, 6));
        Assert.AreEqual(83L, Register(vm, 3));
        Assert.AreEqual(1, vm.Snapshot().HeapFrames);
    }
    /// <summary>Verifies equal handle bits resolve only within their own machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EqualHandleBitsResolveOnlyWithinTheirOwnMachine()
    {
        var a = Machine(One + "LI r3, 11\n" + Store + Free + Store);
        var b = Machine(One + "LI r3, 22\n" + Store + "LI r3, 0\n" + Load + "HALT");
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, a.Run(6));
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, b.Run(6));
        Assert.AreEqual(Register(a, 0), Register(b, 0));
        Fault(a, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(728, a.Snapshot().FreeFrames);
        Assert.AreEqual(727, b.Snapshot().FreeFrames);
        Assert.AreEqual(TernaryVmStopReason.Halted, b.Run(4));
        Assert.AreEqual(22L, Register(b, 3));
        Assert.AreEqual(1, b.Heap.LiveCount);
    }
}
