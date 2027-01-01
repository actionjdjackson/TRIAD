using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array copy behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed partial class ExpandedVmManagedStringArrayCopyTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="reference">The reference the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber reference) => ExpandedVmHandle.Unpack(reference);
    /// <summary>Verifies count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="reference">The reference the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Count(ExpandedVmHeap heap, TritNumber reference) => ToInt64(heap.Read(H(reference), 0));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies string behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber String(ExpandedVmHeap heap, string text)
    {
        Assert.IsNull(heap.CreateString(Utf9TEncoding.Instance.Encode(text), out var s));
        return s;
    }
    /// <summary>Verifies array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedCapacity">The fixed capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Array(ExpandedVmHeap heap, int length, int capacity, bool fixedCapacity = false)
    {
        Assert.IsNull(heap.CreateManagedStringArray(length, capacity, fixedCapacity, out var a));
        return a;
    }
    /// <summary>Verifies size behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedCapacity">The fixed capacity the scenario value supplied by this test or contract helper.</param>
    
    private static void Size(ExpandedVmHeap heap, TritNumber a, int length, int capacity, bool fixedCapacity = false)
    {
        Assert.IsNull(heap.ManagedStringArraySize(a, out int actualLength, out int actualCapacity));
        Assert.AreEqual(length, actualLength);
        Assert.AreEqual(capacity, actualCapacity);
        Assert.AreEqual(fixedCapacity ? -82L : 82L, ToInt64(heap.Read(H(a), 3)));
        Assert.IsTrue(heap.TryGetLiveHandle(a, out var handle, out int words));
        Assert.AreEqual(H(a), handle);
        Assert.AreEqual(capacity + 4, words);
    }
    /// <summary>Verifies slots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario values supplied by this test or contract helper.</param>
    
    private static void Slots(ExpandedVmHeap heap, TritNumber a, params TritNumber[] expected)
    {
        for (int i = 0; i < expected.Length; i++)
            Assert.AreEqual(expected[i], heap.Read(H(a), 4 + i));
    }
    /// <summary>Verifies release array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    
    private static void ReleaseArray(ExpandedVmHeap heap, TritNumber a) =>
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
    /// <summary>Verifies release string behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
    
    private static void ReleaseString(ExpandedVmHeap heap, TritNumber s) =>
        Assert.IsNull(heap.StringReference(s, -1));
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    
    private static void Reclaimed(ExpandedVmHeap heap)
    {
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies limited behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="frames">The frames the scenario value supplied by this test or contract helper.</param>
    /// <param name="memory">The memory the value produced by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHeap Limited(int pages, int frames, out ExpandedVmMemory memory)
    {
        memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, (pages + 1) * Page,
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
        for (int i = 1; i <= ExpandedVmMemoryProfile.FrameCount - frames; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.AreEqual(frames, heap.FreeFrames);
        return heap;
    }
    /// <summary>Verifies explicit shallow copy preserves policy and capacity but not identity or parent count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitShallowCopyPreservesPolicyAndCapacityButNotIdentityOrParentCount()
    {
        foreach (bool fixedCapacity in new[] {false, true})
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var a = Array(heap, 3, 5, fixedCapacity);
            var x = String(heap, "A😀");
            var y = String(heap, "B");
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
            Assert.IsNull(heap.StoreManagedStringElement(a, 2, x));
            Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
            // A diagnostic dirty spare word is not a live child edge.
            heap.Write(H(a), 7, y);
            int before = heap.LiveWords;
            Assert.IsNull(heap.CopyManagedStringArray(a, out var b));
            Assert.AreNotEqual(a, b);
            Assert.AreEqual(before + 9, heap.LiveWords);
            Assert.AreEqual(4, heap.LiveCount); // two parents, two strings
            Assert.AreEqual(2L, Count(heap, a));
            Assert.AreEqual(1L, Count(heap, b));
            Assert.AreEqual(5L, Count(heap, x));
            Assert.AreEqual(1L, Count(heap, y));
            Size(heap, b, 3, 5, fixedCapacity);
            Slots(heap, b, x, Zero, x, Zero, Zero);
            Assert.AreEqual(1, heap.ManagedStringArrayCopyScratchPeakEntries);
            Assert.AreEqual(0, heap.ManagedStringArrayScratchPeakEntries);

            Assert.IsNull(heap.StoreManagedStringElement(b, 0, y));
            Slots(heap, a, x, Zero, x, y);
            Slots(heap, b, y, Zero, x);
            Assert.AreEqual(4L, Count(heap, x));
            Assert.AreEqual(2L, Count(heap, y));
            ReleaseString(heap, x);
            ReleaseString(heap, y);
            ReleaseArray(heap, a);
            ReleaseArray(heap, a);
            Assert.AreEqual(1L, Count(heap, x));
            Assert.AreEqual(1L, Count(heap, y));
            Assert.IsNull(heap.StringAt(x, 1, out int scalar));
            Assert.AreEqual(0x1F600, scalar);
            ReleaseArray(heap, b);
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies empty copies and boundary slices always have independent array identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyCopiesAndBoundarySlicesAlwaysHaveIndependentArrayIdentity()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 0, 0, fixedCapacity: true);
        Assert.IsNull(heap.CopyManagedStringArray(a, out var b));
        Assert.IsNull(heap.SliceManagedStringArray(a, 0, 0, out var c));
        Assert.IsNull(heap.ConcatManagedStringArrays(a, b, out var d));
        Assert.HasCount(4, new[] {a, b, c, d}.Distinct().ToArray());
        foreach (var v in new[] {a, b, c, d})
        {
            Assert.AreNotEqual(Zero, v);
            Assert.AreEqual(1L, Count(heap, v));
            Size(heap, v, 0, 0, v.Equals(a) || v.Equals(b));
        }
        Assert.AreEqual(16, heap.LiveWords);
        Assert.AreEqual(0, heap.ManagedStringArrayCopyScratchPeakEntries);
        foreach (var v in new[] {a, b, c, d}) ReleaseArray(heap, v);
        Reclaimed(heap);
    }
    /// <summary>Verifies sparse slice across pages copies selected slots and no spare capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SparseSliceAcrossPagesCopiesSelectedSlotsAndNoSpareCapacity()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 3 * Page, 4 * Page, fixedCapacity: true);
        var x = String(heap, "X");
        var y = String(heap, "Y");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, y));
        Assert.IsNull(heap.StoreManagedStringElement(a, Page - 5, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 2 * Page + 1, x));
        // Between the copied string slots are demand-zero and live zero
        // spans; the prefix y and all unused capacity must be ignored.
        Assert.IsNull(heap.SliceManagedStringArray(a, Page - 5, Page + 7, out var b));
        Size(heap, b, Page + 7, Page + 7);
        Assert.AreEqual(1L, Count(heap, b));
        Assert.AreEqual(x, heap.Read(H(b), 4));
        Assert.AreEqual(x, heap.Read(H(b), Page + 10));
        Assert.AreEqual(Zero, heap.Read(H(b), 5));
        Assert.AreEqual(Zero, heap.Read(H(b), Page + 9));
        Assert.AreEqual(5L, Count(heap, x));
        Assert.AreEqual(2L, Count(heap, y));
        Assert.AreEqual(1, heap.ManagedStringArrayCopyScratchPeakEntries);
        Assert.IsNull(heap.SliceManagedStringArray(a, 3 * Page, 0, out var empty));
        Size(heap, empty, 0, 0);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        ReleaseArray(heap, a);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringReference(y, 0));
        Assert.AreEqual(2L, Count(heap, x));
        ReleaseArray(heap, b);
        ReleaseArray(heap, empty);
        Reclaimed(heap);
    }
    /// <summary>Verifies concat preserves order and aggregates shared children across both spans and self concat behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConcatPreservesOrderAndAggregatesSharedChildrenAcrossBothSpansAndSelfConcat()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var b = Array(heap, 2, 5);
        var a = Array(heap, 3, 4, fixedCapacity: true);
        var x = String(heap, "X");
        var y = String(heap, "Y");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 2, y));
        Assert.IsNull(heap.StoreManagedStringElement(b, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(b, 1, x));
        Assert.IsNull(heap.ConcatManagedStringArrays(a, b, out var c));
        Assert.IsNull(heap.ConcatManagedStringArrays(c, c, out var d));
        Size(heap, c, 5, 5);
        Size(heap, d, 10, 10);
        Slots(heap, c, x, Zero, y, x, x);
        Slots(heap, d, x, Zero, y, x, x, x, Zero, y, x, x);
        Assert.AreEqual(13L, Count(heap, x)); // owner + 3 + 3 + 6
        Assert.AreEqual(5L, Count(heap, y)); // owner + 1 + 1 + 2
        Assert.AreEqual(2, heap.ManagedStringArrayCopyScratchPeakEntries);
        ReleaseArray(heap, c);
        ReleaseArray(heap, a);
        ReleaseArray(heap, b);
        Assert.AreEqual(7L, Count(heap, x));
        Assert.AreEqual(3L, Count(heap, y));
        ReleaseArray(heap, d);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        Reclaimed(heap);
    }
    /// <summary>Verifies aggregate retain overflow rejects without other retains or consuming identifier behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AggregateRetainOverflowRejectsWithoutOtherRetainsOrConsumingIdentifier()
    {
        var heap = new ExpandedVmHeap(identifierCount: 4, generationLimit: 1, enableStringOwnership: true);
        var a = Array(heap, 3, 3);
        var x = String(heap, "X");
        var y = String(heap, "Y");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 1, y));
        Assert.IsNull(heap.StoreManagedStringElement(a, 2, y));
        long maximum = ExpandedVmOwnershipWord.MaximumCount;
        heap.Write(H(y), 0, FromInt64(maximum - 1));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.CopyManagedStringArray(a, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.SliceManagedStringArray(a, 1, 2, out failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.ConcatManagedStringArrays(a, a, out failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(2L, Count(heap, x));
        Assert.AreEqual(maximum - 1, Count(heap, y));
        Slots(heap, a, x, y, y);
        Assert.AreEqual(2, heap.ManagedStringArrayCopyScratchPeakEntries);
        // Exactly one extra edge remains admissible. The identifier is
        // still in generation one, and max is a legal positive live count.
        Assert.IsNull(heap.SliceManagedStringArray(a, 1, 1, out var b));
        Assert.AreEqual(new ExpandedVmHandle(3, 1), H(b));
        Assert.AreEqual(maximum, Count(heap, y));
        heap.Write(H(y), 0, FromInt64(4)); // restore actual obligations
        ReleaseArray(heap, b);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        Reclaimed(heap);
    }
    /// <summary>Verifies invalid parents children and full width slice bounds reject before publishing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidParentsChildrenAndFullWidthSliceBoundsRejectBeforePublishing()
    {
        var legacy = new ExpandedVmHeap();
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, legacy.CopyManagedStringArray(Zero, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, legacy.SliceManagedStringArray(Zero, 0, 0, out _));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, legacy.ConcatManagedStringArrays(Zero, Zero, out _));

        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 2, 3);
        var x = String(heap, "X");
        var stale = String(heap, "old");
        ReleaseString(heap, stale);
        Assert.IsTrue(heap.TryAllocate(5, out var raw));
        heap.Write(raw, 0, FromInt64(1));
        heap.Write(raw, 3, FromInt64(83));
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        var before = State(heap);
        foreach (var (bad, expected) in new[]
            {(Zero, TernaryVmTrap.MemoryBounds), (stale, TernaryVmTrap.MemoryBounds),
             (x, TernaryVmTrap.BufferTypeMismatch), (raw.Pack(), TernaryVmTrap.BufferTypeMismatch)})
        {
            Assert.AreEqual(expected, heap.CopyManagedStringArray(bad, out failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(expected, heap.ConcatManagedStringArrays(a, bad, out failed));
            Assert.AreEqual(Zero, failed);
        }

        foreach (var (start, length) in new[]
            {(-1L, 0L), (0L, -1L), (3L, 0L), (2L, 1L), (4294967296L, 0L), (1L, long.MaxValue)})
        {
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.SliceManagedStringArray(a, start, length, out failed));
            Assert.AreEqual(Zero, failed);
        }
        foreach (var (bad, expected) in new[]
            {(stale, TernaryVmTrap.MemoryBounds), (raw.Pack(), TernaryVmTrap.BufferTypeMismatch),
             (a, TernaryVmTrap.BufferTypeMismatch)})
        {
            heap.Write(H(a), 5, bad);
            Assert.AreEqual(expected, heap.CopyManagedStringArray(a, out failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(expected, heap.SliceManagedStringArray(a, 1, 1, out failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(expected, heap.ConcatManagedStringArrays(a, a, out failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(2L, Count(heap, x));
            Slots(heap, a, x, bad);
            Assert.AreEqual(before, State(heap));
        }
        heap.Write(H(a), 5, Zero);
        heap.Write(H(x), 0, Zero);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.CopyManagedStringArray(a, out failed));
        Assert.AreEqual(Zero, failed);
        heap.Write(H(x), 0, FromInt64(2));
        heap.Write(H(a), 2, FromInt64(4294967299L));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.SliceManagedStringArray(a, 0, 0, out failed));
        Assert.AreEqual(Zero, failed);
        heap.Write(H(a), 2, FromInt64(3));
        Assert.AreEqual(before, State(heap));
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        heap.Release(raw);
        Reclaimed(heap);
    }
    /// <summary>Verifies logical and identifier exhaustion reject without retaining any children behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalAndIdentifierExhaustionRejectWithoutRetainingAnyChildren()
    {
        foreach (var (limit, identifiers) in new[] {(14, 3), (Page, 2)})
        {
            var heap = new ExpandedVmHeap(0, limit, identifiers, 1, enableStringOwnership: true);
            var a = Array(heap, 1, 1);
            var x = String(heap, "X");
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CopyManagedStringArray(a, out var failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.SliceManagedStringArray(a, 0, 1, out failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ConcatManagedStringArrays(a, a, out failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(2L, Count(heap, x));
            Slots(heap, a, x);
            if (identifiers == 3)
            {
                // Four logical words remain; the rejected five-word copy
                // did not consume the last identifier or the free extent.
                Assert.IsNull(heap.SliceManagedStringArray(a, 1, 0, out var empty));
                Assert.AreEqual(new ExpandedVmHandle(2, 1), H(empty));
                ReleaseArray(heap, empty);
            }
            ReleaseArray(heap, a);
            ReleaseString(heap, x);
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies cold destination payload failure does not retain but zero slice needs no frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ColdDestinationPayloadFailureDoesNotRetainButZeroSliceNeedsNoFrame()
    {
        var heap = Limited(5, 2, out var memory);
        var a = Array(heap, Page, Page);
        var x = String(heap, "X");
        Assert.IsNull(heap.StoreManagedStringElement(a, Page - 4, x));
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(0, heap.FreeFrames);
        var before = State(heap);

        // Source [0,733), child [733,738). Destination header fits in
        // resident page 1, while the copied nonzero slot lands on page 2.
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CopyManagedStringArray(a, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(2L, Count(heap, x));
        Assert.AreEqual(x, heap.Read(H(a), Page));
        Assert.AreEqual(1, heap.ManagedStringArrayCopyScratchPeakEntries);
        // No nonzero payload within [0,725); copy its zeros without
        // allocating the destination's second (cold) page.
        Assert.IsNull(heap.SliceManagedStringArray(a, 0, Page - 4, out var emptySlots));
        Assert.AreEqual(new ExpandedVmHandle(2, 1), H(emptySlots));
        Size(heap, emptySlots, Page - 4, Page - 4);
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(2 * Page).State);
        Assert.AreEqual(Zero, heap.Read(H(emptySlots), Page - 1));
        ReleaseArray(heap, emptySlots);
        Assert.AreEqual(before, State(heap));

        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.CopyManagedStringArray(a, out var b));
        Assert.AreEqual(new ExpandedVmHandle(2, 2), H(b));
        Assert.AreEqual(3L, Count(heap, x));
        Assert.AreEqual(x, heap.Read(H(b), Page));
        Assert.AreEqual(ExpandedVmPageState.Resident, memory.Lookup(2 * Page).State);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        Assert.AreEqual(1L, Count(heap, x));
        ReleaseArray(heap, b);
        Reclaimed(heap);
    }
    /// <summary>Verifies empty copy preflights split header and never issues generation on rejection behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyCopyPreflightsSplitHeaderAndNeverIssuesGenerationOnRejection()
    {
        var heap = Limited(3, 1, out var memory);
        var a = Array(heap, 0, 0);
        Assert.IsTrue(heap.TryAllocate(Page - 7, out var filler));
        // Parent four words + filler puts first free address at Page-3.
        // Count at Page-3 and tag at Page straddle the page boundary.
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CopyManagedStringArray(a, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.CopyManagedStringArray(a, out var b));
        Assert.AreEqual(new ExpandedVmHandle(2, 1), H(b));
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(1L, Count(heap, b));
        ReleaseArray(heap, a);
        heap.Release(filler);
        ReleaseArray(heap, b);
        Reclaimed(heap);
    }
    /// <summary>Verifies deterministic copy slice concat trace matches independent lists and edge counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeterministicCopySliceConcatTraceMatchesIndependentListsAndEdgeCounts()
    {
        foreach (bool profile in new[] {false, true})
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            if (profile) heap.GrowthMetrics = new();
            var strings = new[] {Zero, String(heap, "A"), String(heap, "😀"), String(heap, "C")};
            var rng = new Random(62028);
            for (int step = 0; step < 100; step++)
            {
                int n = rng.Next(0, 12);
                var model = Enumerable.Range(0, n).Select(_ => rng.Next(strings.Length)).ToArray();
                bool fixedCapacity = step % 2 == 0;
                var source = Array(heap, n, n + 3, fixedCapacity);
                for (int i = 0; i < n; i++)
                    Assert.IsNull(heap.StoreManagedStringElement(source, i, strings[model[i]]));
                int start = rng.Next(n + 1), count = rng.Next(n - start + 1);
                int[] selected = model.Skip(start).Take(count).ToArray();
                Assert.IsNull(heap.CopyManagedStringArray(source, out var copy));
                Assert.IsNull(heap.SliceManagedStringArray(source, start, count, out var slice));
                Assert.IsNull(heap.ConcatManagedStringArrays(copy, slice, out var concat));
                int[] combined = model.Concat(selected).ToArray();
                Size(heap, copy, n, n + 3, fixedCapacity);
                Size(heap, slice, count, count);
                Size(heap, concat, combined.Length, combined.Length);
                Slots(heap, source, model.Select(v => strings[v]).ToArray());
                Slots(heap, copy, model.Select(v => strings[v]).ToArray());
                Slots(heap, slice, selected.Select(v => strings[v]).ToArray());
                Slots(heap, concat, combined.Select(v => strings[v]).ToArray());
                for (int i = 1; i < strings.Length; i++)
                    Assert.AreEqual(1L + 2L * model.Count(v => v == i) + selected.Count(v => v == i)
                        + combined.Count(v => v == i), Count(heap, strings[i]));
                ReleaseArray(heap, source);
                ReleaseArray(heap, slice);
                ReleaseArray(heap, copy);
                for (int i = 1; i < strings.Length; i++)
                    Assert.AreEqual(1L + combined.Count(v => v == i), Count(heap, strings[i]));
                ReleaseArray(heap, concat);
                for (int i = 1; i < strings.Length; i++)
                    Assert.AreEqual(1L, Count(heap, strings[i]));
                heap.ValidateAllocationInvariants();
            }
            foreach (var s in strings) ReleaseString(heap, s);
            Reclaimed(heap);
            if (heap.GrowthMetrics is { } metrics)
            {
                Assert.AreEqual(0L, metrics.Requests);
                Assert.AreEqual(0L, metrics.Relocations);
                Assert.IsGreaterThan(0, metrics.PeakLogicalHeapWords);
            }
        }
    }
}
