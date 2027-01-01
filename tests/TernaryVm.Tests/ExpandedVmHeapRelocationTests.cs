using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm heap relocation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmHeapRelocationTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const int Frames = ExpandedVmMemoryProfile.FrameCount;
    /// <summary>Verifies allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHandle Allocate(ExpandedVmHeap heap, int words)
    {
        Assert.IsTrue(heap.TryAllocate(words, out var handle));
        return handle;
    }
    /// <summary>Verifies array of behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHandle ArrayOf(ExpandedVmHeap heap, int length, int capacity, int tag = 27)
    {
        var h = Allocate(heap, capacity + 3);
        Write(heap, h, 0, length);
        Write(heap, h, 1, capacity);
        Write(heap, h, 2, tag);
        return h;
    }
    /// <summary>Verifies write behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    
    private static void Write(ExpandedVmHeap heap, ExpandedVmHandle h, int offset, long value) =>
        heap.Write(h, offset, TernaryVmInteger.FromInt64(value));
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Read(ExpandedVmHeap heap, ExpandedVmHandle h, int offset) =>
        TernaryVmInteger.ToInt64(heap.Read(h, offset));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies empty behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    
    private static void Empty(ExpandedVmHeap heap) =>
        Assert.AreEqual((0, 0, 0, 0, Frames, Page), State(heap));
    /// <summary>Verifies million cell array preserves sparse values and last generation alias behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MillionCellArrayPreservesSparseValuesAndLastGenerationAlias()
    {
        var heap = new ExpandedVmHeap(identifierCount: 1, generationLimit: 1);
        var h = ArrayOf(heap, 999997, 1000000);
        var packed = h.Pack();
        Write(heap, h, 3, -7);
        Write(heap, h, 400003, 81);
        Write(heap, h, 999999, 42);
        Write(heap, h, 500003, 0); // Explicit zero on an otherwise untouched page.
        Write(heap, h, 1000002, 99); // Dirty spare slot after pop.
        Assert.IsNull(heap.ReserveArray(h, 2000000, 27));
        Assert.IsTrue(heap.TryGetLiveHandle(packed, out var alias, out int words));
        Assert.AreEqual(h, alias);
        Assert.AreEqual(2000003, words);
        Assert.AreEqual(words, heap.LiveWords);
        Assert.AreEqual(1, heap.LiveCount);
        Assert.AreEqual(999997L, Read(heap, alias, 0));
        Assert.AreEqual(2000000L, Read(heap, alias, 1));
        Assert.AreEqual(27L, Read(heap, alias, 2));
        Assert.AreEqual(-7L, Read(heap, alias, 3));
        Assert.AreEqual(81L, Read(heap, alias, 400003));
        Assert.AreEqual(42L, Read(heap, alias, 999999));
        Assert.AreEqual(0L, Read(heap, alias, 500003));
        Assert.AreEqual(0L, Read(heap, alias, 1000002));
        Assert.AreEqual(0L, Read(heap, alias, words - 1));
        Assert.AreEqual(3, heap.ResidentPages);
        Write(heap, alias, words - 1, 12);
        Assert.AreEqual(12L, Read(heap, h, words - 1));
        heap.Release(h);
        Assert.IsFalse(heap.TryGetLiveHandle(packed, out _, out _));
        Empty(heap);
    }
    /// <summary>Verifies shared range cleanup preserves neighbor and clears released words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedRangeCleanupPreservesNeighborAndClearsReleasedWords()
    {
        var heap = new ExpandedVmHeap();
        var neighbor = Allocate(heap, 4);
        Write(heap, neighbor, 3, 123);
        var h = ArrayOf(heap, 1, 2, 28);
        Write(heap, h, 3, -1);
        Write(heap, h, 4, 1);
        Assert.IsNull(heap.ReserveArray(h, 15, 28));
        Assert.AreEqual(1, heap.ResidentPages);
        Assert.AreEqual(-1L, Read(heap, h, 3));
        Assert.AreEqual(0L, Read(heap, h, 4));
        var reused = Allocate(heap, 5);
        for (int i = 0; i < 5; i++) Assert.AreEqual(0L, Read(heap, reused, i));
        Write(heap, reused, 4, -88);
        heap.Release(h);
        Assert.AreEqual(123L, Read(heap, neighbor, 3));
        Assert.AreEqual(-88L, Read(heap, reused, 4));
        heap.Release(reused);
        heap.Release(neighbor);
        Empty(heap);
    }
    /// <summary>Verifies split destination header survives source cleanup and second move behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SplitDestinationHeaderSurvivesSourceCleanupAndSecondMove()
    {
        var heap = new ExpandedVmHeap();
        var h = ArrayOf(heap, 0, Page - 4, 29);
        // Replacement starts at the last word of the source's page.
        Assert.IsNull(heap.ReserveArray(h, Page, 29));
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(0L, Read(heap, h, 0));
        Assert.AreEqual((long)Page, Read(heap, h, 1));
        Assert.AreEqual(29L, Read(heap, h, 2));
        Assert.IsNull(heap.ReserveArray(h, 3 * Page, 29));
        Assert.AreEqual(1, heap.ResidentPages);
        Assert.AreEqual(3L * Page, Read(heap, h, 1));
        heap.Release(h);
        Empty(heap);
    }
    /// <summary>Verifies one frame short leaves shared page untouched then exact budget succeeds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OneFrameShortLeavesSharedPageUntouchedThenExactBudgetSucceeds()
    {
        var heap = new ExpandedVmHeap();
        var pressure = Allocate(heap, (Frames - 3) * Page);
        for (int i = 0; i < Frames - 3; i++) Write(heap, pressure, i * Page, 1);
        var extra = Allocate(heap, Page);
        Write(heap, extra, 0, 1);
        var h = ArrayOf(heap, Page - 3, Page - 3);
        Write(heap, h, Page - 1, -77);
        var neighbor = Allocate(heap, Page + 1);
        // Destination starts one word into a nonresident shared page. The last
        // payload word therefore needs a second frame despite fitting in one at source.
        var before = State(heap);
        Assert.AreEqual(1, heap.FreeFrames);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ReserveArray(h, Page, 27));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(Page - 3L, Read(heap, h, 1));
        Assert.AreEqual(-77L, Read(heap, h, Page - 1));
        Assert.AreEqual(0L, Read(heap, neighbor, Page));
        heap.Release(extra);
        Assert.AreEqual(2, heap.FreeFrames);
        Assert.IsNull(heap.ReserveArray(h, Page, 27));
        Assert.AreEqual(1, heap.FreeFrames); // Old source frame returned after commit.
        Assert.AreEqual(-77L, Read(heap, h, Page - 1));
        Assert.AreEqual((long)Page, Read(heap, h, 1));
        Assert.AreEqual(0L, Read(heap, neighbor, Page));
        heap.Release(h);
        heap.Release(neighbor);
        heap.Release(pressure);
        Empty(heap);
    }
    /// <summary>Verifies fixed and invalid requests leave state unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedAndInvalidRequestsLeaveStateUnchanged()
    {
        var heap = new ExpandedVmHeap();
        var h = ArrayOf(heap, 1, 2, -27);
        var before = State(heap);
        Assert.IsNull(heap.ReserveArray(h, 0, 27));
        Assert.IsNull(heap.ReserveArray(h, 2, 27));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.ReserveArray(h, 3, 27));
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.ReserveArray(h, -1, 27));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ReserveArray(h, 0, 28));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ReserveArray(h, 0, long.MinValue));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(-27L, Read(heap, h, 2));
        heap.Release(h);
        var other = ArrayOf(heap, 1, 2);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ReserveArray(h, -1, 0));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ReserveArray(other, long.MaxValue, 27));
        Write(heap, other, 0, 3);
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.ReserveArray(other, 2, 27));
        Write(heap, other, 1, 3);
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.ReserveArray(other, 4, 27));
        heap.Release(other);
        var shortBlock = Allocate(heap, 2);
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.ReserveArray(shortBlock, 4, 27));
        heap.Release(shortBlock);
        Empty(heap);
    }
    /// <summary>Verifies fragmentation failure preserves data and retry can move to lower address behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FragmentationFailurePreservesDataAndRetryCanMoveToLowerAddress()
    {
        var heap = new ExpandedVmHeap(0, 27);
        var left = Allocate(heap, 8);
        var blocker = Allocate(heap, 5);
        var h = ArrayOf(heap, 3, 3);
        Write(heap, h, 5, 93);
        heap.Release(left);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ReserveArray(h, 6, 27));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(93L, Read(heap, h, 5));
        heap.Release(blocker);
        Assert.IsNull(heap.ReserveArray(h, 6, 27));
        Assert.AreEqual(93L, Read(heap, h, 5));
        Assert.AreEqual(9, heap.LiveWords);
        heap.Release(h);
        Empty(heap);
    }
}
