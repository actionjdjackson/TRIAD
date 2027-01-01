using Triad.TernaryVm;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm array allocation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmArrayAllocationTests
{
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmMachine Machine(string body, string result = "ti<27>") =>
        new(TernaryVmBackend.Compile(TirParser.ParseAndValidate($"func @f() -> {result} {{ entry: {body} }}"), expandedV5: true).Image);
    /// <summary>Verifies header and sparse payload use protected heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void HeaderAndSparsePayloadUseProtectedHeap()
    {
        foreach (var (element, tag) in new[] { ("ti<1>", 1), ("ti<27>", 27), ("trit", 28), ("bool", 29) })
        foreach (int count in new[] { 0, 1, 729, 1000000 })
        {
            var vm = Machine($"%n: ti<40> = const {count} %a: buf<{element}> = mem.alloc %n %l: ti<40> = mem.len %a %r: ti<27> = tconvert.checked %l ret %r");
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1000));
            Assert.AreEqual((long)count, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(1, vm.Heap.LiveCount);
            Assert.AreEqual(count + 3, vm.Heap.LiveWords);
            Assert.AreEqual(1, vm.Snapshot().HeapFrames);
            // The last HLOAD leaves the live allocation handle in its stack home;
            // inspect the first allocation's documented identifier/generation.
            var handle = new ExpandedVmHandle(0, 1);
            Assert.AreEqual((long)count, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 0)));
            Assert.AreEqual((long)count, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 1)));
            Assert.AreEqual((long)tag, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 2)));
            if (count > 0) Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, count + 2)));
            Assert.AreEqual(1, vm.Snapshot().HeapFrames);
        }
    }
    /// <summary>Verifies invalid counts and narrow length trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidCountsAndNarrowLengthTrap()
    {
        foreach (var (count, trap) in new[] { (-1L, TernaryVmTrap.InvalidAllocationSize), (387420489L, TernaryVmTrap.MemoryLimitExceeded), (3812798742493L, TernaryVmTrap.MemoryLimitExceeded) })
        {
            var vm = Machine($"%n: ti<40> = const {count} %a: buf<trit> = mem.alloc %n %r: ti<27> = mem.len %a ret %r");
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(trap, vm.Snapshot().Trap);
            Assert.AreEqual(0, vm.Heap.LiveCount);
        }
        var narrow = Machine("%n: ti<12> = const 5 %a: buf<trit> = mem.alloc %n %r: ti<2> = mem.len %a ret %r", "ti<2>");
        Assert.AreEqual(TernaryVmStopReason.Trapped, narrow.Run(1000));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, narrow.Snapshot().Trap);
    }
    /// <summary>Verifies wide arithmetic and deferred operations remain rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WideArithmeticAndDeferredOperationsRemainRejected()
    {
        foreach (string body in new[] {
            "%n: ti<40> = const 3812798742494 %r: ti<27> = const 0 ret %r",
            "%n: ti<40> = const 1 %x: ti<40> = tadd.checked %n,%n %r: ti<27> = const 0 ret %r",
            "%n: ti<27> = const 1 %a: buf<ti<27>> = mem.alloc %n %b: buf<ti<27>> = mem.concat %a, %a %r: ti<27> = const 0 ret %r" })
            Assert.ThrowsExactly<NotSupportedException>(() => Machine(body));
    }
}
