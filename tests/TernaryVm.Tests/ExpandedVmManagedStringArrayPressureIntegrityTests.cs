using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

public sealed partial class ExpandedVmManagedStringArrayCopyTests
{
    private static void CheckPressureDetach(ExpandedVmHeap heap, TritNumber a, TritNumber b,
        TritNumber x, TritNumber y)
    {
        var storage = Backing(heap, a);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StoreArrayIdentity(a, 0, y));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(storage, Backing(heap, a));
        Assert.AreEqual(storage, Backing(heap, b));
        Assert.AreEqual(2L, Count(heap, storage));
        Assert.AreEqual(2L, Count(heap, x));
        Assert.AreEqual(1L, Count(heap, y));
        Slots(heap, storage, x);
        heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void SnapshotPressureIntegrityPhysicalFrameRetry()
    {
        var heap = Limited(4, 1, out var memory);
        var x = String(heap, "x");
        var y = String(heap, "y");
        var a = Identity(heap, 1, Page - 18);
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        var b = Snapshot(heap, a);
        Assert.AreEqual(Page, heap.LiveWords);
        Assert.AreEqual(0, heap.FreeFrames);
        CheckPressureDetach(heap, a, b, x, y);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, y));
        Assert.AreNotEqual(Backing(heap, a), Backing(heap, b));
        Slots(heap, Backing(heap, a), y);
        Slots(heap, Backing(heap, b), x);
        Drop(heap, a, b);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        Reclaimed(heap);
    }

    [TestMethod]
    public void SnapshotPressureIntegrityIdentifierRetry()
    {
        var heap = new ExpandedVmHeap(identifierCount: 6, enableStringOwnership: true);
        var x = String(heap, "x");
        var y = String(heap, "y");
        var a = Identity(heap, 1, 6);
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        var b = Snapshot(heap, a);
        Assert.IsTrue(heap.TryAllocate(1, out var filler));
        CheckPressureDetach(heap, a, b, x, y);
        heap.Release(filler);
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, y));
        Assert.AreEqual(new ExpandedVmHandle(filler.Identifier, filler.Generation + 1), H(Backing(heap, a)));
        Slots(heap, Backing(heap, a), y);
        Slots(heap, Backing(heap, b), x);
        Drop(heap, a, b);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        Reclaimed(heap);
    }

    [TestMethod]
    public void SnapshotPressureIntegrityFragmentationRetry()
    {
        var heap = new ExpandedVmHeap(endExclusive: 36, enableStringOwnership: true);
        Assert.IsTrue(heap.TryAllocate(5, out var first));
        Assert.IsTrue(heap.TryAllocate(1, out var separator));
        Assert.IsTrue(heap.TryAllocate(5, out var second));
        Assert.IsTrue(heap.TryAllocate(1, out var guard));
        var x = String(heap, "x");
        var y = String(heap, "y");
        var a = Identity(heap, 1, 6);
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        var b = Snapshot(heap, a);
        Assert.AreEqual(36, heap.LiveWords);
        heap.Release(first);
        heap.Release(second);
        Assert.AreEqual(26, heap.LiveWords);
        CheckPressureDetach(heap, a, b, x, y);
        heap.Release(separator);
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, y));
        Slots(heap, Backing(heap, a), y);
        Slots(heap, Backing(heap, b), x);
        Drop(heap, a, b);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        heap.Release(guard);
        Reclaimed(heap);
    }
}
