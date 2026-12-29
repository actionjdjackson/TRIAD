using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmArrayCapacityTests
{
    private static ValidatedProgram Parse(string body) =>
        TirParser.ParseAndValidate($"func @f() -> ti<27> {{ entry: {body} }}");

    private static ExpandedVmMachine Machine(ValidatedProgram p, bool reclaim = false) =>
        new(TernaryVmBackend.Compile(p, expandedV5: true, expandedStaticReclamation: reclaim).Image);

    private static ExpandedVmMachine Check(ValidatedProgram p, long expected, bool reclaim = false)
    {
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(p).Number);
        var vm = Machine(p, reclaim);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
        Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
        return vm;
    }

    private static long Read(ExpandedVmMachine vm, int id, int offset) =>
        TernaryVmInteger.ToInt64(vm.Heap.Read(new ExpandedVmHandle(id, 1), offset));

    [TestMethod]
    public void LengthCapacityAndSignedTagsAreIndependent()
    {
        foreach (var (element, tag) in new[] { ("ti<12>", 12), ("trit", 28), ("bool", 29) })
        foreach (var policy in new[] { "fixed", "capacity" })
        foreach (var (length, capacity) in new[] { (0, 0), (0, 15), (5, 15), (3, 50), (3, 3) })
        {
            var p = Parse($"%n: ti<27> = const {length} %c: ti<12> = const {capacity} " +
                $"%a: buf<{element}> = mem.alloc.{policy} %n,%c " +
                "%l: ti<27> = mem.len %a %w: ti<40> = mem.capacity %a " +
                "%k: ti<27> = tconvert.checked %w %r: ti<27> = tadd.checked %l,%k ret %r");
            var vm = Check(p, length + capacity);
            Assert.AreEqual(capacity + 3, vm.Heap.LiveWords);
            Assert.AreEqual((long)length, Read(vm, 0, 0));
            Assert.AreEqual((long)capacity, Read(vm, 0, 1));
            Assert.AreEqual((long)(policy == "fixed" ? -tag : tag), Read(vm, 0, 2));
        }
    }

    [TestMethod]
    public void CopyPreservesFixedPolicyAndReservedSpaceWithoutSharingWrites()
    {
        var p = Parse("%n: ti<27> = const 5 %c: ti<27> = const 15 %i: ti<27> = const 4 " +
            "%a: buf<ti<27>> = mem.alloc.fixed %n,%c mem.store %a,%i,%n " +
            "%b: buf<ti<27>> = mem.copy %a mem.store %a,%i,%c " +
            "%v: ti<27> = mem.load %b,%i %k: ti<27> = mem.capacity %b " +
            "%r: ti<27> = tadd.checked %v,%k ret %r");
        var vm = Check(p, 20);
        Assert.AreEqual(36, vm.Heap.LiveWords);
        Assert.AreEqual(15L, Read(vm, 0, 7));
        Assert.AreEqual(5L, Read(vm, 1, 7));
        Assert.AreEqual(-27L, Read(vm, 1, 2));
        Assert.AreEqual(5L, Read(vm, 1, 0));
        Assert.AreEqual(0, Check(p, 20, true).Heap.LiveCount);
    }

    [TestMethod]
    public void SpareSlotsRejectBothLoadsAndStores()
    {
        foreach (string policy in new[] { "fixed", "capacity" })
        foreach (string op in new[] { "%x: ti<27> = mem.load %a,%n", "mem.store %a,%n,%c" })
        {
            var p = Parse("%n: ti<27> = const 3 %c: ti<27> = const 50 " +
                $"%a: buf<ti<27>> = mem.alloc.{policy} %n,%c {op} ret %n");
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            var vm = Machine(p);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            Assert.AreEqual(0L, Read(vm, 0, 6));
            Assert.AreEqual(3L, Read(vm, 0, 0));
        }
    }

    [TestMethod]
    public void InvalidSizesFailBeforeAllocation()
    {
        foreach (var (n, c) in new[] { (-1, 3), (0, -1), (4, 3), (1, 387420487) })
        {
            var p = Parse($"%n: ti<27> = const {n} %c: ti<40> = const {c} " +
                "%a: buf<trit> = mem.alloc.fixed %n,%c ret %n");
            var trap = c > ExpandedVmMemoryProfile.LogicalWords - 3
                ? TernaryVmTrap.MemoryLimitExceeded : TernaryVmTrap.InvalidAllocationSize;
            Assert.AreEqual(trap.ToString(), Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            var vm = Machine(p);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(trap, vm.Trap);
            Assert.AreEqual(0, vm.Heap.LiveCount);
        }
    }

    [TestMethod]
    public void ReservedPagesRemainSparseAndCopiesChargeFullCapacity()
    {
        var p = Parse("%n: ti<27> = const 0 %c: ti<27> = const 10000 " +
            "%a: buf<bool> = mem.alloc.capacity %n,%c %b: buf<bool> = mem.copy %a " +
            "%r: ti<27> = mem.capacity %b ret %r");
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p, maxCells: 19999)).Code);
        var vm = Check(p, 10000);
        Assert.AreEqual(20006, vm.Heap.LiveWords);
        Assert.AreEqual(2, vm.Heap.ResidentPages);
        Assert.AreEqual(0L, Read(vm, 1, 10002));
        Assert.AreEqual(2, vm.Heap.ResidentPages);
        Assert.AreEqual(0, Check(p, 10000, true).Heap.MappedPages);
    }

    [TestMethod]
    public void CapacityChecksResultWidthAndLegacyTargetsRejectExtensions()
    {
        var p = Parse("%n: ti<27> = const 5 %a: buf<trit> = mem.alloc %n " +
            "%c: ti<2> = mem.capacity %a ret %n");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        Assert.ThrowsExactly<OverflowException>(() => new TirInterpreter().Run(p));
        var vm = Machine(p);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, vm.Trap);
        var explicitSize = Parse("%n: ti<27> = const 5 %a: buf<trit> = mem.alloc.fixed %n,%n ret %n");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(explicitSize));
    }
}
