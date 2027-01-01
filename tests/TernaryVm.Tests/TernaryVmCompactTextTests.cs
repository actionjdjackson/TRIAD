using Triad.Language;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm compact text behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmCompactTextTests
{
    private const string Init = "ADJSP -16\nLI r0, 4080\nLI r5, 2202\nSYS 13\n";
    /// <summary>Verifies call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Call(int selector) => $"LI r5, {selector}\nSYS 13\n";
    /// <summary>Verifies format behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Format(int value) => $"LI r0, {value}\nLI r2, 112\n" + Call(739);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="output">The output the scenario value supplied by this test or contract helper.</param>
    /// <param name="limit">The limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmMachine Machine(string body, TextWriter output, long limit = CompactHeapReference.MaximumGeneration) =>
        new(new TernaryVmAssembler().Assemble(body + "HALT\n"), output: output, compactGenerationLimit: limit);
    /// <summary>Verifies direct text reduces code and executed steps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DirectTextReducesCodeAndExecutedSteps()
    {
        var program = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let first: string = "Aπ中😀";
                let second: string = "世界";
                let combined: string = first + second;
                print(combined); print(combined.count);
                print(first <=> second); print(second <=> first);
                print(combined[3]); print(combined.slice(1, 3));
                let n: ti<12> = -42;
                print("{first}: {n}");
                return 7;
            }
            """).Validated;
        var baseline = TernaryVmBackend.Compile(program, compactStaging: true);
        var direct = TernaryVmBackend.Compile(program, compactText: true);
        Assert.AreEqual(baseline.StackWords, direct.StackWords);
        Assert.IsLessThan(baseline.Image.Words.Count, direct.Image.Words.Count);
        using var expected = new StringWriter();
        using var actual = new StringWriter();
        var oldVm = new TernaryVmMachine(baseline.Image, output: expected);
        var newVm = new TernaryVmMachine(direct.Image, output: actual);
        var oldRun = oldVm.Run(100_000);
        var newRun = newVm.Run(100_000);
        Assert.AreEqual(TernaryVmStopReason.Halted, oldRun.StopReason);
        Assert.AreEqual(TernaryVmStopReason.Halted, newRun.StopReason);
        Assert.AreEqual(oldRun.Result, newRun.Result);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.IsLessThan(oldRun.Snapshot.MachineSteps, newRun.Snapshot.MachineSteps);
        var oldHeap = oldVm.ManagedHeapDiagnostics!.Value;
        var newHeap = newVm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(oldHeap.Allocations, newHeap.Allocations);
        Assert.AreEqual(oldHeap.Reclamations, newHeap.Reclamations);
        Assert.AreEqual(newHeap.PinnedWords, newHeap.LiveWords);
    }
    /// <summary>Verifies compact text rejects stale second operand before allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactTextRejectsStaleSecondOperandBeforeAllocation()
    {
        using var output = new StringWriter();
        var vm = Machine(Init + Format(42) + "MOV r6, r0\n" + Call(2198) + Format(43) +
            "MOV r2, r6\n" + Call(737), output);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Run(1000).Snapshot.Trap);
        var heap = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(2L, heap.Allocations);
        Assert.AreEqual(1L, heap.Reclamations);
        Assert.AreEqual(string.Empty, output.ToString());
    }
    /// <summary>Verifies compact text rejects null malformed and legacy mode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactTextRejectsNullMalformedAndLegacyMode()
    {
        using var output = new StringWriter();
        foreach (int word in new[] { 0, 1 })
        {
            var vm = Machine(Init + $"LI r0, {word}\n" + Call(733), output);
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Run(1000).Snapshot.Trap);
            Assert.AreEqual(0L, vm.ManagedHeapDiagnostics!.Value.Allocations);
        }
        var legacy = Machine(Init.Replace("2202", "2194", StringComparison.Ordinal) + Format(42), output);
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, legacy.Run(1000).Snapshot.Trap);
        Assert.AreEqual(string.Empty, output.ToString());
    }
    /// <summary>Verifies compact text allocation exhaustion does not mutate heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactTextAllocationExhaustionDoesNotMutateHeap()
    {
        using var output = new StringWriter();
        var vm = Machine(Init + Format(42) + Call(2198) + Format(43), output, 1);
        Assert.AreEqual(TernaryVmTrap.HeapGenerationExhausted, vm.Run(1000).Snapshot.Trap);
        var heap = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(1L, heap.Allocations);
        Assert.AreEqual(1L, heap.Reclamations);
        Assert.AreEqual(0, heap.LiveWords);
    }
    /// <summary>Verifies compact text exact format returns packed owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactTextExactFormatReturnsPackedOwner()
    {
        using var output = new StringWriter();
        var vm = Machine(Init + "LI r0, -42\nLI r2, 112\n" + Call(740) +
            "MOV r6, r0\n" + Call(733) + "MOV r0, r6\n" + Call(2198), output);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1000).StopReason);
        Assert.AreEqual("-42" + Environment.NewLine, output.ToString());
        Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
    }
}
