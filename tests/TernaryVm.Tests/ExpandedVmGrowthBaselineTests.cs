using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm growth baseline behavior and validates the documented test or verification contract.</summary>

// E3A characterizes the existing heap primitives before introducing reserve.
[TestClass]
public sealed class ExpandedVmGrowthBaselineTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies reallocating an identifier cannot redirect an existing alias behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReallocatingAnIdentifierCannotRedirectAnExistingAlias()
    {
        var heap = new ExpandedVmHeap(identifierCount: 1);
        Assert.IsTrue(heap.TryAllocate(4, out var original));
        var alias = original.Pack();
        heap.Write(original, 3, TernaryVmInteger.FromInt64(42));
        Assert.IsFalse(heap.TryAllocate(6, out _));
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(heap.Read(ExpandedVmHandle.Unpack(alias), 3)));

        heap.Release(original);
        Assert.IsTrue(heap.TryAllocate(6, out var replacement));
        Assert.AreEqual(original.Identifier, replacement.Identifier);
        Assert.AreNotEqual(original.Generation, replacement.Generation);
        Assert.IsFalse(heap.TryGetLiveHandle(alias, out _, out _));
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(heap.Read(replacement, 3)));
    }
    /// <summary>Verifies clearing a staged range can leave a neighbor page resident behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ClearingAStagedRangeCanLeaveANeighborPageResident()
    {
        var heap = new ExpandedVmHeap();
        Assert.IsTrue(heap.TryAllocate(Page + 1, out var neighbor));
        heap.Write(neighbor, 0, TernaryVmInteger.FromInt64(7));
        int before = heap.FreeFrames;
        // The neighbor owns the first word of the next page but has never touched it.
        Assert.IsTrue(heap.TryAllocate(6, out var staged));
        heap.Write(staged, 0, TernaryVmInteger.FromInt64(3));
        heap.Release(staged);
        Assert.AreEqual(1, heap.LiveCount);
        Assert.AreEqual(Page + 1, heap.LiveWords);
        Assert.AreEqual(2, heap.MappedPages);
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(before - 1, heap.FreeFrames);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(heap.Read(neighbor, Page)));
        Assert.AreEqual(7L, TernaryVmInteger.ToInt64(heap.Read(neighbor, 0)));
        heap.Release(neighbor);
        Assert.AreEqual(ExpandedVmMemoryProfile.FrameCount, heap.FreeFrames);
    }
    /// <summary>Verifies sufficient aggregate space can still reject a replacement behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SufficientAggregateSpaceCanStillRejectAReplacement()
    {
        var allocator = new ExpandedVmLogicalAllocator(0, 27);
        Assert.IsTrue(allocator.TryAllocate(6, out int original));
        Assert.IsTrue(allocator.TryAllocate(8, out int gap));
        Assert.IsTrue(allocator.TryAllocate(5, out int blocker));
        allocator.Release(gap);
        Assert.AreEqual(16, allocator.FreeWords);
        Assert.AreEqual(8, allocator.LargestFreeExtent);
        Assert.IsFalse(allocator.TryAllocate(9, out _));
        Assert.AreEqual(6, allocator.GetSize(original));
        allocator.ValidateInvariants();
        allocator.Release(blocker);
        Assert.IsTrue(allocator.TryAllocate(9, out int destination));
        Assert.AreEqual(6, destination);
        allocator.ValidateInvariants();
    }
}
