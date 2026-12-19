using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmReserveAcceptanceTests
{
    private const string Setup = "%z: ti<27> = const 0 %one: ti<27> = const 1 " +
        "%two: ti<27> = const 2 %big: ti<27> = const 730 %v: ti<27> = const -42 ";

    private static ValidatedProgram Parse(string body) =>
        TirParser.ParseAndValidate($"func @f() -> ti<27> {{ entry: {Setup}{body} }}");

    private static ExpandedVmMachine Machine(ValidatedProgram p, bool reclaim) =>
        new(TernaryVmBackend.Compile(p, expandedV5: true, expandedStaticReclamation: reclaim).Image);

    private static long Read(ExpandedVmMachine vm, int offset) =>
        TernaryVmInteger.ToInt64(vm.Heap.Read(new ExpandedVmHandle(0, 1), offset));

    private static ExpandedVmMachine Check(ValidatedProgram p, long expected, bool reclaim)
    {
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(p).Number);
        var vm = Machine(p, reclaim);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
        Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
        return vm;
    }

    [TestMethod]
    public void EmptyStartRepeatedGrowthAndPopCompose()
    {
        var p = Parse("%a: buf<ti<27>> = mem.alloc %z mem.reserve %a,%z " +
            "mem.reserve %a,%one mem.push.inplace %a,%v %old: ti<27> = mem.pop %a " +
            "mem.reserve %a,%two mem.reserve %a,%big mem.reserve %a,%one " +
            "mem.push.inplace %a,%old %r: ti<27> = mem.load %a,%z ret %r");
        var vm = Check(p, -42, false);
        Assert.AreEqual(1L, Read(vm, 0));
        Assert.AreEqual(730L, Read(vm, 1));
        Assert.AreEqual(0L, Read(vm, 4));
        Assert.AreEqual(733, vm.Heap.LiveWords);
        Assert.AreEqual(0, Check(p, -42, true).Heap.LiveCount);
    }

    [TestMethod]
    public void GrowthAfterPopDoesNotCopyDirtySpareCells()
    {
        var p = Parse("%a: buf<ti<27>> = mem.alloc %two mem.store %a,%one,%v " +
            "%old: ti<27> = mem.pop %a mem.reserve %a,%big ret %old");
        var vm = Check(p, -42, false);
        Assert.AreEqual(1L, Read(vm, 0));
        Assert.AreEqual(730L, Read(vm, 1));
        Assert.AreEqual(0L, Read(vm, 4));
        Assert.AreEqual(0L, Read(vm, 732));
        Assert.AreEqual(0, Check(p, -42, true).Heap.LiveCount);
    }

    [TestMethod]
    public void CyclicAliasesObserveRepeatedReserve()
    {
        var p = Parse("%a: buf<ti<27>> = mem.alloc %one mem.store %a,%z,%v " +
            "br loop(%a,%a,%two) loop(%x: buf<ti<27>>,%y: buf<ti<27>>,%left: ti<27>): " +
            "%c: trit = tcmp3 %left,%z switch3 %c,done,done,body " +
            "body: mem.reserve %x,%big %next: ti<27> = tsub.checked %left,%one " +
            "br loop(%y,%x,%next) done: %cap: ti<27> = mem.capacity %y " +
            "%value: ti<27> = mem.load %x,%z %r: ti<27> = tadd.checked %cap,%value ret %r");
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = Check(p, 688, reclaim);
            Assert.AreEqual(1, vm.Heap.LiveCount);
            Assert.AreEqual(733, vm.Heap.LiveWords);
        }
    }

    [TestMethod]
    public void ReservedCapacityDoesNotExtendIndexBounds()
    {
        foreach (string op in new[] { "%r: ti<27> = mem.load %a,%one", "mem.store %a,%one,%v" })
        {
            var p = Parse("%a: buf<ti<27>> = mem.alloc %one mem.reserve %a,%big " + op + " ret %z");
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = Machine(p, reclaim);
                Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
                Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
                Assert.AreEqual(1L, Read(vm, 0));
                Assert.AreEqual(730L, Read(vm, 1));
            }
        }
    }

    [TestMethod]
    public void FixedNoOpsAndReplacementBudgetRefund()
    {
        var fixedArray = Parse("%a: buf<ti<27>> = mem.alloc.fixed %one,%two " +
            "mem.reserve %a,%z mem.reserve %a,%two %r: ti<27> = mem.capacity %a ret %r");
        foreach (bool reclaim in new[] { false, true }) Check(fixedArray, 2, reclaim);
        var growth = Parse("%a: buf<ti<27>> = mem.alloc %one mem.reserve %a,%two " +
            "mem.reserve %a,%big %r: ti<27> = mem.capacity %a ret %r");
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(growth, maxCells: 731, maxAllocations: 1)).Code);
        Assert.AreEqual(new BigInteger(730), new TirInterpreter().Run(growth, maxCells: 732, maxAllocations: 1).Number);
    }

    [TestMethod]
    public void OversizedReservePreservesOriginalAndDoesNotReclaimOnFault()
    {
        var p = Parse("%huge: ti<40> = const 4294967297 %a: buf<ti<27>> = mem.alloc %one " +
            "mem.store %a,%z,%v mem.reserve %a,%huge ret %z");
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = Machine(p, reclaim);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
            Assert.AreEqual(4, vm.Heap.LiveWords);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(1L, Read(vm, 1));
            Assert.AreEqual(-42L, Read(vm, 3));
        }
    }

    [TestMethod]
    public void UnsupportedWidthInUntakenBranchIsRejectedBeforeEmission()
    {
        var p = Parse("%a: buf<ti<27>> = mem.alloc %one %c: trit = const 0 " +
            "switch3 %c,wide,done,wide wide: %n: ti<40> = const 3812798742494 " +
            "mem.reserve %a,%n ret %z done: ret %z");
        Assert.AreEqual(BigInteger.Zero, new TirInterpreter().Run(p).Number);
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, expandedV5: true));
    }

}
