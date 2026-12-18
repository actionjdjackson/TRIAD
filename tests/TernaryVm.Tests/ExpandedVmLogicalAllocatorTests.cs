using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmLogicalAllocatorTests
{
    [TestMethod]
    public void FullAddressSpaceAndExhaustion()
    {
        var allocator = new ExpandedVmLogicalAllocator();
        Assert.IsTrue(allocator.TryAllocate(387420488, out int first));
        Assert.AreEqual(0, first);
        Assert.IsTrue(allocator.TryAllocate(1, out int last));
        Assert.AreEqual(387420488, last);
        Assert.IsFalse(allocator.TryAllocate(1, out int failed));
        Assert.AreEqual(-1, failed);
        Assert.AreEqual(0, allocator.FreeWords);
        allocator.ValidateInvariants();
        allocator.Release(first);
        allocator.Release(last);
        Assert.AreEqual(387420489, allocator.LargestFreeExtent);
        Assert.AreEqual(1, allocator.FreeExtentCount);
        allocator.ValidateInvariants();
    }

    [TestMethod]
    public void FirstFitCoalescingAndBounds()
    {
        var allocator = new ExpandedVmLogicalAllocator(100, 130);
        Assert.IsTrue(allocator.TryAllocate(10, out int a));
        Assert.IsTrue(allocator.TryAllocate(10, out int b));
        Assert.IsTrue(allocator.TryAllocate(10, out int c));
        allocator.Release(a);
        allocator.Release(c);
        Assert.AreEqual(20, allocator.FreeWords);
        Assert.AreEqual(10, allocator.LargestFreeExtent);
        Assert.IsFalse(allocator.TryAllocate(11, out _));
        Assert.IsTrue(allocator.ContainsLiveSpan(b + 1, 9));
        Assert.IsFalse(allocator.ContainsLiveSpan(b + 1, 10));
        Assert.IsFalse(allocator.ContainsLiveSpan(b, int.MaxValue));
        Assert.ThrowsExactly<InvalidOperationException>(() => allocator.Release(b + 1));
        Assert.IsTrue(allocator.TryAllocate(3, out int reused));
        Assert.AreEqual(a, reused);
        allocator.Release(reused);
        allocator.Release(b);
        Assert.ThrowsExactly<InvalidOperationException>(() => allocator.Release(b));
        Assert.AreEqual(30, allocator.LargestFreeExtent);
        allocator.ValidateInvariants();
    }

    [TestMethod]
    public void DifferentialAgainstWordBitmap()
    {
        const int capacity = 257;
        const int start = 728;
        var allocator = new ExpandedVmLogicalAllocator(start, start + capacity);
        var occupied = new bool[capacity];
        var allocations = new List<(int Address, int Words)>();
        var random = new Random(729);
        for (int i = 0; i < 20000; i++)
        {
            if (allocations.Count != 0 && random.Next(3) == 0)
            {
                int index = random.Next(allocations.Count);
                var item = allocations[index];
                allocator.Release(item.Address);
                Array.Fill(occupied, false, item.Address - start, item.Words);
                allocations.RemoveAt(index);
            }
            else
            {
                int words = random.Next(1, 40), expected = -1, run = 0;
                for (int j = 0; j < capacity; j++)
                {
                    run = occupied[j] ? 0 : run + 1;
                    if (run == words) { expected = start + j - words + 1; break; }
                }
                Assert.AreEqual(expected != -1, allocator.TryAllocate(words, out int actual));
                Assert.AreEqual(expected, actual);
                if (expected != -1)
                {
                    Array.Fill(occupied, true, actual - start, words);
                    allocations.Add((actual, words));
                }
            }
            Assert.AreEqual(occupied.Count(x => x), allocator.LiveWords);
            int largest = 0, current = 0;
            foreach (bool used in occupied)
            {
                current = used ? 0 : current + 1;
                largest = Math.Max(largest, current);
            }
            Assert.AreEqual(largest, allocator.LargestFreeExtent);
            allocator.ValidateInvariants();
        }
        foreach (var item in allocations) allocator.Release(item.Address);
        Assert.AreEqual(capacity, allocator.LargestFreeExtent);
        allocator.ValidateInvariants();
    }

    [TestMethod]
    public void EmptyRangeAndInvalidRequests()
    {
        var allocator = new ExpandedVmLogicalAllocator(729, 729);
        Assert.IsFalse(allocator.TryAllocate(1, out _));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => allocator.TryAllocate(0, out _));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => allocator.TryAllocate(-1, out _));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpandedVmLogicalAllocator(-1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpandedVmLogicalAllocator(10, 9));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpandedVmLogicalAllocator(0, 387420490));
        allocator.ValidateInvariants();
    }
}
