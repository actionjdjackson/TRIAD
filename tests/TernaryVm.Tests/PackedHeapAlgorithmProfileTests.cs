using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains packed heap algorithm profile behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class PackedHeapAlgorithmProfileTests
{
    /// <summary>Verifies reconciles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="memory">The memory the scenario value supplied by this test or contract helper.</param>
    /// <param name="algorithm">The algorithm the scenario value supplied by this test or contract helper.</param>
        private static void Reconciles(PackedHeapMemoryProfile memory, PackedHeapAlgorithmProfile algorithm)
    {
        Assert.AreEqual(memory.TotalReads, algorithm.Operations.Sum(x => x.Reads));
        Assert.AreEqual(memory.TotalWrites, algorithm.Operations.Sum(x => x.Writes));
        Assert.AreEqual(memory.ShiftReads, algorithm.ShiftedDescriptors * 3);
        Assert.AreEqual(memory.ShiftWrites, algorithm.ShiftedDescriptors * 3);
    }
    /// <summary>Verifies exact operation traffic and search counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactOperationTrafficAndSearchCounts()
    {
        var heap = new PackedTernaryHeapAllocator(100, 112, enableProfiling: true);
        Assert.IsTrue(heap.TryAllocate(3, out var h));
        Assert.AreEqual(3, heap.GetSize(h));
        Assert.IsTrue(heap.Release(h));
        var profile = heap.AlgorithmProfile!;
        Assert.AreEqual(1L, profile.FirstFitIterations);
        Assert.AreEqual(2L, profile.HandleLookupIterations);
        Assert.AreEqual(2L, profile.GenerationComparisons);
        Assert.AreEqual(1L, profile.Splits);
        Assert.AreEqual(0L, profile.MergeLeft);
        Assert.AreEqual(1L, profile.MergeRight);
        Assert.AreEqual(0L, profile.ReferenceUpdates);
        Assert.AreEqual(new PackedHeapOperationProfile("initialize", 1, 0, 59), profile.Operations.Single(x => x.Name == "initialize"));
        Assert.AreEqual(new PackedHeapOperationProfile("allocate", 1, 10, 13), profile.Operations.Single(x => x.Name == "allocate"));
        Assert.AreEqual(new PackedHeapOperationProfile("size", 1, 7, 0), profile.Operations.Single(x => x.Name == "size"));
        Assert.AreEqual(new PackedHeapOperationProfile("release", 1, 16, 12), profile.Operations.Single(x => x.Name == "release"));
        Reconciles(heap.MemoryProfile!, profile);
        Assert.IsNull(new PackedTernaryHeapAllocator(100, 112).AlgorithmProfile);
    }
    /// <summary>Verifies fragmentation queries and failures are attributed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FragmentationQueriesAndFailuresAreAttributed()
    {
        var heap = new PackedTernaryHeapAllocator(100, 112, enableProfiling: true);
        ITernaryHeapAllocator contract = heap;
        Assert.IsTrue(heap.TryAllocate(3, out var a));
        Assert.IsTrue(heap.TryAllocate(3, out var b));
        Assert.IsTrue(heap.TryAllocate(3, out var c));
        heap.Retain(b);
        Assert.IsFalse(heap.Release(b));
        Assert.IsTrue(heap.Release(a));
        Assert.IsTrue(heap.Release(b));
        Assert.IsTrue(contract.ContainsLiveWord(c.Address));
        Assert.IsTrue(contract.ContainsLiveSpan(c.Address, 3));
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.GetSize(a));
        Assert.IsFalse(heap.TryAllocate(100, out _));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.TryAllocate(0, out _));
        _ = heap.Diagnostics(); _ = heap.Snapshot(); heap.ValidateInvariants();
        var p = heap.AlgorithmProfile!;
        Assert.AreEqual(3L, p.Splits);
        Assert.AreEqual(1L, p.MergeLeft);
        Assert.AreEqual(0L, p.MergeRight);
        Assert.AreEqual(2L, p.ReferenceUpdates);
        Assert.AreEqual(2L, p.ShiftedDescriptors);
        Assert.AreEqual(2L, p.LiveWordIterations);
        Assert.AreEqual(2L, p.LiveSpanIterations);
        Assert.AreEqual(3L, p.DiagnosticIterations);
        Assert.AreEqual(3L, p.SnapshotIterations);
        Assert.AreEqual(3L, p.ValidationIterations);
        Assert.AreEqual(5L, p.Operations.Single(x => x.Name == "allocate").Calls);
        Assert.AreEqual(1L, p.Operations.Single(x => x.Name == "size").Calls);
        Reconciles(heap.MemoryProfile!, p);
        Assert.IsTrue(heap.Release(c));
        Assert.AreEqual(1L, p.MergeLeft); // detached old profile
        Assert.AreEqual(2L, heap.AlgorithmProfile!.MergeLeft);
        Assert.AreEqual(1L, heap.AlgorithmProfile!.MergeRight);
        Reconciles(heap.MemoryProfile!, heap.AlgorithmProfile!);
    }
    /// <summary>Verifies vm inspection is excluded from both profiles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void VmInspectionIsExcludedFromBothProfiles()
    {
        var image = new TernaryVmAssembler().Assemble("ADJSP -16\nLI r0, 4080\nLI r5, 2194\nSYS 13\nLI r0, 4\nLI r5, 2188\nSYS 13\nLI r5, 2190\nSYS 13\nHALT\n");
        var vm = new TernaryVmMachine(image, enableProfiling: true, usePackedAllocator: true);
        Assert.IsNull(vm.MetadataAlgorithmProfile);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100).StopReason);
        var before = vm.MetadataAlgorithmProfile!;
        var memory = vm.MetadataProfile!;
        Reconciles(memory, before);
        _ = vm.ManagedHeapDiagnostics; _ = vm.ManagedHeapBlocks;
        _ = vm.ActiveMetadataWords; _ = vm.ReservedMetadataWords;
        var after = vm.MetadataAlgorithmProfile!;
        Assert.AreEqual(memory, vm.MetadataProfile);
        CollectionAssert.AreEqual(before.Operations.ToArray(), after.Operations.ToArray());
        Assert.AreEqual(before.DiagnosticIterations, after.DiagnosticIterations);
        Assert.AreEqual(before.SnapshotIterations, after.SnapshotIterations);
        Assert.AreEqual(before.ValidationIterations, after.ValidationIterations);
    }
}
