using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array copy behavior and validates the documented test or verification contract.</summary>

public sealed partial class ExpandedVmManagedStringArrayCopyTests
{
    /// <summary>Verifies sharing baseline alias follows growth while eager snapshot keeps its children behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SharingBaselineAliasFollowsGrowthWhileEagerSnapshotKeepsItsChildren()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 2, 2);
        var child = String(heap, "A");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, child));
        Assert.IsNull(heap.StoreManagedStringElement(a, 1, child));
        ReleaseString(heap, child);
        var alias = a;
        Assert.IsNull(heap.ManagedObjectReference(alias, 1));
        Assert.AreEqual(2L, Count(heap, a));
        Assert.AreEqual(2L, Count(heap, child));
        Assert.IsNull(heap.CopyManagedStringArray(a, out var saved));
        Assert.AreEqual(4L, Count(heap, child));

        Assert.IsNull(heap.ReserveManagedStringArray(alias, 5));
        Assert.IsNull(heap.StoreManagedStringElement(alias, 0, Zero));
        Assert.IsNull(heap.PushManyManagedStrings(a, alias, 2));
        Size(heap, alias, 4, 5);
        Slots(heap, a, Zero, child, Zero, child);
        Size(heap, saved, 2, 2);
        Slots(heap, saved, child, child);
        Assert.AreEqual(4L, Count(heap, child));

        Assert.IsNull(heap.PopManagedStringElement(alias, out var removed));
        Assert.AreEqual(child, removed);
        Size(heap, a, 3, 5);
        Assert.AreEqual(4L, Count(heap, child));
        ReleaseString(heap, removed);

        // Rebind only a. Its former alias still owns the grown array.
        Assert.IsNull(heap.ManagedObjectReference(saved, 1));
        ReleaseArray(heap, a);
        a = saved;
        Size(heap, a, 2, 2);
        Size(heap, alias, 3, 5);
        Assert.AreEqual(3L, Count(heap, child));
        ReleaseArray(heap, a);
        ReleaseArray(heap, alias);
        Assert.AreEqual(2L, Count(heap, child));
        ReleaseArray(heap, saved);
        Reclaimed(heap);
    }
    /// <summary>Verifies sharing baseline one page can retain an alias but cannot copy the full parent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharingBaselineOnePageCanRetainAnAliasButCannotCopyTheFullParent()
    {
        var heap = new ExpandedVmHeap(endExclusive: Page, enableStringOwnership: true);
        var a = Array(heap, 1, Page - 4);
        Assert.IsNull(heap.ManagedObjectReference(a, 1));
        var before = State(heap);
        Assert.AreEqual(Page, heap.LiveWords);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CopyManagedStringArray(a, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(2L, Count(heap, a));
        Size(heap, a, 1, Page - 4);
        ReleaseArray(heap, a);
        ReleaseArray(heap, a);
        Reclaimed(heap);
    }
}
