using Triad.TernaryVm;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class TernaryVmPackedAllocatorIntegrationTests
{
    private const string Legacy = "ADJSP -16\nLI r0, 4080\nLI r5, 2194\nSYS 13\n";
    private static string Compact => Legacy.Replace("2194", "2202", StringComparison.Ordinal);
    private static string Call(int selector) => $"LI r5, {selector}\nSYS 13\n";
    private static string Alloc(int selector, int size = 4) => $"LI r0, {size}\n" + Call(selector);
    private static TernaryVmImage Image(string body) => new TernaryVmAssembler().Assemble(body + "\nHALT\n");

    private static void CompareMap<K>(IReadOnlyDictionary<K, long> a, IReadOnlyDictionary<K, long> b) where K : notnull
    {
        Assert.HasCount(a.Count, b);
        foreach (var pair in a)
        {
            Assert.IsTrue(b.TryGetValue(pair.Key, out long value));
            Assert.AreEqual(pair.Value, value);
        }
    }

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

    [TestMethod]
    public void LegacyAndCompactOwnershipAndSuspensionAgree()
    {
        Compare(Image(Legacy + Alloc(2188) + "LI r4, 99\nST r4, r0, 1\n" + Call(2189) + Call(2190) +
            "LD r4, r0, 1\n" + Call(2190) + Alloc(2191) + Call(2190) + Call(2193)), TernaryVmStopReason.Halted);
        Compare(Image(Compact + "LI r8, 40\nloop:\n" + Alloc(2196) + "LI r4, 0\nLI r1, 0\n" + Call(2199) +
            "LI r0, 0\nLI r4, 0\nLI r1, 0\n" + Call(2199) + "ADDI r8, r8, -1\nBRP r8, loop\n" + Call(2193)),
            TernaryVmStopReason.Halted);
    }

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
