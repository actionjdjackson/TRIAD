using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmUnifiedHeapTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly TritNumber Zero = TernaryVmInteger.FromInt64(0);
    private static readonly TritNumber One = TernaryVmInteger.FromInt64(1);

    private static ExpandedVmMachine Machine(string code, int limit = ExpandedVmLayout.DefaultStackLimit) =>
        new(new TernaryVmImage(new TernaryVmAssembler().Assemble(code).Words, version: 5), limit);

    private static void Check(ExpandedVmMachine vm, int stackPages, int stackFrames, int heapPages, int heapFrames)
    {
        var s = vm.Snapshot();
        Assert.AreEqual(1, s.ImageFrames);
        Assert.AreEqual(stackPages, s.StackPages);
        Assert.AreEqual(stackFrames, s.StackFrames);
        Assert.AreEqual(heapPages, s.HeapPages);
        Assert.AreEqual(heapFrames, s.HeapFrames);
        Assert.AreEqual(heapPages, vm.Heap.MappedPages);
        Assert.AreEqual(heapFrames, vm.Heap.ResidentPages);
        Assert.AreEqual(729 - 1 - stackFrames - heapFrames, s.FreeFrames);
        Assert.AreEqual(s.FreeFrames, vm.Heap.FreeFrames);
    }

    private static ExpandedVmHandle Fill(ExpandedVmHeap heap, int pages)
    {
        Assert.IsTrue(heap.TryAllocate(pages * Page, out var block));
        for (int i = 0; i < pages; i++) heap.Write(block, i * Page, One);
        return block;
    }

    [TestMethod]
    public void HeapEndsBeforeGuardAndMayBeEmpty()
    {
        var empty = Machine("HALT", 2 * Page);
        Assert.IsFalse(empty.Heap.TryAllocate(1, out _));
        Check(empty, 0, 0, 0, 0);

        var vm = Machine("HALT", 3 * Page);
        Assert.IsTrue(vm.Heap.TryAllocate(Page, out var a));
        Assert.IsFalse(vm.Heap.TryAllocate(1, out _));
        Assert.AreEqual(Zero, vm.Heap.Read(a, Page - 1));
        Check(vm, 0, 0, 1, 0);
        vm.Heap.Release(a);
        Check(vm, 0, 0, 0, 0);
    }

    [TestMethod]
    public void SharedHeapPageSurvivesPartialReleaseAndStackPop()
    {
        var vm = Machine("ADJSP -730\nSTSP r1, 0\nADJSP 730\nHALT");
        var heap = vm.Heap;
        Assert.IsTrue(heap.TryAllocate(1, out var a));
        Assert.IsTrue(heap.TryAllocate(1, out var b));
        heap.Write(a, 0, One);
        heap.Write(b, 0, One);
        vm.Step();
        vm.Step();
        Check(vm, 2, 1, 1, 1);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.Read(a, 1));
        heap.Release(a);
        Assert.IsTrue(heap.TryAllocate(1, out var c));
        Assert.AreEqual(Zero, heap.Read(c, 0));
        vm.Step();
        Check(vm, 0, 0, 1, 1);
        Assert.AreEqual(One, heap.Read(b, 0));
        heap.Release(b);
        heap.Release(c);
        Check(vm, 0, 0, 0, 0);
    }

    [TestMethod]
    public void ExclusiveHeapReleaseAllowsFailedFirstWriteToRetry()
    {
        var vm = Machine("ADJSP -1\nSTSP r1, 0\nHALT");
        vm.Step();
        vm.Step();
        var heap = vm.Heap;
        var block = Fill(heap, 726);
        var last = Fill(heap, 1);
        Assert.IsTrue(heap.TryAllocate(1, out var pending));
        Check(vm, 1, 1, 728, 727);
        Assert.IsFalse(heap.TryWrite(pending, 0, One));
        Assert.AreEqual(Zero, heap.Read(pending, 0));
        Assert.IsTrue(heap.TryWrite(block, 0, Zero));
        Check(vm, 1, 1, 728, 727);
        heap.Release(last);
        Check(vm, 1, 1, 727, 726);
        Assert.IsTrue(heap.TryWrite(pending, 0, One));
        Assert.AreEqual(One, heap.Read(pending, 0));
        Check(vm, 1, 1, 727, 727);
    }

    [TestMethod]
    public void FullHeapPreventsStackMaterialization()
    {
        var vm = Machine("ADJSP -1\nSTSP r1, 0\nHALT");
        var block = Fill(vm.Heap, 728);
        vm.Step();
        Check(vm, 1, 0, 728, 728);
        vm.Step();
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
        Assert.AreEqual(1, vm.ProgramCounter);
        Assert.AreEqual(One, vm.Heap.Read(block, 0));
        Check(vm, 1, 0, 728, 728);
    }

    [TestMethod]
    public void StackPopReturnsFrameToHeap()
    {
        var vm = Machine("ADJSP -1\nSTSP r1, 0\nADJSP 1\nHALT");
        vm.Step();
        vm.Step();
        Fill(vm.Heap, 727);
        Assert.IsTrue(vm.Heap.TryAllocate(1, out var pending));
        Assert.IsFalse(vm.Heap.TryWrite(pending, 0, Zero));
        vm.Step();
        Check(vm, 0, 0, 728, 727);
        Assert.IsTrue(vm.Heap.TryWrite(pending, 0, Zero));
        Check(vm, 0, 0, 728, 728);
    }

    [TestMethod]
    public void RawTransfersCannotAccessResidentHeap()
    {
        foreach (var opcode in new[] { TernaryVmOpcode.Load, TernaryVmOpcode.Store })
        {
            var word = TernaryVmInstructionCodec.Encode(new(opcode, 0, 1, Immediate: Page));
            var vm = new ExpandedVmMachine(new TernaryVmImage([word], version: 5));
            var block = Fill(vm.Heap, 1);
            vm.Step();
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Trap);
            Assert.AreEqual(ExpandedVmAccessFailure.ProtectedHeap, vm.AccessFault?.Reason);
            Assert.AreEqual(Zero, vm.Snapshot().Registers[0]);
            Assert.AreEqual(One, vm.Heap.Read(block, 0));
            Check(vm, 0, 0, 1, 1);
        }
    }
}
