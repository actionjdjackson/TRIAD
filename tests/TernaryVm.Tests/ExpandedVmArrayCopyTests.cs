using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmArrayCopyTests
{
    private static long Read(ExpandedVmMachine vm, int id, int offset) =>
        TernaryVmInteger.ToInt64(vm.Heap.Read(new ExpandedVmHandle(id, 1), offset));

    [TestMethod]
    public void CopiesPreserveHeadersAndIndependentValues()
    {
        foreach (var (type, tag, value) in new[] { ("ti<1>", 1, -1), ("ti<27>", 27, 42), ("trit", 28, -1), ("bool", 29, 1) })
        foreach (int count in new[] { 1, 726, 727, 730 })
        {
            var p = TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: " +
                $"%n: ti<40> = const {count} %i: ti<40> = const {count - 1} %z: {type} = const 0 %v: {type} = const {value} " +
                $"%a: buf<{type}> = mem.alloc %n mem.store %a, %i, %v %b: buf<{type}> = mem.copy %a " +
                $"mem.store %a, %i, %z %r: {type} = mem.load %b, %i ret %r }}");
            var expected = new TirInterpreter().Run(p, 1000);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(30000));
            Assert.AreEqual(expected.Number, new BigInteger(TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0])));
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(2 * (count + 3), vm.Heap.LiveWords);
            for (int id = 0; id < 2; id++)
            {
                Assert.AreEqual((long)count, Read(vm, id, 0));
                Assert.AreEqual((long)count, Read(vm, id, 1));
                Assert.AreEqual((long)tag, Read(vm, id, 2));
                for (int i = 0; i < count - 1; i++) Assert.AreEqual(0L, Read(vm, id, i + 3));
            }
            Assert.AreEqual(0L, Read(vm, 0, count + 2));
            Assert.AreEqual((long)value, Read(vm, 1, count + 2));
        }
    }

    [TestMethod]
    public void EmptyCopiesHaveDistinctAllocations()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %n: ti<27> = const 0 %a: buf<trit> = mem.alloc %n %b: buf<trit> = mem.copy %a %c: buf<trit> = mem.copy %b %r: ti<27> = mem.len %c ret %r }");
        var expected = new TirInterpreter().Run(p, 1000);
        var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1000));
        Assert.AreEqual(expected.Number, new BigInteger(TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0])));
        Assert.AreEqual(3, vm.Heap.LiveCount);
        Assert.AreEqual(9, vm.Heap.LiveWords);
        for (int id = 0; id < 3; id++)
        {
            Assert.AreEqual(0L, Read(vm, id, 0));
            Assert.AreEqual(0L, Read(vm, id, 1));
            Assert.AreEqual(28L, Read(vm, id, 2));
        }
    }
    [TestMethod]
    public void BlockAliasesAndCopiesRemainDistinct()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: " +
            "%n: ti<27> = const 1 %i: ti<27> = const 0 %v: ti<27> = const 42 " +
            "%a: buf<ti<27>> = mem.alloc %n %b: buf<ti<27>> = mem.copy %a " +
            "br aliases(%a,%a,%b) aliases(%x: buf<ti<27>>,%y: buf<ti<27>>,%z: buf<ti<27>>): " +
            "mem.store %x, %i, %v %r: ti<27> = mem.load %y, %i ret %r }");
        var expected = new TirInterpreter().Run(p, 1000);
        var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
        Assert.AreEqual(new BigInteger(42), expected.Number);
        Assert.AreEqual(expected.Number, new BigInteger(TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0])));
        Assert.AreEqual(2, vm.Heap.LiveCount);
        Assert.AreEqual(42L, Read(vm, 0, 3));
        Assert.AreEqual(0L, Read(vm, 1, 3));
    }

    [TestMethod]
    public void LoopSwapsPreserveAllocationIdentity()
    {
        foreach (int visits in new[] { 0, 1, 2, 3, 10, 11 })
        {
            var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: " +
                "%n: ti<27> = const 1 %i: ti<27> = const 0 %v: ti<27> = const 42 " +
                $"%visits: ti<27> = const {visits} %a: buf<ti<27>> = mem.alloc %n %b: buf<ti<27>> = mem.copy %a " +
                "mem.store %a, %i, %v br loop(%a,%b,%visits) " +
                "loop(%x: buf<ti<27>>,%y: buf<ti<27>>,%left: ti<27>): " +
                "%c: trit = tcmp3 %left,%i switch3 %c,done,done,body " +
                "body: %next: ti<27> = tsub.checked %left,%n br loop(%y,%x,%next) " +
                "done: %r: ti<27> = mem.load %x, %i ret %r }");
            var expected = new TirInterpreter().Run(p, 1000);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
            Assert.AreEqual(new BigInteger(visits % 2 == 0 ? 42 : 0), expected.Number);
            Assert.AreEqual(expected.Number, new BigInteger(TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0])));
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(42L, Read(vm, 0, 3));
            Assert.AreEqual(0L, Read(vm, 1, 3));
        }
    }
}
