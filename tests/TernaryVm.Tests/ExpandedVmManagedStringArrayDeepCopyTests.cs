using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array copy behavior and validates the documented test or verification contract.</summary>

public sealed partial class ExpandedVmManagedStringArrayCopyTests
{
    /// <summary>Verifies deep copy preserves topology but not source identities or counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DeepCopyPreservesTopologyButNotSourceIdentitiesOrCounts()
    {
        foreach (bool profile in new[] {false, true})
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            if (profile) heap.GrowthMetrics = new();
            var a = Array(heap, 5, 7, fixedCapacity: true);
            var x = String(heap, "A😀");
            var y = String(heap, "A😀"); // equal content, different identity
            Slots(heap, a, Zero, Zero, Zero, Zero, Zero);
            foreach (int index in new[] {0, 2, 4})
                Assert.IsNull(heap.StoreManagedStringElement(a, index, x));
            Assert.IsNull(heap.StoreManagedStringElement(a, 1, y));
            Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
            heap.Write(H(a), 9, x); // diagnostic dirty spare, not an edge
            int beforeWords = heap.LiveWords;
            Assert.IsTrue(heap.TryGetLiveHandle(x, out _, out int xWords));
            Assert.IsTrue(heap.TryGetLiveHandle(y, out _, out int yWords));

            Assert.IsNull(heap.DeepCopyManagedStringArray(a, out var b));
            Size(heap, b, 5, 7, true);
            Assert.AreNotEqual(a, b);
            var xx = heap.Read(H(b), 4);
            var yy = heap.Read(H(b), 5);
            foreach (var original in new[] {Zero, x, y})
            {
                Assert.AreNotEqual(original, xx);
                Assert.AreNotEqual(original, yy);
            }
            Assert.AreNotEqual(xx, yy);
            Slots(heap, b, xx, yy, xx, Zero, xx, Zero, Zero);
            Assert.AreEqual(3L, Count(heap, xx));
            Assert.AreEqual(1L, Count(heap, yy));
            Assert.AreEqual(1L, Count(heap, b));
            Assert.AreEqual(2L, Count(heap, a));
            Assert.AreEqual(4L, Count(heap, x));
            Assert.AreEqual(2L, Count(heap, y));
            Assert.AreEqual(beforeWords + 11 + xWords + yWords, heap.LiveWords);
            Assert.AreEqual(6, heap.LiveCount);
            Assert.IsNull(heap.StringCompare(x, xx, out int cmp));
            Assert.AreEqual(0, cmp);
            Assert.IsNull(heap.StringCompare(y, yy, out cmp));
            Assert.AreEqual(0, cmp);

            ReleaseArray(heap, a);
            ReleaseArray(heap, a);
            ReleaseString(heap, x);
            ReleaseString(heap, y);
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ValidateStringReference(x));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ValidateStringReference(y));
            Assert.IsNull(heap.StringAt(xx, 1, out int scalar));
            Assert.AreEqual(0x1F600, scalar);
            Assert.IsNull(heap.StringAt(yy, 0, out scalar));
            Assert.AreEqual((int)'A', scalar);
            ReleaseArray(heap, b);
            Reclaimed(heap);
            if (heap.GrowthMetrics is { } metrics)
            {
                Assert.AreEqual(0L, metrics.Requests);
                Assert.AreEqual(0L, metrics.Relocations);
            }
        }
    }
    /// <summary>Verifies deep copy empty and sparse parent does not materialize spare pages behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyEmptyAndSparseParentDoesNotMaterializeSparePages()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 0, 0, true);
        Assert.IsNull(heap.DeepCopyManagedStringArray(a, out var b));
        Size(heap, b, 0, 0, true);
        Assert.AreNotEqual(a, b);
        ReleaseArray(heap, a);
        ReleaseArray(heap, b);
        Reclaimed(heap);

        a = Array(heap, 2 * Page, 4 * Page);
        var x = String(heap, "X");
        Assert.IsNull(heap.StoreManagedStringElement(a, Page + 2, x));
        int before = heap.ResidentPages;
        Assert.IsNull(heap.DeepCopyManagedStringArray(a, out b));
        Size(heap, b, 2 * Page, 4 * Page);
        var clone = heap.Read(H(b), 4 + Page + 2);
        Assert.AreNotEqual(x, clone);
        Assert.AreNotEqual(Zero, clone);
        Assert.AreEqual(Zero, heap.Read(H(b), 4 + 2 * Page - 1));
        Assert.AreEqual(Zero, heap.Read(H(b), 4 + 4 * Page - 1));
        Assert.AreEqual(2L, Count(heap, x));
        Assert.AreEqual(1L, Count(heap, clone));
        Assert.AreEqual(2, heap.ResidentPages - before);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        ReleaseArray(heap, b);
        Reclaimed(heap);
    }
    /// <summary>Verifies deep copy failure after parent would fit consumes no identifier or extent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyFailureAfterParentWouldFitConsumesNoIdentifierOrExtent()
    {
        foreach (var (limit, identifiers) in new[] {(17, 4), (Page, 3)})
        {
            var heap = new ExpandedVmHeap(0, limit, identifiers, 1, enableStringOwnership: true);
            var a = Array(heap, 1, 1);
            var x = String(heap, "X");
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.DeepCopyManagedStringArray(a, out var failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(2L, Count(heap, x));
            Slots(heap, a, x);
            // The first allocation by itself was feasible. Its generation
            // must still be one even with a generation limit of one.
            Assert.IsNull(heap.CopyManagedStringArray(a, out var shallow));
            Assert.AreEqual(new ExpandedVmHandle(2, 1), H(shallow));
            ReleaseArray(heap, shallow);
            ReleaseArray(heap, a);
            ReleaseString(heap, x);
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies deep copy preflights cold child pages and deduplicates shared destination page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyPreflightsColdChildPagesAndDeduplicatesSharedDestinationPage()
    {
        foreach (int remainingInPage in new[] {0, 5})
        {
            // Heap has one resident source page and no remaining frames.
            // For 0, cloned parent and child both need the same new page.
            // For 5, cloned parent fits the old page, but child does not.
            var heap = Limited(3, 1, out var memory);
            var a = Array(heap, 1, 1);
            var x = String(heap, "X");
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
            Assert.IsTrue(heap.TryAllocate(Page - remainingInPage - heap.LiveWords, out var filler));
            var before = State(heap);
            Assert.AreEqual(0, heap.FreeFrames);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.DeepCopyManagedStringArray(a, out var failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(2L, Count(heap, x));
            Slots(heap, a, x);
            memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
            Assert.IsNull(heap.DeepCopyManagedStringArray(a, out var b));
            Assert.AreEqual(new ExpandedVmHandle(3, 1), H(b));
            var clone = heap.Read(H(b), 4);
            Assert.AreEqual(new ExpandedVmHandle(4, 1), H(clone));
            Assert.AreEqual(1L, Count(heap, clone));
            Assert.AreEqual(0, heap.FreeFrames);
            ReleaseArray(heap, a);
            ReleaseString(heap, x);
            heap.Release(filler);
            ReleaseArray(heap, b);
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies deep copy zero packed text leaves cold payload demand zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyZeroPackedTextLeavesColdPayloadDemandZero()
    {
        var heap = Limited(4, 2, out var memory);
        var a = Array(heap, 1, 1);
        // UTF-9T's biased single-unit scalar 3280 encodes to nine zero trits.
        var x = String(heap, new string((char)3280, 3 * Page));
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.AreEqual(1, heap.ResidentPages);
        Assert.IsNull(heap.DeepCopyManagedStringArray(a, out var b));
        var clone = heap.Read(H(b), 4);
        Assert.AreNotEqual(x, clone);
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(2 * Page).State);
        Assert.IsNull(heap.StringAt(clone, 3 * Page - 1, out int scalar));
        Assert.AreEqual(3280, scalar);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        ReleaseArray(heap, b);
        Reclaimed(heap);
    }
    /// <summary>Verifies deep copy rejects fragmentation even when total free words suffice behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyRejectsFragmentationEvenWhenTotalFreeWordsSuffice()
    {
        var heap = new ExpandedVmHeap(0, 21, enableStringOwnership: true);
        Assert.IsTrue(heap.TryAllocate(4, out var hole));
        Assert.IsTrue(heap.TryAllocate(1, out var separator));
        var a = Array(heap, 1, 1);
        var x = String(heap, "X");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        heap.Release(hole);
        // Four free words at zero and six at fifteen: ten total, but
        // the parent consumes five of the six and the child cannot fit.
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.DeepCopyManagedStringArray(a, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(2L, Count(heap, x));
        Assert.IsNull(heap.CopyManagedStringArray(a, out var b));
        Assert.AreEqual(new ExpandedVmHandle(hole.Identifier, hole.Generation + 1), H(b));
        ReleaseArray(heap, b);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        heap.Release(separator);
        Reclaimed(heap);
    }
    /// <summary>Verifies deep copy first fit can place child before its new parent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyFirstFitCanPlaceChildBeforeItsNewParent()
    {
        // Initial hole is too small for the parent but exactly fits a child.
        // This exercises non-monotonic allocation addresses.
        var heap = new ExpandedVmHeap(0, 29, enableStringOwnership: true);
        Assert.IsTrue(heap.TryAllocate(5, out var hole));
        Assert.IsTrue(heap.TryAllocate(1, out var separator));
        var a = Array(heap, 1, 5); // 9 words at 6
        var x = String(heap, "X"); // 5 words at 15
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        heap.Release(hole);
        Assert.IsNull(heap.DeepCopyManagedStringArray(a, out var b)); // 9 words at 20
        Assert.AreEqual(new ExpandedVmHandle(hole.Identifier, hole.Generation + 1), H(b));
        var clone = heap.Read(H(b), 4); // 5 words at 0
        Assert.AreNotEqual(x, clone);
        Assert.AreEqual(1L, Count(heap, clone));
        Assert.AreEqual(29, heap.LiveWords);
        heap.ValidateAllocationInvariants();
        heap.Release(separator);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        ReleaseArray(heap, b);
        Reclaimed(heap);
    }
    /// <summary>Verifies deep copy validates later child payload before any allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyValidatesLaterChildPayloadBeforeAnyAllocation()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 2, 2);
        var x = String(heap, "X");
        var y = String(heap, "Y");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 1, y));
        Assert.IsTrue(heap.TryAllocate(5, out var raw));
        var payload = heap.Read(H(y), 4);
        // Make the descriptor invalid without changing its extent.
        heap.Write(H(y), 1, FromInt64(2));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.DeepCopyManagedStringArray(a, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        heap.Write(H(y), 1, FromInt64(1));
        // Keep the descriptor valid but put a nonzero unit in the
        // padding lane of this one-unit string.
        heap.Write(H(y), 4, FromInt64(ToInt64(payload) + 19683));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.DeepCopyManagedStringArray(a, out failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        heap.Write(H(y), 4, payload);
        heap.Write(H(a), 5, raw.Pack());
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.DeepCopyManagedStringArray(a, out failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        heap.Write(H(a), 5, y);
        Assert.AreEqual(2L, Count(heap, x));
        Assert.AreEqual(2L, Count(heap, y));
        Assert.IsNull(heap.DeepCopyManagedStringArray(a, out var b));
        Assert.AreEqual(new ExpandedVmHandle(4, 1), H(b));
        ReleaseArray(heap, b);
        heap.Release(raw);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        Reclaimed(heap);
    }
    /// <summary>Verifies deep copy does not retain even when source count is at maximum behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyDoesNotRetainEvenWhenSourceCountIsAtMaximum()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 2, 2);
        var x = String(heap, "X");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 1, x));
        long maximum = ExpandedVmOwnershipWord.MaximumCount;
        heap.Write(H(x), 0, FromInt64(maximum));
        Assert.IsNull(heap.DeepCopyManagedStringArray(a, out var b));
        var clone = heap.Read(H(b), 4);
        Slots(heap, b, clone, clone);
        Assert.AreEqual(2L, Count(heap, clone));
        Assert.AreEqual(maximum, Count(heap, x));
        heap.Write(H(x), 0, FromInt64(3));
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        ReleaseArray(heap, b);
        Reclaimed(heap);
    }
    /// <summary>Verifies deep copy rejects disabled null and stale parents behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyRejectsDisabledNullAndStaleParents()
    {
        var rawHeap = new ExpandedVmHeap();
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, rawHeap.DeepCopyManagedStringArray(Zero, out var failed));
        Assert.AreEqual(Zero, failed);
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.DeepCopyManagedStringArray(Zero, out failed));
        var a = Array(heap, 0, 0);
        ReleaseArray(heap, a);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.DeepCopyManagedStringArray(a, out failed));
        Assert.AreEqual(Zero, failed);
        var x = String(heap, "X");
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.DeepCopyManagedStringArray(x, out failed));
        Assert.AreEqual(Zero, failed);
        ReleaseString(heap, x);
        Reclaimed(heap);
    }
}
