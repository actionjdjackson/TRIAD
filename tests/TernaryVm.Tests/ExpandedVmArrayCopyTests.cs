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
}
