using Triad.TernaryVm;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm packed allocator integration behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmPackedAllocatorIntegrationTests
{
    private const string Legacy = "ADJSP -16\nLI r0, 4080\nLI r5, 2194\nSYS 13\n";
    /// <summary>Gets or sets the compact value used by the surrounding test scenario.</summary>
        private static string Compact => Legacy.Replace("2194", "2202", StringComparison.Ordinal);
    /// <summary>Verifies call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Call(int selector) => $"LI r5, {selector}\nSYS 13\n";
    /// <summary>Verifies alloc behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <param name="size">The size the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Alloc(int selector, int size = 4) => $"LI r0, {size}\n" + Call(selector);
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmImage Image(string body) => new TernaryVmAssembler().Assemble(body + "\nHALT\n");
    /// <summary>Verifies compare map behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <typeparam name="K">The k value type used by this test or contract helper.</typeparam>
    
    private static void CompareMap<K>(IReadOnlyDictionary<K, long> a, IReadOnlyDictionary<K, long> b) where K : notnull
    {
        Assert.HasCount(a.Count, b);
        foreach (var pair in a)
        {
            Assert.IsTrue(b.TryGetValue(pair.Key, out long value));
            Assert.AreEqual(pair.Value, value);
        }
    }
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
    /// <param name="generationLimit">The generation limit the scenario value supplied by this test or contract helper.</param>
    /// <param name="managed">The managed the scenario value supplied by this test or contract helper.</param>
    
    private static void Compare(TernaryVmImage image, TernaryVmStopReason expected,
        TernaryVmTrap? trap = null, long generationLimit = CompactHeapReference.MaximumGeneration,
        bool managed = true)
    {
        using var outputA = new StringWriter();
        using var outputB = new StringWriter();
        var a = new TernaryVmMachine(image, output: outputA, compactGenerationLimit: generationLimit, enableProfiling: true);
        var b = new TernaryVmMachine(image, output: outputB, compactGenerationLimit: generationLimit, enableProfiling: true, usePackedAllocator: true);
        Assert.IsFalse(a.UsePackedAllocator);
        Assert.IsTrue(b.UsePackedAllocator);
        Assert.IsNull(b.ActiveMetadataWords); // Selection alone does not initialize a heap.
        TernaryVmRunResult x, y;
        int slices = 0;
        do
        {
            x = a.Run(37); y = b.Run(37);
            Assert.AreEqual(x.StopReason, y.StopReason);
            Assert.AreEqual(x.StepsExecuted, y.StepsExecuted);
            Assert.AreEqual(x.AluMetrics, y.AluMetrics);
            Assert.AreEqual(x.FloatMetrics, y.FloatMetrics);
            var sa = a.Snapshot(true); var sb = b.Snapshot(true);
            Assert.AreEqual(sa.State, sb.State);
            Assert.AreEqual(sa.ProgramCounter, sb.ProgramCounter);
            Assert.AreEqual(sa.StackPointer, sb.StackPointer);
            Assert.AreEqual(sa.MachineSteps, sb.MachineSteps);
            Assert.AreEqual(sa.Trap, sb.Trap);
            Assert.AreEqual(sa.ExitCode, sb.ExitCode);
            Assert.AreEqual(sa.ImageVersion, sb.ImageVersion);
            CollectionAssert.AreEqual(sa.Registers.ToArray(), sb.Registers.ToArray());
            CollectionAssert.AreEqual(sa.Memory.ToArray(), sb.Memory.ToArray());
            Assert.AreEqual(outputA.ToString(), outputB.ToString());
            Assert.AreEqual(a.ManagedHeapDiagnostics, b.ManagedHeapDiagnostics);
            CollectionAssert.AreEqual(a.ManagedHeapBlocks.ToArray(), b.ManagedHeapBlocks.ToArray());
            Assert.IsNull(a.ReservedMetadataWords);
            if (b.ManagedHeapDiagnostics is { } heap)
            {
                Assert.AreEqual(16 + 3 * heap.CapacityWords, b.ReservedMetadataWords!.Value);
                Assert.AreEqual(16 + 3 * (heap.LiveBlocks + heap.FreeBlocks), b.ActiveMetadataWords!.Value);
            }
            else Assert.IsNull(b.ReservedMetadataWords);
            var pa = a.Profile!; var pb = b.Profile!;
            Assert.AreEqual(pa.Work, pb.Work);
            Assert.AreEqual(pa.MachineSteps, pb.MachineSteps);
            Assert.AreEqual(pa.FetchFaults, pb.FetchFaults);
            Assert.AreEqual(pa.DecodeFaults, pb.DecodeFaults);
            Assert.AreEqual(pa.BranchTaken, pb.BranchTaken);
            Assert.AreEqual(pa.BranchNotTaken, pb.BranchNotTaken);
            Assert.AreEqual(pa.HandlePacks, pb.HandlePacks);
            Assert.AreEqual(pa.HandleUnpacks, pb.HandleUnpacks);
            CompareMap(pa.Opcodes, pb.Opcodes);
            CompareMap(pa.FieldFunctions, pb.FieldFunctions);
            CompareMap(pa.FloatFunctions, pb.FloatFunctions);
            CompareMap(pa.SystemCalls, pb.SystemCalls);
            CompareMap(pa.ExtendedSelectors, pb.ExtendedSelectors);
            Assert.IsLessThanOrEqualTo(3000, ++slices, "Unexpected instruction limit.");
        } while (x.StopReason == TernaryVmStopReason.VmInstructionLimit);
        Assert.AreEqual(expected, x.StopReason);
        Assert.AreEqual(trap, x.Snapshot.Trap);
        Assert.AreEqual(managed, b.ActiveMetadataWords.HasValue);
    }
    /// <summary>Verifies legacy and compact ownership and suspension agree behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LegacyAndCompactOwnershipAndSuspensionAgree()
    {
        Compare(Image(Legacy + Alloc(2188) + "LI r4, 99\nST r4, r0, 1\n" + Call(2189) + Call(2190) +
            "LD r4, r0, 1\n" + Call(2190) + Alloc(2191) + Call(2190) + Call(2193)), TernaryVmStopReason.Halted);
        Compare(Image(Compact + "LI r8, 40\nloop:\n" + Alloc(2196) + "LI r4, 0\nLI r1, 0\n" + Call(2199) +
            "LI r0, 0\nLI r4, 0\nLI r1, 0\n" + Call(2199) + "ADDI r8, r8, -1\nBRP r8, loop\n" + Call(2193)),
            TernaryVmStopReason.Halted);
    }
    /// <summary>Verifies traps and unmanaged execution agree behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TrapsAndUnmanagedExecutionAgree()
    {
        Compare(Image(Legacy + Alloc(2188) + Call(2190) + "LD r4, r0, 0\n"), TernaryVmStopReason.Trapped, TernaryVmTrap.MemoryBounds);
        Compare(Image(Compact + Alloc(2196) + "MOV r6, r0\n" + Call(2198) + Alloc(2196) + "MOV r0, r6\n" + Call(2198)),
            TernaryVmStopReason.Trapped, TernaryVmTrap.MemoryBounds);
        Compare(Image(Legacy + Alloc(2188, 4096)), TernaryVmStopReason.Trapped, TernaryVmTrap.MemoryLimitExceeded);
        Compare(Image(Compact + Alloc(2196) + Call(2198) + Alloc(2188)), TernaryVmStopReason.Trapped, TernaryVmTrap.HeapGenerationExhausted, 1);
        Compare(Image(Legacy + "ADJSP -1\n"), TernaryVmStopReason.Trapped, TernaryVmTrap.StackBounds);
        Compare(Image("LI r0, 100\nLI r1, 7\nST r1, r0, 0\nLD r0, r0, 0\n"), TernaryVmStopReason.Halted, managed: false);
    }
    /// <summary>Verifies compiled text and buffer images agree across allocator modes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompiledTextAndBufferImagesAgreeAcrossAllocatorModes()
    {
        var program = TirParser.ParseAndValidate("""
            func @main() -> ti<12> {
            entry:
                %s: string = text.const "test"
                %t: string = text.concat %s, %s
                print %t
                %n: ti<12> = const 3
                %i: ti<12> = const 1
                %a: buf<ti<12>> = mem.alloc %n
                mem.store %a, %i, %n
                %b: buf<ti<12>> = mem.copy %a
                %r: ti<12> = mem.load %b, %i
                print %b
                ret %r
            }
            """);
        foreach (var image in new[] {
            TernaryVmBackend.Compile(program, reuseReferenceSlots: true).Image,
            TernaryVmBackend.Compile(program, compactText: true).Image,
            TernaryVmBackend.Compile(program, compactBuffer: true).Image })
            Compare(image, TernaryVmStopReason.Halted);
    }
    /// <summary>Verifies benchmark and cli accept packed selection behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BenchmarkAndCliAcceptPackedSelection()
    {
        var image = Image(Compact + Alloc(2196) + Call(2198));
        var a = TernaryVmHostBenchmark.Measure(image, 100, 1, 2, TernaryVmBenchmarkMode.Compare);
        var b = TernaryVmHostBenchmark.Measure(image, 100, 1, 2, TernaryVmBenchmarkMode.Compare, usePackedAllocator: true);
        Assert.IsFalse(a.UsePackedAllocator); Assert.IsTrue(b.UsePackedAllocator);
        Assert.AreEqual(a.Heap, b.Heap);
        Assert.AreEqual(a.OutputSha256, b.OutputSha256);
        Assert.AreEqual(a.Execution.StepsExecuted, b.Execution.StepsExecuted);
        CollectionAssert.AreEqual(a.Execution.Snapshot.Registers.ToArray(), b.Execution.Snapshot.Registers.ToArray());
        Assert.HasCount(4, b.Trials);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, TernaryVmImageCodec.Serialize(image));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", path, "--packed-allocator", "--profile"]));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["benchmark", path, "--packed-allocator", "--warmup", "0", "--trials", "1", "--compare-profile"]));
            foreach (string command in new[] { "run", "benchmark" })
                Assert.AreEqual(2, TernaryVmCli.MainEntry([command, path, "--packed-allocator", "--packed-allocator"]));
        }
        finally { File.Delete(path); }
    }
}
