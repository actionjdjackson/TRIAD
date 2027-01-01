using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm handle relocation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmHandleRelocationTests
{
    /// <summary>Verifies last generation grows without another identifier behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LastGenerationGrowsWithoutAnotherIdentifier()
    {
        var allocator = new ExpandedVmHandleAllocator(728, 750, identifierCount: 1, generationLimit: 1);
        Assert.IsTrue(allocator.TryAllocate(4, out var handle));
        var alias = ExpandedVmHandle.Unpack(handle.Pack());
        Assert.IsTrue(allocator.TryRelocateForGrowth(handle, 7, plan =>
        {
            Assert.AreEqual(new ExpandedVmHandleAllocator.GrowthPlan(728, 4, 732, 7), plan);
            Assert.AreEqual(1, allocator.LiveCount);
            Assert.AreEqual(11, allocator.LiveWords);
            Assert.AreEqual(731, allocator.Resolve(alias, 3));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => allocator.Resolve(alias, 4));
            return true;
        }));
        allocator.ValidateInvariants();
        Assert.AreEqual(732, allocator.Resolve(alias, 0, 7));
        Assert.AreEqual(738, allocator.Resolve(handle, 6));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => allocator.Resolve(alias, 6, 2));
        Assert.AreEqual(7, allocator.LiveWords);
        Assert.AreEqual(0, allocator.RetiredCount);
        allocator.Release(alias);
        allocator.ValidateInvariants();
        Assert.AreEqual(0, allocator.LiveWords);
        Assert.AreEqual(1, allocator.RetiredCount);
        Assert.ThrowsExactly<InvalidOperationException>(() => allocator.Resolve(handle, 0));
        Assert.IsFalse(allocator.TryAllocate(1, out _));
    }
    /// <summary>Verifies rejection and exceptions restore first fit and generation sequence behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectionAndExceptionsRestoreFirstFitAndGenerationSequence()
    {
        var allocator = new ExpandedVmHandleAllocator(10, 25, identifierCount: 2);
        Assert.IsTrue(allocator.TryAllocate(5, out var a));
        Assert.IsFalse(allocator.TryRelocateForGrowth(a, 10, _ => false));
        allocator.ValidateInvariants();
        Assert.ThrowsExactly<OperationCanceledException>(() =>
            allocator.TryRelocateForGrowth(a, 10, _ => throw new OperationCanceledException()));
        allocator.ValidateInvariants();
        Assert.AreEqual(10, allocator.Resolve(a, 0, 5));
        Assert.AreEqual(5, allocator.LiveWords);
        Assert.AreEqual(1, allocator.LiveCount);
        Assert.IsTrue(allocator.TryAllocate(10, out var b));
        Assert.AreEqual(new ExpandedVmHandle(1, 1), b);
        Assert.AreEqual(15, allocator.Resolve(b, 0));
        allocator.ValidateInvariants();
    }
    /// <summary>Verifies fragmentation rejects before preparation and retry reuses coalesced space behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FragmentationRejectsBeforePreparationAndRetryReusesCoalescedSpace()
    {
        var allocator = new ExpandedVmHandleAllocator(0, 27);
        Assert.IsTrue(allocator.TryAllocate(6, out var a));
        Assert.IsTrue(allocator.TryAllocate(8, out var gap));
        Assert.IsTrue(allocator.TryAllocate(5, out var blocker));
        allocator.Release(gap);
        bool invoked = false;
        Assert.IsFalse(allocator.TryRelocateForGrowth(a, 9, _ => invoked = true));
        Assert.IsFalse(invoked);
        Assert.AreEqual(0, allocator.Resolve(a, 0, 6));
        Assert.AreEqual(14, allocator.Resolve(blocker, 0, 5));
        allocator.ValidateInvariants();
        allocator.Release(blocker);
        Assert.IsTrue(allocator.TryRelocateForGrowth(a, 9, _ => true));
        Assert.AreEqual(6, allocator.Resolve(a, 0, 9));
        Assert.IsTrue(allocator.TryAllocate(6, out var reused));
        Assert.AreEqual(0, allocator.Resolve(reused, 0));
        Assert.AreEqual(gap.Identifier, reused.Identifier);
        Assert.AreEqual(gap.Generation + 1, reused.Generation);
        allocator.ValidateInvariants();
    }
    /// <summary>Verifies stale handles and invalid sizes never reach preparation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleHandlesAndInvalidSizesNeverReachPreparation()
    {
        var allocator = new ExpandedVmHandleAllocator(0, 30);
        Assert.IsTrue(allocator.TryAllocate(3, out var stale));
        allocator.Release(stale);
        Assert.IsTrue(allocator.TryAllocate(3, out var current));
        bool invoked = false;
        foreach (var invalid in new[] { stale, default(ExpandedVmHandle) })
            Assert.ThrowsExactly<InvalidOperationException>(() =>
                allocator.TryRelocateForGrowth(invalid, 6, _ => invoked = true));
        foreach (int words in new[] { -1, 0, 2, 3 })
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                allocator.TryRelocateForGrowth(current, words, _ => invoked = true));
        Assert.IsFalse(allocator.TryRelocateForGrowth(current, int.MaxValue, _ => invoked = true));
        Assert.IsFalse(invoked);
        Assert.AreEqual(0, allocator.Resolve(current, 0, 3));
        allocator.ValidateInvariants();
    }
    /// <summary>Verifies preparation blocks nested mutations and repeated moves remain releasable behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PreparationBlocksNestedMutationsAndRepeatedMovesRemainReleasable()
    {
        var allocator = new ExpandedVmHandleAllocator(0, 128);
        Assert.IsTrue(allocator.TryAllocate(3, out var handle));
        for (int size = 4; size <= 40; size++)
        {
            int oldAddress = allocator.Resolve(handle, 0);
            Assert.IsTrue(allocator.TryRelocateForGrowth(handle, size, plan =>
            {
                Assert.AreEqual(oldAddress, plan.Source);
                Assert.AreEqual(size - 1, plan.SourceWords);
                Assert.ThrowsExactly<InvalidOperationException>(() => allocator.Release(handle));
                Assert.ThrowsExactly<InvalidOperationException>(() => allocator.TryAllocate(1, out _));
                Assert.ThrowsExactly<InvalidOperationException>(() =>
                    allocator.TryRelocateForGrowth(handle, size + 1, _ => true));
                return true;
            }));
            Assert.AreNotEqual(oldAddress, allocator.Resolve(handle, 0, size));
            Assert.AreEqual(size, allocator.LiveWords);
            allocator.ValidateInvariants();
        }
        allocator.Release(handle);
        Assert.IsTrue(allocator.TryAllocate(128, out var whole));
        Assert.AreEqual(0, allocator.Resolve(whole, 0, 128));
        allocator.ValidateInvariants();
    }
}
