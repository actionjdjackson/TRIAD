using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains packed heap alu profile behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class PackedHeapAluProfileTests
{
    /// <summary>Verifies work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static PackedHeapAluWork Work(PackedHeapAluProfile p, string name) =>
        p.Operations.Single(x => x.Name == name).Work;
    /// <summary>Verifies reconciles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    
    private static void Reconciles(PackedHeapAluProfile p)
    {
        // Check every public scalar, including new counters added in future revisions.
        foreach (var property in typeof(PackedHeapAluWork).GetProperties().Where(x => x.PropertyType == typeof(long)))
            Assert.AreEqual((long)property.GetValue(p.Total)!,
                p.Operations.Sum(x => (long)property.GetValue(x.Work)!), property.Name);
    }
    /// <summary>Verifies exact codec and global limb work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactCodecAndGlobalLimbWork()
    {
        var heap = new PackedTernaryHeapAllocator(100, 112, enableProfiling: true);
        Assert.IsTrue(heap.TryAllocate(3, out var h));
        Assert.AreEqual(3, heap.GetSize(h));
        Assert.IsTrue(heap.Release(h));
        var p = heap.AluProfile!;
        // Order: pack, unpack, semantic checks, word checks, extract calls/trits,
        // insert calls/trits, limb encode calls/trits, limb decode calls/trits,
        // reference arithmetic, generation arithmetic, wide accounting arithmetic.
        Assert.AreEqual(new PackedHeapAluWork(1,0,1,0,0,0,6,50,10,184,0,0,0,0,0), Work(p,"initialize"));
        Assert.AreEqual(new PackedHeapAluWork(2,1,3,3,8,81,12,100,19,313,13,237,0,1,1), Work(p,"allocate"));
        Assert.AreEqual(new PackedHeapAluWork(0,2,2,6,16,162,0,0,0,0,13,179,0,0,0), Work(p,"size"));
        Assert.AreEqual(new PackedHeapAluWork(1,3,4,9,24,243,6,50,12,210,25,389,0,0,2), Work(p,"release"));
        Assert.AreEqual(new PackedHeapAluWork(4,6,10,18,48,486,24,200,41,707,51,805,0,1,3), p.Total);
        Assert.AreEqual(33L, heap.MemoryProfile!.TotalReads);
        Assert.AreEqual(84L, heap.MemoryProfile!.TotalWrites);
        Reconciles(p);
        Assert.IsNull(new PackedTernaryHeapAllocator(100,112).AluProfile);
    }
    /// <summary>Verifies reference updates and failed searches are attributed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReferenceUpdatesAndFailedSearchesAreAttributed()
    {
        var heap = new PackedTernaryHeapAllocator(0, 8, enableProfiling: true);
        Assert.IsTrue(heap.TryAllocate(8, out var h));
        heap.Retain(h);
        var old = heap.AluProfile!;
        Assert.AreEqual(1L, Work(old,"retain").ReferenceArithmetic);
        Assert.AreEqual(4L, Work(old,"retain").DescriptorDecodes);
        Assert.AreEqual(2L, Work(old,"retain").FieldInsertions);
        Assert.IsFalse(heap.Release(h));
        Assert.AreEqual(1L, Work(heap.AluProfile!,"release").ReferenceArithmetic);
        Assert.IsFalse(heap.TryAllocate(1, out _));
        Assert.AreEqual(2L, Work(heap.AluProfile!,"allocate").CounterArithmetic);
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.GetSize(new HeapHandle(h.Address,h.Generation+1)));
        Assert.AreEqual(1L, Work(heap.AluProfile!,"size").DescriptorDecodes);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.TryAllocate(0,out _));
        Assert.IsTrue(heap.Release(h));
        Assert.AreEqual(0L, Work(old,"release").ReferenceArithmetic);
        Assert.AreEqual(2L, heap.AluProfile!.Total.ReferenceArithmetic);
        Reconciles(heap.AluProfile!);
    }
    /// <summary>Verifies vm inspection and disabled profiling do not affect guest state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void VmInspectionAndDisabledProfilingDoNotAffectGuestState()
    {
        var image = new TernaryVmAssembler().Assemble("ADJSP -16\nLI r0, 4080\nLI r5, 2194\nSYS 13\nLI r0, 4\nLI r5, 2188\nSYS 13\nLI r5, 2190\nSYS 13\nHALT\n");
        var vm = new TernaryVmMachine(image, enableProfiling: true, usePackedAllocator: true);
        var plain = new TernaryVmMachine(image, usePackedAllocator: true);
        Assert.IsNull(vm.MetadataAluProfile);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100).StopReason);
        Assert.AreEqual(TernaryVmStopReason.Halted, plain.Run(100).StopReason);
        Assert.IsNull(plain.MetadataAluProfile);
        var before = vm.MetadataAluProfile!;
        var memory = vm.MetadataProfile!;
        Assert.AreEqual(plain.ManagedHeapDiagnostics, vm.ManagedHeapDiagnostics);
        CollectionAssert.AreEqual(plain.ManagedHeapBlocks!.ToArray(), vm.ManagedHeapBlocks!.ToArray());
        _ = vm.ActiveMetadataWords; _ = vm.ReservedMetadataWords;
        Assert.AreEqual(before.Total, vm.MetadataAluProfile!.Total);
        CollectionAssert.AreEqual(before.Operations.ToArray(), vm.MetadataAluProfile!.Operations.ToArray());
        Assert.AreEqual(memory, vm.MetadataProfile);
        Reconciles(before);
    }
}
