using Triad.TernaryVm;
using Triad.TernaryAlu;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm shared page behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmSharedPageTests
{
    private static readonly TritNumber Zero = TernaryVmInteger.FromInt64(0);
    private static readonly TritNumber One = TernaryVmInteger.FromInt64(1);
    private const int W = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies all release orders preserve neighbors and clear reuse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllReleaseOrdersPreserveNeighborsAndClearReuse()
    {
        int[][] orders = [[0,1,2],[0,2,1],[1,0,2],[1,2,0],[2,0,1],[2,1,0]];
        foreach (var order in orders)
        {
            var heap = new ExpandedVmHeap(0, W);
            var handles = new ExpandedVmHandle[3];
            var live = new bool[] { true, true, true };
            for (int i = 0; i < 3; i++)
            {
                Assert.IsTrue(heap.TryAllocate(243, out handles[i]));
                for (int j = 0; j < 243; j++) heap.Write(handles[i], j, One);
            }
            foreach (int i in order)
            {
                heap.Release(handles[i]);
                live[i] = false;
                Assert.ThrowsExactly<InvalidOperationException>(() => heap.Read(handles[i], 0));
                Assert.IsTrue(heap.TryAllocate(243, out var replacement));
                for (int j = 0; j < 243; j++) Assert.AreEqual(Zero, heap.Read(replacement, j));
                heap.Release(replacement);
                for (int k = 0; k < 3; k++)
                    if (live[k])
                        for (int j = 0; j < 243; j++) Assert.AreEqual(One, heap.Read(handles[k], j));
                int remaining = live.Count(x => x);
                Assert.AreEqual(remaining, heap.LiveCount);
                Assert.AreEqual(remaining * 243, heap.LiveWords);
                Assert.AreEqual(remaining == 0 ? 0 : 1, heap.MappedPages);
                Assert.AreEqual(remaining == 0 ? 0 : 1, heap.ResidentPages);
            }
            Assert.AreEqual(729, heap.FreeFrames);
            Assert.AreEqual(W, heap.ReservedTableEntries);
        }
    }
    /// <summary>Verifies directory boundary shared pages behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DirectoryBoundarySharedPages()
    {
        int boundary = W * W;
        var heap = new ExpandedVmHeap(boundary - 2, boundary + 2);
        Assert.IsTrue(heap.TryAllocate(1, out var left));
        Assert.IsTrue(heap.TryAllocate(2, out var middle));
        Assert.IsTrue(heap.TryAllocate(1, out var right));
        heap.Write(left, 0, One);
        heap.Write(middle, 0, One);
        heap.Write(middle, 1, One);
        heap.Write(right, 0, One);
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(3 * W, heap.ReservedTableEntries);
        heap.Release(middle);
        Assert.AreEqual(One, heap.Read(left, 0));
        Assert.AreEqual(One, heap.Read(right, 0));
        Assert.IsTrue(heap.TryAllocate(2, out var reused));
        Assert.AreEqual(Zero, heap.Read(reused, 0));
        Assert.AreEqual(Zero, heap.Read(reused, 1));
        heap.Release(reused);
        heap.Release(left);
        Assert.AreEqual(1, heap.MappedPages);
        Assert.AreEqual(2 * W, heap.ReservedTableEntries);
        heap.Release(right);
        Assert.AreEqual(W, heap.ReservedTableEntries);
        Assert.AreEqual(729, heap.FreeFrames);
    }
    /// <summary>Verifies shared release under full physical pressure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedReleaseUnderFullPhysicalPressure()
    {
        var heap = new ExpandedVmHeap();
        Assert.IsTrue(heap.TryAllocate(1, out var a));
        Assert.IsTrue(heap.TryAllocate(W - 1, out var b));
        Assert.IsTrue(heap.TryAllocate(728 * W, out var bulk));
        Assert.IsTrue(heap.TryAllocate(1, out var waiting));
        heap.Write(a, 0, One);
        heap.Write(b, 0, One);
        for (int i = 0; i < 728; i++) heap.Write(bulk, i * W, One);
        Assert.AreEqual(0, heap.FreeFrames);
        heap.Release(a);
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(One, heap.Read(b, 0));
        Assert.IsTrue(heap.TryAllocate(1, out var reused));
        Assert.AreEqual(Zero, heap.Read(reused, 0));
        Assert.IsFalse(heap.TryWrite(waiting, 0, One));
        heap.Release(reused);
        heap.Release(b);
        Assert.AreEqual(1, heap.FreeFrames);
        Assert.IsTrue(heap.TryWrite(waiting, 0, One));
        Assert.AreEqual(One, heap.Read(bulk, 727 * W));
        heap.Release(bulk);
        heap.Release(waiting);
        Assert.AreEqual(729, heap.FreeFrames);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(W, heap.ReservedTableEntries);
    }
}
