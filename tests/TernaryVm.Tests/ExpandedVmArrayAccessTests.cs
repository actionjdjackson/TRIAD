using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmArrayAccessTests
{
    private static ValidatedProgram Program(string body, string type) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: {body} }}");

    [TestMethod]
    public void ScalarCellsAndPageBoundariesMatchInterpreter()
    {
        foreach (var (type, value) in new[] { ("ti<1>", -1), ("ti<27>", 42), ("trit", -1), ("bool", 1) })
        foreach (int index in new[] { 0, 725, 726, 729 })
        foreach (bool write in new[] { false, true })
        {
            var p = Program($"%n: ti<40> = const 730 %i: ti<40> = const {index} %a: buf<{type}> = mem.alloc %n %v: {type} = const {value} " +
                (write ? "mem.store %a, %i, %v " : "") + $"%r: {type} = mem.load %a, %i ret %r", type);
            var expected = new TirInterpreter().Run(p, 1000);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1000));
            Assert.AreEqual(expected.Number, new BigInteger(TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0])));
            Assert.AreEqual(write && index >= 726 ? 2 : 1, vm.Snapshot().HeapFrames);
            var handle = new ExpandedVmHandle(0, 1);
            Assert.AreEqual(730L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 0)));
            Assert.AreEqual(730L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 1)));
            Assert.AreEqual(write ? (long)value : 0L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, index + 3)));
        }
    }

    [TestMethod]
    public void InvalidIndicesTrapWithoutChangingHeaderOrPayload()
    {
        foreach (int count in new[] { 0, 2 })
        foreach (long index in new[] { -3812798742493L, -1L, (long)count, 3812798742493L })
        foreach (bool write in new[] { false, true })
        {
            var p = Program($"%n: ti<40> = const {count} %i: ti<40> = const {index} %a: buf<ti<27>> = mem.alloc %n %v: ti<27> = const 99 " +
                (write ? "mem.store %a, %i, %v ret %v" : "%r: ti<27> = mem.load %a, %i ret %r"), "ti<27>");
            var expected = Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p, 1000));
            Assert.AreEqual("IndexOutOfBounds", expected.Code);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Snapshot().Trap);
            var handle = new ExpandedVmHandle(0, 1);
            Assert.AreEqual((long)count, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 0)));
            Assert.AreEqual((long)count, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 1)));
            Assert.AreEqual(27L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 2)));
            for (int i = 0; i < count; i++) Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, i + 3)));
            Assert.AreEqual(1, vm.Snapshot().HeapFrames);
        }
    }
}
