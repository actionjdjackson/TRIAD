using Triad.TernaryVm;
using Triad.TernaryAlu;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm heap behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmHeapTests
{
    private static readonly TritNumber Zero = TernaryVmInteger.FromInt64(0);
    private static readonly TritNumber One = TernaryVmInteger.FromInt64(1);
    /// <summary>Verifies sparse allocation and reclamation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SparseAllocationAndReclamation()
    {
        var heap = new ExpandedVmHeap();
        Assert.IsTrue(heap.TryAllocate(1000000, out var a));
        Assert.AreEqual(1372, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        Assert.AreEqual(Zero, heap.Read(a, 999999));
        heap.Write(a, 0, One);
        heap.Write(a, 999999, One);
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(One, heap.Read(a, 999999));
        heap.Release(a);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(729, heap.FreeFrames);
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.Read(a, 0));
    }
    /// <summary>Verifies shared page reuse and bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedPageReuseAndBounds()
    {
        var heap = new ExpandedVmHeap(728, 740);
        Assert.IsTrue(heap.TryAllocate(3, out var a));
        Assert.IsTrue(heap.TryAllocate(2, out var b));
        heap.Write(a, 2, One);
        heap.Write(b, 0, One);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.Write(a, 3, One));
        heap.Release(a);
        Assert.AreEqual(1, heap.MappedPages);
        Assert.AreEqual(One, heap.Read(b, 0));
        Assert.IsTrue(heap.TryAllocate(3, out var c));
        Assert.AreEqual(Zero, heap.Read(c, 2));
        Assert.AreEqual(One, heap.Read(b, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.Release(a));
        heap.Release(b);
        heap.Release(c);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
    }
    /// <summary>Verifies exhaustion preserves data and allows reuse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExhaustionPreservesDataAndAllowsReuse()
    {
        var heap = new ExpandedVmHeap();
        int width = ExpandedVmMemoryProfile.PageWords;
        Assert.IsTrue(heap.TryAllocate(729 * width, out var a));
        Assert.IsTrue(heap.TryAllocate(width, out var b));
        for (int i = 0; i < 729; i++) heap.Write(a, i * width, One);
        Assert.IsFalse(heap.TryWrite(b, 0, One));
        Assert.AreEqual(Zero, heap.Read(b, 0));
        Assert.AreEqual(One, heap.Read(a, 728 * width));
        heap.Release(a);
        Assert.IsTrue(heap.TryWrite(b, 0, One));
        Assert.AreEqual(One, heap.Read(b, 0));
        heap.Release(b);
        Assert.AreEqual(729, heap.FreeFrames);
    }
    /// <summary>Verifies nonresident shared release and capacity failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NonresidentSharedReleaseAndCapacityFailure()
    {
        var heap = new ExpandedVmHeap(0, 729, 2);
        Assert.IsTrue(heap.TryAllocate(1, out var a));
        Assert.IsTrue(heap.TryAllocate(1, out var b));
        Assert.IsFalse(heap.TryAllocate(1, out _));
        Assert.AreEqual(2, heap.LiveWords);
        heap.Release(a);
        Assert.AreEqual(0, heap.ResidentPages);
        Assert.AreEqual(1, heap.MappedPages);
        Assert.AreEqual(Zero, heap.Read(b, 0));
        heap.Release(b);
        Assert.AreEqual(0, heap.MappedPages);
    }
}
