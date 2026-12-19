using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmReserveServiceTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const string Allocate = "LI r5, 3646\nSYS 13\n";
    private const string Free = "LI r5, 3647\nSYS 13\n";

    private static string ArraySetup(int capacity = 1, int tag = 27, int length = 1) =>
        $"LI r0, {capacity + 3}\n" + Allocate + "LI r5, 3649\n" +
        $"LI r2, 0\nLI r3, {length}\nSYS 13\nLI r2, 1\nLI r3, {capacity}\nSYS 13\n" +
        $"LI r2, 2\nLI r3, {tag}\nSYS 13\nLI r2, 3\nLI r3, -42\nSYS 13\n";

    private static ExpandedVmMachine Ready(string setup, long minimum, long tag = 27,
        long selector = 3651, string tail = "HALT", int budget = 0,
        int stackLimit = ExpandedVmLayout.DefaultStackLimit, bool profileGrowth = false)
    {
        string prefix = setup + $"LI r1, -9\nLI r2, {minimum}\nLI r3, {tag}\nLI r4, 14\n" +
            $"LI r5, {selector}\nLI r6, 16\nLI r7, 17\nLI r8, 18\n";
        var assembler = new TernaryVmAssembler();
        int steps = assembler.Assemble(prefix, 5).Words.Count;
        var image = assembler.Assemble(prefix + "SYS 13\n" + tail, 5);
        if (budget > 0)
        {
            int words = (ExpandedVmMemoryProfile.FrameCount - budget) * Page;
            var halt = assembler.Assemble("HALT", 5).Words[0];
            image = new TernaryVmImage(image.Words.Concat(
                Enumerable.Repeat(halt, words - image.Words.Count)), image.EntryPoint, 5);
        }
        var vm = new ExpandedVmMachine(image, stackLimit, profileGrowth: profileGrowth);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(steps));
        return vm;
    }

    private static long Read(ExpandedVmMachine vm, int offset)
    {
        var h = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        return TernaryVmInteger.ToInt64(vm.Heap.Read(h, offset));
    }

    private static void Success(ExpandedVmMachine vm)
    {
        var before = vm.Snapshot();
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(1));
        var after = vm.Snapshot();
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.ProgramCounter + 1, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        var expected = before.Registers.ToArray();
        expected[1] = TernaryVmInteger.FromInt64(0);
        CollectionAssert.AreEqual(expected, after.Registers.ToArray());
        Assert.IsNull(after.Trap);
    }

    private static void Fault(ExpandedVmMachine vm, TernaryVmTrap trap)
    {
        var before = vm.Snapshot();
        int count = vm.Heap.LiveCount, words = vm.Heap.LiveWords;
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1));
        vm.Step(); // Terminal faults cannot retry or consume another step.
        var after = vm.Snapshot();
        Assert.AreEqual(trap, after.Trap);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.HeapFrames, after.HeapFrames);
        Assert.AreEqual(before.HeapPages, after.HeapPages);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
        Assert.AreEqual(count, vm.Heap.LiveCount);
        Assert.AreEqual(words, vm.Heap.LiveWords);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
    }

    [TestMethod]
    public void GrowthMetricsDistinguishRelocationNoOpAndFailure()
    {
        var vm = Ready(ArraySetup(), 4, profileGrowth: true);
        Success(vm);
        var metrics = vm.GrowthMetrics!;
        Assert.AreEqual(1L, metrics.Requests);
        Assert.AreEqual(1L, metrics.Relocations);
        Assert.AreEqual(0L, metrics.Failures);
        Assert.AreEqual(0L, metrics.NoOps);
        Assert.AreEqual(1L, metrics.LiveElementsRelocated);
        Assert.AreEqual(2L, metrics.PayloadWordsExamined);
        Assert.AreEqual(1L, metrics.NonzeroPayloadWordsWritten);
        Assert.AreEqual(11, metrics.PeakLogicalHeapWords);
        Assert.AreEqual(7, vm.Heap.LiveWords);
        var noop = Ready(ArraySetup(), 1, profileGrowth: true);
        Success(noop);
        Assert.AreEqual(1L, noop.GrowthMetrics!.NoOps);
        Assert.AreEqual(0L, noop.GrowthMetrics!.Relocations);
        var invalid = Ready("LI r0, 0\n", 4, profileGrowth: true);
        Fault(invalid, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(1L, invalid.GrowthMetrics!.Requests);
        Assert.AreEqual(1L, invalid.GrowthMetrics!.Failures);
        Assert.IsNull(Ready(ArraySetup(), 4).GrowthMetrics);
    }

    [TestMethod]
    public void StackAliasCanUseNewCapacityReadOriginalDataAndFree()
    {
        var vm = Ready(ArraySetup() + "ADJSP -1\nSTSP r0, 0\n", 1500, tail:
            "LI r0, 0\nLDSP r0, 0\nADJSP 1\nLI r2, 1502\nLI r3, 81\nLI r5, 3649\nSYS 13\n" +
            "LI r5, 3648\nLI r3, 0\nSYS 13\nMOV r6, r3\nLI r2, 3\nSYS 13\n" + Free + "HALT");
        Success(vm);
        Assert.AreEqual(1L, Read(vm, 0));
        Assert.AreEqual(1500L, Read(vm, 1));
        Assert.AreEqual(27L, Read(vm, 2));
        Assert.AreEqual(1503, vm.Heap.LiveWords);
        Assert.AreEqual(1, vm.Heap.ResidentPages);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100));
        Assert.AreEqual(81L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[6]));
        Assert.AreEqual(-42L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[3]));
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(ExpandedVmMemoryProfile.FrameCount - 1, vm.Heap.FreeFrames);
    }

    [TestMethod]
    public void FixedCapacityAcceptsNoOpsAndRejectsGrowth()
    {
        foreach (int minimum in new[] { 0, 1, 2 })
        {
            var vm = Ready(ArraySetup(2, -27), minimum);
            Success(vm);
            Assert.AreEqual(5, vm.Heap.LiveWords);
            Assert.AreEqual(2L, Read(vm, 1));
            Assert.AreEqual(-27L, Read(vm, 2));
            Assert.AreEqual(-42L, Read(vm, 3));
        }
        var full = Ready(ArraySetup(2, -27), 3);
        Fault(full, TernaryVmTrap.IndexOutOfBounds);
        Assert.AreEqual(2L, Read(full, 1));
        Assert.AreEqual(-42L, Read(full, 3));
    }

    [TestMethod]
    public void InvalidHandlesPrecedeTagAndSizeChecks()
    {
        foreach (int raw in new[] { 0, 1, -1, 531441 })
            Fault(Ready($"LI r0, {raw}\n", -1, 0), TernaryVmTrap.MemoryBounds);
        var stale = Ready(ArraySetup() + "ADJSP -1\nSTSP r0, 0\n" + Free +
            ArraySetup() + "LDSP r0, 0\n", 4);
        Fault(stale, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(-42L, TernaryVmInteger.ToInt64(stale.Heap.Read(new ExpandedVmHandle(0, 2), 3)));
    }

    [TestMethod]
    public void HeaderValidationAndFullWidthArgumentsCannotBeBypassed()
    {
        Fault(Ready("LI r0, 2\n" + Allocate, 4), TernaryVmTrap.InvalidAllocationSize);
        Fault(Ready(ArraySetup(tag: 0), 0), TernaryVmTrap.BufferTypeMismatch);
        Fault(Ready(ArraySetup(length: 2), 0), TernaryVmTrap.InvalidAllocationSize);
        Fault(Ready(ArraySetup() + "LI r2, 1\nLI r3, 6\nSYS 13\n", 4), TernaryVmTrap.InvalidAllocationSize);
        foreach (long tag in new long[] { 0, -27, 28, 4294967323 })
            Fault(Ready(ArraySetup(), -1, tag), TernaryVmTrap.BufferTypeMismatch);
        Fault(Ready(ArraySetup(), -4294967295), TernaryVmTrap.InvalidAllocationSize);
        Fault(Ready(ArraySetup(), 4294967297), TernaryVmTrap.MemoryLimitExceeded);
    }

    [TestMethod]
    public void LogicalAndPhysicalExhaustionKeepOriginalArray()
    {
        var logical = Ready(ArraySetup(), Page, stackLimit: 3 * Page);
        var physical = Ready(ArraySetup(Page - 3), Page, budget: 1);
        Assert.AreEqual(0, physical.Heap.FreeFrames);
        foreach (var vm in new[] { logical, physical })
        {
            long capacity = Read(vm, 1);
            Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(capacity, Read(vm, 1));
            Assert.AreEqual(27L, Read(vm, 2));
            Assert.AreEqual(-42L, Read(vm, 3));
        }
    }

    [TestMethod]
    public void AdjacentAndTruncatedSelectorsRemainInvalid()
    {
        foreach (long selector in new long[] { 3650, 3652, 4294970947 })
            Fault(Ready(ArraySetup(), 3, selector: selector), TernaryVmTrap.InvalidSystemCall);
    }
}
