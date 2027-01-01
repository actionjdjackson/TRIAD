using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm compact buffer behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmCompactBufferTests
{
    private const string Init = "ADJSP -16\nLI r0, 4080\nLI r5, 2202\nSYS 13\n";
    /// <summary>Verifies call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Call(int selector) => $"LI r5, {selector}\nSYS 13\n";
    /// <summary>Verifies allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Allocate(int length = 1) => $"LI r0, {length}\nLI r2, 112\n" + Call(1459);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="limit">The limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmMachine Machine(string body, long limit = CompactHeapReference.MaximumGeneration) =>
        new(new TernaryVmAssembler().Assemble(body + "HALT\n"), compactGenerationLimit: limit);
    /// <summary>Verifies all scalar types and copies match earlier mode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllScalarTypesAndCopiesMatchEarlierMode()
    {
        foreach (string type in new[] { "bool", "trit", "ti<1>", "ti<12>", "ti<27>", "tf<21,6>" })
        {
            string[] constants = type == "tf<21,6>" ? ["fconst 1, 3, evenrank", "fconst nan", "fconst pinf", "fconst ninf"] : ["const 1"];
            foreach (string constant in constants)
            {
                var program = TirParser.ParseAndValidate($$"""
                    func @f() -> ti<12> {
                    entry:
                        %n: ti<12> = const 3
                        %i: ti<12> = const 1
                        %nzero: ti<12> = const 0
                        %a: buf<{{type}}> = mem.alloc %n
                        print %a
                        %v: {{type}} = {{constant}}
                        mem.store %a, %i, %v
                        %b: buf<{{type}}> = mem.copy %a
                        %before: {{type}} = mem.load %b, %i
                        print %before
                        %z: {{type}} = mem.load %a, %nzero
                        mem.store %b, %i, %z
                        print %a
                        print %b
                        %r: ti<12> = mem.len %b
                        ret %r
                    }
                    """);
                using var expected = new StringWriter();
                var value = new TirInterpreter().Run(program, output: expected);
                var previous = TernaryVmBackend.Compile(program, compactText: true);
                var direct = TernaryVmBackend.Compile(program, compactBuffer: true);
                Assert.AreEqual(previous.StackWords, direct.StackWords);
                Assert.IsLessThan(previous.Image.Words.Count, direct.Image.Words.Count);
                long? steps = null;
                foreach (var artifact in new[] { previous, direct })
                {
                    using var output = new StringWriter();
                    var vm = new TernaryVmMachine(artifact.Image, output: output);
                    var run = vm.Run(100_000);
                    Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
                    Assert.AreEqual(expected.ToString(), output.ToString());
                    long result = 0;
                    for (int i = run.Result.Width - 1; i >= 0; i--) result = result * 3 + run.Result.GetDigit(i);
                    Assert.AreEqual((long)value.Number, result);
                    Assert.AreEqual(4096, run.Snapshot.StackPointer);
                    var heap = vm.ManagedHeapDiagnostics!.Value;
                    Assert.AreEqual(2L, heap.Allocations);
                    Assert.AreEqual(2L, heap.Reclamations);
                    Assert.AreEqual(0, heap.LiveWords);
                    if (steps is long oldSteps) Assert.IsLessThan(oldSteps, run.Snapshot.MachineSteps);
                    steps = run.Snapshot.MachineSteps;
                }
            }
        }
    }
    /// <summary>Verifies stale and null handles cannot access buffers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleAndNullHandlesCannotAccessBuffers()
    {
        foreach (int selector in new[] { 1460, 1461, 1462, 1463, 1464 })
        {
            var vm = Machine(Init + Allocate() + "MOV r6, r0\n" + Call(2198) + Allocate() +
                "MOV r0, r6\nLI r2, 112\nLI r4, 0\n" + Call(selector));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Run(1000).Snapshot.Trap);
            Assert.AreEqual(2L, vm.ManagedHeapDiagnostics!.Value.Allocations);
            var invalid = Machine(Init + "LI r0, 0\nLI r2, 112\n" + Call(selector));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, invalid.Run(1000).Snapshot.Trap);
        }
    }
    /// <summary>Verifies failed store preserves payload and rejects wrong tag behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedStorePreservesPayloadAndRejectsWrongTag()
    {
        foreach (long index in new long[] { -3812798742493L, -1, 1, 3812798742493L })
        {
            var vm = Machine(Init + Allocate() + "MOV r6, r0\nLI r4, 0\nLI r1, 7\n" + Call(1463) +
                $"MOV r0, r6\nLI r4, {index}\nLI r1, 9\n" + Call(1463));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Run(1000).Snapshot.Trap);
            var block = vm.ManagedHeapBlocks.Single(b => b.State == HeapBlockState.Managed);
            var cell = vm.Snapshot(true).Memory[block.Address + 2];
            Assert.AreEqual(Triad.TernaryAlu.TritNumber.Parse(new string('0', 24) + "+-+"), cell);
        }
        var mismatch = Machine(Init + Allocate() + "LI r2, 113\n" + Call(1460));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, mismatch.Run(1000).Snapshot.Trap);
        Assert.AreEqual(1L, mismatch.ManagedHeapDiagnostics!.Value.Allocations);
    }
    /// <summary>Verifies invalid sizes and generation exhaustion do not allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidSizesAndGenerationExhaustionDoNotAllocate()
    {
        var negative = Machine(Init + Allocate(-1));
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, negative.Run(1000).Snapshot.Trap);
        Assert.AreEqual(0L, negative.ManagedHeapDiagnostics!.Value.Allocations);
        var oversized = Machine(Init + Allocate(4095));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, oversized.Run(1000).Snapshot.Trap);
        Assert.AreEqual(0L, oversized.ManagedHeapDiagnostics!.Value.Allocations);
        var exhausted = Machine(Init + Allocate() + Call(1460), 1);
        Assert.AreEqual(TernaryVmTrap.HeapGenerationExhausted, exhausted.Run(1000).Snapshot.Trap);
        Assert.AreEqual(1L, exhausted.ManagedHeapDiagnostics!.Value.Allocations);
        Assert.AreEqual(3, exhausted.ManagedHeapDiagnostics!.Value.LiveWords);
    }
    /// <summary>Verifies empty buffers and length overflow preserve semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyBuffersAndLengthOverflowPreserveSemantics()
    {
        foreach (int count in new[] { 0, 3 })
        {
            var p = TirParser.ParseAndValidate($$"""
                func @f() -> ti<1> {
                entry:
                    %n: ti<12> = const {{count}}
                    %a: buf<ti<12>> = mem.alloc %n
                    %r: ti<1> = mem.len %a
                    ret %r
                }
                """);
            var artifact = TernaryVmBackend.Compile(p, compactBuffer: true);
            var vm = new TernaryVmMachine(artifact.Image);
            var run = vm.Run(10000);
            Assert.AreEqual(count == 0 ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, run.StopReason);
            if (count == 0) Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
            else Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, run.Snapshot.Trap);
        }
    }
    /// <summary>Verifies descriptor cannot extend beyond its allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DescriptorCannotExtendBeyondItsAllocation()
    {
        var vm = Machine(Init + Allocate() + "MOV r6, r0\n" + Call(2201) +
            "LI r1, 2\nST r1, r0, 0\nMOV r0, r6\nLI r2, 112\n" + Call(1460));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Run(1000).Snapshot.Trap);
        Assert.AreEqual(1L, vm.ManagedHeapDiagnostics!.Value.Allocations);
    }
}
