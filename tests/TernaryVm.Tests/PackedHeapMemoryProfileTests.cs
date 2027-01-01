using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains packed heap memory profile behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class PackedHeapMemoryProfileTests
{
    /// <summary>Verifies initialization and first split have exact traffic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void InitializationAndFirstSplitHaveExactTraffic()
    {
        var heap = new PackedTernaryHeapAllocator(100, 112, enableProfiling: true);
        Assert.AreEqual(new PackedHeapMemoryProfile(0, 20, 0, 39, 0, 0, 0, 59, 19, 19, 52), heap.MemoryProfile);
        Assert.IsTrue(heap.TryAllocate(3, out var handle));
        Assert.AreEqual(new PackedHeapMemoryProfile(7, 27, 3, 45, 0, 0, 0, 59, 22, 22, 52), heap.MemoryProfile);
        Assert.IsTrue(heap.Release(handle));
        Assert.AreEqual(new PackedHeapMemoryProfile(14, 33, 12, 51, 0, 0, 3, 59, 19, 22, 52), heap.MemoryProfile);
    }
    /// <summary>Verifies shifts and clears are subsets and snapshots are detached behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShiftsAndClearsAreSubsetsAndSnapshotsAreDetached()
    {
        var heap = new PackedTernaryHeapAllocator(100, 112, enableProfiling: true);
        Assert.IsTrue(heap.TryAllocate(3, out var a));
        Assert.IsTrue(heap.TryAllocate(3, out var b));
        Assert.IsTrue(heap.TryAllocate(3, out _));
        Assert.IsTrue(heap.Release(a));
        var before = heap.MemoryProfile!;
        Assert.IsTrue(heap.Release(b));
        var after = heap.MemoryProfile!;
        Assert.AreEqual(6L, after.ShiftReads - before.ShiftReads);
        Assert.AreEqual(6L, after.ShiftWrites - before.ShiftWrites);
        Assert.AreEqual(3L, after.ClearedWords - before.ClearedWords);
        Assert.AreEqual(after.GlobalReads + after.DescriptorReads, after.TotalReads);
        Assert.AreEqual(after.GlobalWrites + after.DescriptorWrites, after.TotalWrites);
        Assert.AreEqual(28, before.ActiveWords);
        Assert.AreEqual(25, after.ActiveWords);
        Assert.AreEqual(28, after.PeakActiveWords);
        _ = heap.MetadataSnapshot(); _ = heap.ActiveMetadataWords;
        Assert.AreEqual(after, heap.MemoryProfile);
    }
    /// <summary>Verifies vm inspection does not count and profiling does not change guest state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void VmInspectionDoesNotCountAndProfilingDoesNotChangeGuestState()
    {
        var image = new TernaryVmAssembler().Assemble("ADJSP -16\nLI r0, 4080\nLI r5, 2194\nSYS 13\nLI r0, 4\nLI r5, 2188\nSYS 13\nLI r5, 2190\nSYS 13\nHALT\n");
        var plain = new TernaryVmMachine(image, usePackedAllocator: true);
        var profiled = new TernaryVmMachine(image, usePackedAllocator: true, enableProfiling: true);
        var original = new TernaryVmMachine(image, enableProfiling: true);
        Assert.IsNull(profiled.MetadataProfile);
        var a = plain.Run(100); var b = profiled.Run(100); var c = original.Run(100);
        Assert.AreEqual(TernaryVmStopReason.Halted, b.StopReason);
        Assert.AreEqual(a.StopReason, b.StopReason);
        Assert.AreEqual(a.StepsExecuted, b.StepsExecuted);
        Assert.AreEqual(c.StepsExecuted, b.StepsExecuted);
        CollectionAssert.AreEqual(plain.Snapshot(true).Memory.ToArray(), profiled.Snapshot(true).Memory.ToArray());
        CollectionAssert.AreEqual(plain.Snapshot().Registers.ToArray(), profiled.Snapshot().Registers.ToArray());
        Assert.AreEqual(original.Profile!.Work, profiled.Profile!.Work);
        var before = profiled.MetadataProfile!;
        Assert.IsNotNull(before);
        Assert.AreEqual(plain.ManagedHeapDiagnostics, profiled.ManagedHeapDiagnostics);
        CollectionAssert.AreEqual(plain.ManagedHeapBlocks.ToArray(), profiled.ManagedHeapBlocks.ToArray());
        _ = profiled.ActiveMetadataWords; _ = profiled.ReservedMetadataWords;
        Assert.AreEqual(before, profiled.MetadataProfile);
        Assert.IsNull(plain.MetadataProfile); Assert.IsNull(original.MetadataProfile);
    }
}
