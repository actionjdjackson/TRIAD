using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm managed heap behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmManagedHeapTests
{
    private const string Init = "ADJSP -16\nLI r0, 4080\nLI r5, 2194\nSYS 13\n";
    private const string Allocate = "LI r0, 4\nLI r5, 2188\nSYS 13\n";
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="assembly">The assembly the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmMachine Machine(string assembly) => new(new TernaryVmAssembler().Assemble(assembly));
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Number(Triad.TernaryAlu.TritNumber n)
    {
        long value = 0;
        for (int i = n.Width - 1; i >= 0; i--) value = 3 * value + n.GetDigit(i);
        return value;
    }
    /// <summary>Verifies retain release and reuse clear actual ram behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RetainReleaseAndReuseClearActualRam()
    {
        var vm = Machine(Init + Allocate + """
            MOV r6, r0
            MOV r7, r2
            LI r4, 99
            ST r4, r0, 1
            LI r5, 2189
            SYS 13
            LI r5, 2190
            SYS 13
            LD r4, r0, 1
            SYS 13
            LI r0, 4
            LI r5, 2188
            SYS 13
            LD r3, r0, 1
            HALT
            """);
        var result = vm.Run(1000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        var s = vm.Snapshot(true);
        Assert.AreEqual(Number(s.Registers[6]), Number(s.Registers[0]));
        Assert.AreNotEqual(Number(s.Registers[7]), Number(s.Registers[2]));
        Assert.AreEqual(99L, Number(s.Registers[4]));
        Assert.AreEqual(0L, Number(s.Registers[3]));
        Assert.AreEqual(0L, Number(s.Memory[(int)Number(s.Registers[0]) + 1]));
        Assert.AreEqual(1L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.AreEqual(4, vm.ManagedHeapDiagnostics!.Value.LiveWords);
    }
    /// <summary>Verifies stale handle and freed access trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleHandleAndFreedAccessTrap()
    {
        var stale = Machine(Init + Allocate + """
            MOV r7, r2
            LI r5, 2190
            SYS 13
            LI r0, 4
            LI r5, 2188
            SYS 13
            MOV r2, r7
            LI r5, 2190
            SYS 13
            HALT
            """);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, stale.Run(1000).Snapshot.Trap);
        Assert.AreEqual(4, stale.ManagedHeapDiagnostics!.Value.LiveWords);
        var freed = Machine(Init + Allocate + "LI r5, 2190\nSYS 13\nLD r4, r0, 0\nHALT\n");
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, freed.Run(1000).Snapshot.Trap);
        var code = Machine(Init + "LI r0, 0\nST r0, r0, 0\nHALT\n");
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, code.Run(1000).Snapshot.Trap);
    }
    /// <summary>Verifies pinned blocks stack boundary and legacy mode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PinnedBlocksStackBoundaryAndLegacyMode()
    {
        var pinned = Machine(Init + "LI r0, 4\nLI r5, 2191\nSYS 13\nLI r5, 2190\nSYS 13\nLI r5, 2193\nSYS 13\nHALT\n");
        Assert.AreEqual(TernaryVmStopReason.Halted, pinned.Run(100).StopReason);
        Assert.AreEqual(4, pinned.ManagedHeapDiagnostics!.Value.PinnedWords);
        var collision = Machine(Init + "ADJSP -1\nHALT\n");
        Assert.AreEqual(TernaryVmTrap.StackBounds, collision.Run(100).Snapshot.Trap);
        var full = Machine(Init + "LI r0, 4096\nLI r5, 2188\nSYS 13\nHALT\n");
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, full.Run(100).Snapshot.Trap);
        Assert.AreEqual(0, full.ManagedHeapDiagnostics!.Value.LiveWords);
        var legacy = Machine("LI r0, 100\nLI r1, 7\nST r1, r0, 0\nLD r0, r0, 0\nHALT\n");
        Assert.AreEqual(TernaryVmStopReason.Halted, legacy.Run(100).StopReason);
        Assert.IsNull(legacy.ManagedHeapDiagnostics);
        var mixed = Machine("LI r0, 100\nST r0, r0, 0\n" + Init + "HALT\n");
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, mixed.Run(100).Snapshot.Trap);
    }
    /// <summary>Verifies explicit reclamation survives suspension and thousands of iterations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitReclamationSurvivesSuspensionAndThousandsOfIterations()
    {
        var vm = Machine(Init + """
            LI r8, 2000
            loop:
            LI r0, 32
            LI r5, 2188
            SYS 13
            ST r8, r0, 0
            LI r5, 2190
            SYS 13
            ADDI r8, r8, -1
            BRP r8, loop
            LI r5, 2193
            SYS 13
            LI r0, 9
            LI r5, 2192
            SYS 13
            HALT
            """);
        TernaryVmRunResult result;
        int slices = 0;
        do { result = vm.Run(101); }
        while (result.StopReason == TernaryVmStopReason.VmInstructionLimit && ++slices < 1000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(2000L, Number(result.Snapshot.Registers[0]));
        var d = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(2000L, d.Allocations);
        Assert.AreEqual(2000L, d.Reclamations);
        Assert.AreEqual(32, d.PeakLiveWords);
        Assert.AreEqual(0, d.LiveWords);
        Assert.AreEqual(d.CapacityWords, d.LargestFreeBlock);
    }
    /// <summary>Verifies managed compiler text and buffers match reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ManagedCompilerTextAndBuffersMatchReference()
    {
        var program = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let text: string = "ab😀";
                let combined: string = text + "中";
                print(combined); print(combined.slice(1, 2));
                print("count={combined.count}");
                var a: [ti<12>] = [1, 2, 3];
                var b: [ti<12>] = a;
                b[0] = 9;
                print(a); print(b);
                return 0;
            }
            """).Validated;
        using var expected = new StringWriter(); using var actual = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var artifact = TernaryVmBackend.Compile(program, managedMemory: true);
        var vm = new TernaryVmMachine(artifact.Image, output: actual);
        var result = vm.Run(100000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.IsGreaterThan(0, vm.ManagedHeapDiagnostics!.Value.PinnedWords);
        Assert.IsGreaterThan(vm.ManagedHeapDiagnostics!.Value.PinnedWords, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(0L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
    }
}
