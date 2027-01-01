using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains packed ternary heap allocator behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class PackedTernaryHeapAllocatorTests
{
    /// <summary>Verifies allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="pinned">The pinned the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static HeapHandle Allocate(PackedTernaryHeapAllocator heap, int words, bool pinned = false)
    {
        Assert.IsTrue(heap.TryAllocate(words, out var handle, pinned));
        heap.ValidateInvariants();
        return handle;
    }
    /// <summary>Verifies splits and coalesces both neighbors behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SplitsAndCoalescesBothNeighbors()
    {
        var heap = new PackedTernaryHeapAllocator(100, 112);
        var a = Allocate(heap, 3); var b = Allocate(heap, 4); var c = Allocate(heap, 5);
        Assert.AreEqual(100, a.Address); Assert.AreEqual(103, b.Address); Assert.AreEqual(107, c.Address);
        Assert.IsFalse(heap.TryAllocate(1, out _));
        Assert.IsTrue(heap.Release(a)); Assert.IsTrue(heap.Release(c));
        heap.ValidateInvariants();
        Assert.AreEqual(8, heap.Diagnostics().FreeWords);
        Assert.AreEqual(5, heap.Diagnostics().LargestFreeBlock);
        Assert.IsFalse(heap.TryAllocate(6, out _));
        Assert.IsTrue(heap.Release(b)); heap.ValidateInvariants();
        Assert.AreEqual(12, heap.Diagnostics().LargestFreeBlock);
        Assert.HasCount(1, heap.Snapshot());
        Assert.AreEqual(12L, heap.Diagnostics().ReclaimedWords);
        Assert.AreEqual(2L, heap.Diagnostics().FailedAllocations);
    }
    /// <summary>Verifies aliases and pinned blocks remain live behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AliasesAndPinnedBlocksRemainLive()
    {
        var heap = new PackedTernaryHeapAllocator(1, 20);
        var p = Allocate(heap, 4, true); var a = Allocate(heap, 5);
        heap.Retain(a); heap.Retain(p);
        Assert.IsFalse(heap.Release(a)); Assert.AreEqual(5, heap.GetSize(a));
        Assert.IsFalse(heap.Release(p)); Assert.AreEqual(4, heap.GetSize(p));
        Assert.IsTrue(heap.Release(a)); heap.ValidateInvariants();
        Assert.AreEqual(4, heap.Diagnostics().PinnedWords);
        Assert.AreEqual(4, heap.Diagnostics().LiveWords);
        Assert.AreEqual(9, heap.Diagnostics().PeakLiveWords);
        Assert.AreEqual(HeapBlockState.Pinned, heap.Snapshot()[0].State);
        Assert.AreEqual(15, heap.Diagnostics().LargestFreeBlock);
    }
    /// <summary>Verifies reuse does not revive stale handles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReuseDoesNotReviveStaleHandles()
    {
        var heap = new PackedTernaryHeapAllocator(10, 20);
        var a = Allocate(heap, 10); Assert.IsTrue(heap.Release(a));
        var b = Allocate(heap, 10);
        Assert.AreEqual(a.Address, b.Address); Assert.AreNotEqual(a.Generation, b.Generation);
        var before = heap.Diagnostics();
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.Release(a));
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.Retain(a));
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.GetSize(default));
        Assert.AreEqual(before, heap.Diagnostics()); heap.ValidateInvariants();
    }
    /// <summary>Verifies empty heap and invalid requests behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyHeapAndInvalidRequests()
    {
        var heap = new PackedTernaryHeapAllocator(4096, 4096);
        Assert.IsFalse(heap.TryAllocate(1, out _));
        heap.ValidateInvariants(); Assert.AreEqual(0, heap.Diagnostics().FreeWords);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.TryAllocate(0, out _));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.TryAllocate(-1, out _));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new PackedTernaryHeapAllocator(-1, 100));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new PackedTernaryHeapAllocator(2, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new PackedTernaryHeapAllocator(0, 4097));
    }
    /// <summary>Verifies repeated temporary allocations stay bounded behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedTemporaryAllocationsStayBounded()
    {
        var heap = new PackedTernaryHeapAllocator(256, 4096);
        var pinned = Allocate(heap, 20, true);
        for (int i = 0; i < 10000; i++)
        {
            var a = Allocate(heap, 5 + i % 20);
            var b = Allocate(heap, 4);
            Assert.IsTrue(heap.Release(a)); Assert.IsTrue(heap.Release(b)); heap.ValidateInvariants();
        }
        Assert.AreEqual(20, heap.GetSize(pinned));
        Assert.AreEqual(20, heap.Diagnostics().LiveWords);
        Assert.AreEqual(48, heap.Diagnostics().PeakLiveWords);
        Assert.AreEqual(20000L, heap.Diagnostics().Reclamations);
        Assert.AreEqual(0L, heap.Diagnostics().FailedAllocations);
    }
    /// <summary>Verifies randomized operations match independent cell model behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RandomizedOperationsMatchIndependentCellModel()
    {
        const int capacity = 64;
        var random = new Random(729);
        var heap = new PackedTernaryHeapAllocator(0, capacity);
        var cells = new bool[capacity];
        var live = new List<(HeapHandle Handle, int Size, int Refs)>();
        for (int step = 0; step < 10000; step++)
        {
            if (live.Count == 0 || random.Next(3) == 0)
            {
                int size = random.Next(1, 12), expected = -1;
                for (int i = 0; i <= capacity - size; i++)
                    if (!cells.AsSpan(i, size).Contains(true)) { expected = i; break; }
                bool success = heap.TryAllocate(size, out var h);
                Assert.AreEqual(expected >= 0, success);
                if (success)
                {
                    Assert.AreEqual(expected, h.Address);
                    cells.AsSpan(expected, size).Fill(true); live.Add((h, size, 1));
                }
            }
            else
            {
                int i = random.Next(live.Count); var item = live[i];
                if (random.Next(3) == 0)
                { heap.Retain(item.Handle); live[i] = (item.Handle, item.Size, item.Refs + 1); }
                else
                {
                    Assert.AreEqual(item.Refs == 1, heap.Release(item.Handle));
                    if (item.Refs == 1) { cells.AsSpan(item.Handle.Address, item.Size).Fill(false); live.RemoveAt(i); }
                    else live[i] = (item.Handle, item.Size, item.Refs - 1);
                }
            }
            heap.ValidateInvariants();
            Assert.AreEqual(cells.Count(x => x), heap.Diagnostics().LiveWords);
            Assert.AreEqual(live.Count, heap.Diagnostics().LiveBlocks);
            foreach (var block in heap.Snapshot())
                for (int i = block.Address; i < block.Address + block.Words; i++)
                    Assert.AreEqual(block.State != HeapBlockState.Free, cells[i]);
        }
    }
    /// <summary>Verifies metadata layout and vacated slots are canonical behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void MetadataLayoutAndVacatedSlotsAreCanonical()
    {
        var heap = new PackedTernaryHeapAllocator(3280, 3290);
        Assert.AreEqual(46, heap.ReservedMetadataWords);
        Assert.AreEqual(19, heap.ActiveMetadataWords);
        var a = Allocate(heap, 1); var b = Allocate(heap, 2); var c = Allocate(heap, 3);
        var before = heap.MetadataSnapshot();
        Assert.AreEqual(28, heap.ActiveMetadataWords);
        Assert.AreEqual(heap.Snapshot()[1], PackedHeapDescriptorCodec.Unpack(new(before[19], before[20], before[21])));
        Assert.IsTrue(heap.Release(a)); Assert.IsTrue(heap.Release(c)); Assert.IsTrue(heap.Release(b));
        heap.ValidateInvariants();
        Assert.AreEqual(19, heap.ActiveMetadataWords);
        var after = heap.MetadataSnapshot();
        var zero = Triad.TernaryAlu.TritNumber.Parse(new string('0', 27));
        Assert.IsTrue(after.Skip(19).All(w => w.Equals(zero)));
        Assert.IsFalse(before[19].Equals(zero));
    }
    /// <summary>Verifies small full partition does not exhaust metadata early behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SmallFullPartitionDoesNotExhaustMetadataEarly()
    {
        var heap = new PackedTernaryHeapAllocator(0, 32);
        var handles = Enumerable.Range(0, 32).Select(_ => Allocate(heap, 1)).ToArray();
        Assert.AreEqual(heap.ReservedMetadataWords, heap.ActiveMetadataWords);
        Assert.IsFalse(heap.TryAllocate(1, out var failed)); Assert.AreEqual(default(HeapHandle), failed);
        foreach (var h in handles.Reverse()) Assert.IsTrue(heap.Release(h));
        heap.ValidateInvariants(); Assert.AreEqual(32, heap.Diagnostics().LargestFreeBlock);
    }
}
