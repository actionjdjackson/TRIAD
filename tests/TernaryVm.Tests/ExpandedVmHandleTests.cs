using Triad.TernaryVm;
using Triad.TernaryAlu;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm handle behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmHandleTests
{
    /// <summary>Verifies codec boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CodecBoundaries()
    {
        foreach (int id in new[] {0, 1, 265720, 265721, 531440})
        foreach (int generation in new[] {1, 7174453, 7174454, 14348906})
        {
            var handle = new ExpandedVmHandle(id, generation);
            Assert.AreEqual(handle, ExpandedVmHandle.Unpack(handle.Pack()));
            Assert.AreEqual(27, handle.Pack().Width);
        }
        var nil = default(ExpandedVmHandle);
        Assert.AreEqual(nil, ExpandedVmHandle.Unpack(nil.Pack()));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpandedVmHandle(1, 0).Pack());
        Assert.ThrowsExactly<ArgumentException>(() => ExpandedVmHandle.Unpack(TritNumber.Parse("0")));
    }
    /// <summary>Verifies reuse and bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ReuseAndBounds()
    {
        var allocator = new ExpandedVmHandleAllocator(728, 740);
        Assert.IsTrue(allocator.TryAllocate(5, out var a));
        Assert.AreEqual(732, allocator.Resolve(a, 4));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => allocator.Resolve(a, 4, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => allocator.Resolve(a, int.MaxValue));
        allocator.Release(a);
        Assert.IsTrue(allocator.TryAllocate(5, out var b));
        Assert.AreEqual(a.Identifier, b.Identifier);
        Assert.AreEqual(a.Generation + 1, b.Generation);
        Assert.AreEqual(728, allocator.Resolve(b, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => allocator.Resolve(a, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => allocator.Release(a));
        Assert.ThrowsExactly<InvalidOperationException>(() => allocator.Resolve(default, 0));
    }
    /// <summary>Verifies batch plan excludes retired identifiers and does not consume reusable generation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void BatchPlanExcludesRetiredIdentifiersAndDoesNotConsumeReusableGeneration()
    {
        var allocator = new ExpandedVmHandleAllocator(0, 100, 3, 2);
        Assert.IsTrue(allocator.TryAllocate(5, out var first));
        allocator.Release(first);
        Assert.IsTrue(allocator.TryAllocate(5, out var last));
        allocator.Release(last); // identifier zero retired
        Assert.AreEqual(1, allocator.RetiredCount);
        Assert.IsTrue(allocator.TryAllocate(5, out var reusable));
        allocator.Release(reusable);
        Assert.IsFalse(allocator.TryPlanAllocations(new[] {1, 1, 1}, out var failed));
        Assert.IsEmpty(failed);
        Assert.IsTrue(allocator.TryPlanAllocations(new[] {5, 5}, out var plan));
        CollectionAssert.AreEqual(new[] {0, 5}, plan);
        Assert.AreEqual(0, allocator.LiveCount);
        Assert.IsTrue(allocator.TryAllocate(5, out var next));
        Assert.AreEqual(new ExpandedVmHandle(reusable.Identifier, reusable.Generation + 1), next);
        Assert.IsTrue(allocator.TryAllocate(5, out var fresh));
        Assert.AreEqual(new ExpandedVmHandle(2, 1), fresh);
        Assert.AreEqual(plan[0], allocator.Resolve(next, 0));
        Assert.AreEqual(plan[1], allocator.Resolve(fresh, 0));
        allocator.ValidateInvariants();
    }
    /// <summary>Verifies retirement and failure atomicity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RetirementAndFailureAtomicity()
    {
        var allocator = new ExpandedVmHandleAllocator(0, 10, 1, 2);
        Assert.IsFalse(allocator.TryAllocate(11, out _));
        Assert.IsTrue(allocator.TryAllocate(3, out var a));
        Assert.AreEqual(1, a.Generation);
        Assert.IsFalse(allocator.TryAllocate(1, out _));
        Assert.AreEqual(3, allocator.LiveWords);
        allocator.Release(a);
        Assert.IsTrue(allocator.TryAllocate(10, out var b));
        Assert.AreEqual(2, b.Generation);
        allocator.Release(b);
        Assert.AreEqual(1, allocator.RetiredCount);
        Assert.IsFalse(allocator.TryAllocate(1, out _));
        Assert.AreEqual(0, allocator.LiveWords);
        Assert.AreEqual(0, allocator.LiveCount);
    }
}
