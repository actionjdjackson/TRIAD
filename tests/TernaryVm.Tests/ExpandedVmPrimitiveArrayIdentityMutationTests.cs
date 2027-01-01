using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm primitive array identity mutation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmPrimitiveArrayIdentityMutationTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Backing(ExpandedVmHeap heap, TritNumber id) =>
        heap.Read(ExpandedVmHandle.Unpack(id), 1);
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber word) => ExpandedVmHandle.Unpack(word);
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages, heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Gets or sets the tags value used by the surrounding test scenario.</summary>
        private static IEnumerable<int> Tags => Enumerable.Range(1, 31).Append(81);
    /// <summary>Verifies scalar behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Scalar(int tag, int value)
    {
        if (tag is not (30 or 31)) return FromInt64(value);
        int e = tag == 30 ? 9 : 6;
        return TritNumber.Parse(new string('-', e) + FromInt64(value, 27 - e));
    }
    /// <summary>Verifies size behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    
    private static void Size(ExpandedVmHeap heap, TritNumber id, int tag, int length, int capacity)
    {
        Assert.IsNull(heap.PrimitiveArrayIdentitySize(id, tag, out int actualLength, out int actualCapacity));
        Assert.AreEqual(length, actualLength);
        Assert.AreEqual(capacity, actualCapacity);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies cell behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Cell(ExpandedVmHeap heap, TritNumber id, int tag, int index, TritNumber expected)
    {
        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(id, index, tag, out var result));
        Assert.AreEqual(expected, result);
    }
    /// <summary>Verifies drop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="ids">The ids the scenario values supplied by this test or contract helper.</param>
    
    private static void Drop(ExpandedVmHeap heap, params TritNumber[] ids)
    {
        foreach (var id in ids)
        {
            Assert.IsNull(heap.ArrayIdentityReference(id, -1));
            heap.ValidateAllocationInvariants();
        }
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
    }
    /// <summary>Verifies all registered scalar types reserve push pop clear and shrink with aliases and snapshots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllRegisteredScalarTypesReservePushPopClearAndShrinkWithAliasesAndSnapshots()
    {
        foreach (int tag in Tags)
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var one = Scalar(tag, 1);
            var zero = Scalar(tag, 0);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(0, 1, tag, false, out var a));
            Assert.IsNull(heap.ArrayIdentityReference(a, 1)); // alias
            var original = Backing(heap, a);
            Assert.IsNull(heap.PushPrimitiveArrayIdentity(a, tag, one));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var b));
            Assert.IsNull(heap.ReservePrimitiveArrayIdentity(a, 1, tag));
            Assert.AreEqual(original, Backing(heap, a));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.AppendPrimitiveArrayIdentity(a, tag, zero));
            Assert.IsNull(heap.ReservePrimitiveArrayIdentity(a, 3, tag));
            Assert.AreNotEqual(original, Backing(heap, a));
            Assert.AreEqual(original, Backing(heap, b));
            Size(heap, a, tag, 1, 3);
            Size(heap, b, tag, 1, 1);
            Cell(heap, a, tag, 0, one);
            Assert.IsNull(heap.AppendPrimitiveArrayIdentity(a, tag, zero));
            Assert.IsNull(heap.PopPrimitiveArrayIdentity(a, tag, out var value));
            Assert.AreEqual(zero, value);
            Assert.AreEqual(Zero, heap.Read(H(Backing(heap, a)), 5));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var c));
            var shared = Backing(heap, c);
            Assert.IsNull(heap.PopPrimitiveArrayIdentity(a, tag, out value));
            Assert.AreEqual(one, value);
            Assert.AreNotEqual(shared, Backing(heap, a));
            Size(heap, a, tag, 0, 3);
            Size(heap, c, tag, 1, 3);
            Cell(heap, c, tag, 0, one);
            var exclusive = Backing(heap, a);
            Assert.IsNull(heap.ClearPrimitiveArrayIdentity(a, tag));
            Assert.IsNull(heap.ShrinkPrimitiveArrayIdentity(a, tag));
            Assert.AreEqual(exclusive, Backing(heap, a));
            Size(heap, a, tag, 0, 0);
            Assert.IsNull(heap.PushPrimitiveArrayIdentity(a, tag, one));
            Assert.AreEqual(exclusive, Backing(heap, a));
            Size(heap, a, tag, 1, 1);
            Assert.IsNull(heap.ReservePrimitiveArrayIdentity(a, 4, tag));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var d));
            Assert.IsNull(heap.ShrinkPrimitiveArrayIdentity(a, tag));
            Size(heap, a, tag, 1, 1);
            Size(heap, d, tag, 1, 4);
            Assert.AreNotEqual(Backing(heap, a), Backing(heap, d));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(d, tag, out var e));
            Assert.IsNull(heap.ClearPrimitiveArrayIdentity(d, tag));
            Size(heap, d, tag, 0, 4);
            Size(heap, e, tag, 1, 4);
            Assert.AreNotEqual(Backing(heap, d), Backing(heap, e));
            Assert.IsNull(heap.ClearPrimitiveArrayIdentity(a, tag));
            Assert.IsNull(heap.AppendPrimitiveArrayIdentity(a, tag, zero));
            Cell(heap, a, tag, 0, zero);
            Cell(heap, b, tag, 0, one);
            Cell(heap, e, tag, 0, one);
            Drop(heap, a, a, b, c, d, e);
        }
    }
    /// <summary>Verifies adaptive primitive push uses existing growth candidates and detaches atomically behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePrimitivePushUsesExistingGrowthCandidatesAndDetachesAtomically()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, 12, false, out var a));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, 12, FromInt64(7)));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, 12, out var snapshot));
        var sharedBacking = Backing(heap, a);

        Assert.IsNull(heap.PushAdaptivePrimitiveArrayIdentity(a, 12, FromInt64(8)));

        Assert.AreNotEqual(sharedBacking, Backing(heap, a));
        Assert.AreEqual(sharedBacking, Backing(heap, snapshot));
        Size(heap, a, 12, 2, 3);
        Size(heap, snapshot, 12, 1, 1);
        Cell(heap, a, 12, 0, FromInt64(7));
        Cell(heap, a, 12, 1, FromInt64(8));
        Cell(heap, snapshot, 12, 0, FromInt64(7));
        Drop(heap, a, snapshot);
    }
    /// <summary>Verifies fixed capacity and invalid inputs do not detach behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedCapacityAndInvalidInputsDoNotDetach()
    {
        foreach (int tag in Tags)
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var one = Scalar(tag, 1);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, tag, true, out var a));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var b));
            var old = Backing(heap, a);
            var before = State(heap);
            Assert.IsNull(heap.ShrinkPrimitiveArrayIdentity(a, tag));
            Assert.IsNull(heap.ReservePrimitiveArrayIdentity(a, 1, tag));
            Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.ReservePrimitiveArrayIdentity(a, -1, tag));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.ReservePrimitiveArrayIdentity(a, 2, tag));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushPrimitiveArrayIdentity(a, tag, one));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ClearPrimitiveArrayIdentity(a, 82));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(old, Backing(heap, a));
            Assert.IsNull(heap.ClearPrimitiveArrayIdentity(a, tag));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.ShrinkPrimitiveArrayIdentity(a, tag));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PopPrimitiveArrayIdentity(a, tag, out var result));
            Assert.AreEqual(Zero, result);
            Assert.IsNull(heap.AppendPrimitiveArrayIdentity(a, tag, one));
            Assert.AreEqual(FromInt64(-tag), heap.Read(H(Backing(heap, a)), 3));
            Cell(heap, a, tag, 0, one);
            Cell(heap, b, tag, 0, Scalar(tag, 0));
            Drop(heap, a, b);
        }
    }
    /// <summary>Verifies shared identifier exhaustion preserves state and exclusive growth needs no identifier behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedIdentifierExhaustionPreservesStateAndExclusiveGrowthNeedsNoIdentifier()
    {
        var heap = new ExpandedVmHeap(identifierCount: 3, endExclusive: 80, enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 2, 12, false, out var a));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, 12, FromInt64(7)));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, 12, out var b));
        var old = Backing(heap, a);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ReservePrimitiveArrayIdentity(a, 3, 12));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushPrimitiveArrayIdentity(a, 12, FromInt64(8)));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PopPrimitiveArrayIdentity(a, 12, out var result));
        Assert.AreEqual(Zero, result);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ClearPrimitiveArrayIdentity(a, 12));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ShrinkPrimitiveArrayIdentity(a, 12));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(old, Backing(heap, a));
        Assert.AreEqual(old, Backing(heap, b));
        Cell(heap, a, 12, 0, FromInt64(7));
        Assert.IsNull(heap.ArrayIdentityReference(b, -1));
        Assert.IsTrue(heap.TryAllocate(1, out var blocker)); // exhaust the last identifier
        Assert.IsNull(heap.ReservePrimitiveArrayIdentity(a, 3, 12));
        Assert.AreEqual(old, Backing(heap, a));
        Assert.IsNull(heap.AppendPrimitiveArrayIdentity(a, 12, FromInt64(8)));
        Assert.IsNull(heap.AppendPrimitiveArrayIdentity(a, 12, FromInt64(9)));
        Assert.IsNull(heap.PushPrimitiveArrayIdentity(a, 12, FromInt64(10)));
        Size(heap, a, 12, 4, 4);
        Assert.AreEqual(old, Backing(heap, a));
        Cell(heap, a, 12, 0, FromInt64(7));
        Cell(heap, a, 12, 3, FromInt64(10));
        heap.Release(blocker);
        Drop(heap, a);
    }
    /// <summary>Verifies exact reserve fragmentation rejects atomically and retry coalesces behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactReserveFragmentationRejectsAtomicallyAndRetryCoalesces()
    {
        var heap = new ExpandedVmHeap(endExclusive: 30, enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 2, 12, false, out var a));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, 12, FromInt64(7)));
        Assert.IsTrue(heap.TryAllocate(7, out var first));
        Assert.IsTrue(heap.TryAllocate(7, out var middle));
        Assert.IsTrue(heap.TryAllocate(8, out var last));
        heap.Release(first);
        heap.Release(last);
        var before = State(heap);
        var old = Backing(heap, a);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ReservePrimitiveArrayIdentity(a, 6, 12));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(old, Backing(heap, a));
        Cell(heap, a, 12, 0, FromInt64(7));
        heap.Release(middle);
        Assert.IsNull(heap.ReservePrimitiveArrayIdentity(a, 6, 12));
        Assert.AreEqual(old, Backing(heap, a));
        Size(heap, a, 12, 1, 6);
        Cell(heap, a, 12, 0, FromInt64(7));
        Drop(heap, a);
    }
    /// <summary>Verifies full push and shared mutations under logical pressure retry without publishing partial state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullPushAndSharedMutationsUnderLogicalPressureRetryWithoutPublishingPartialState()
    {
        var heap = new ExpandedVmHeap(endExclusive: 20, enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, 30, false, out var a));
        var one = Scalar(30, 1);
        var zero = Scalar(30, 0);
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, 30, one));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, 30, out var b));
        Assert.IsTrue(heap.TryAllocate(11, out var pressure));
        var before = State(heap);
        var backing = Backing(heap, a);
        Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.PushPrimitiveArrayIdentity(a, 30, Zero));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushPrimitiveArrayIdentity(a, 30, zero));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ClearPrimitiveArrayIdentity(a, 30));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PopPrimitiveArrayIdentity(a, 30, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(backing, Backing(heap, a));
        Assert.AreEqual(backing, Backing(heap, b));
        Cell(heap, a, 30, 0, one);
        heap.Release(pressure);
        Assert.IsNull(heap.PushPrimitiveArrayIdentity(a, 30, zero));
        Size(heap, a, 30, 2, 2);
        Size(heap, b, 30, 1, 1);
        Assert.AreEqual(Zero, heap.Read(H(Backing(heap, a)), 5));
        Cell(heap, a, 30, 1, zero);
        Drop(heap, a, b);
    }
    /// <summary>Verifies malformed float cannot be relocated or popped behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedFloatCannotBeRelocatedOrPopped()
    {
        foreach (int tag in new[] { 30, 31 })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, tag, false, out var a));
            var backing = Backing(heap, a);
            heap.Write(H(backing), 4, FromInt64(1));
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.ReservePrimitiveArrayIdentity(a, 3, tag));
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.PushPrimitiveArrayIdentity(a, tag, Scalar(tag, 1)));
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.PopPrimitiveArrayIdentity(a, tag, out var failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(backing, Backing(heap, a));
            Assert.AreEqual(FromInt64(1), heap.Read(H(backing), 4));
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, tag, Scalar(tag, 0)));
            Assert.IsNull(heap.ReservePrimitiveArrayIdentity(a, 3, tag));
            Assert.AreEqual(backing, Backing(heap, a));
            Cell(heap, a, tag, 0, Scalar(tag, 0));
            Drop(heap, a);
        }
    }
    /// <summary>Verifies shrink reclaims whole tail pages and clears freed partial page without touching neighbors behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShrinkReclaimsWholeTailPagesAndClearsFreedPartialPageWithoutTouchingNeighbors()
    {
        var heap = new ExpandedVmHeap(start: Page - 2, endExclusive: 5 * Page, enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 2 * Page, 12, false, out var a));
        var backing = H(Backing(heap, a));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, 12, FromInt64(7)));
        heap.Write(backing, 5, FromInt64(9)); // privileged dirty spare cells
        heap.Write(backing, 4 + Page, FromInt64(9));
        Assert.IsTrue(heap.TryAllocate(1, out var neighbor));
        heap.Write(neighbor, 0, FromInt64(11));
        int before = heap.ResidentPages;
        Assert.IsNull(heap.ShrinkPrimitiveArrayIdentity(a, 12));
        Size(heap, a, 12, 1, 1);
        Assert.AreEqual(backing, H(Backing(heap, a)));
        Assert.AreEqual(before - 1, heap.ResidentPages);
        Assert.AreEqual(FromInt64(11), heap.Read(neighbor, 0));
        Cell(heap, a, 12, 0, FromInt64(7));
        Assert.IsTrue(heap.TryAllocate(2 * Page - 1, out var reused));
        Assert.AreEqual(Zero, heap.Read(reused, 0));
        Assert.AreEqual(Zero, heap.Read(reused, Page - 1));
        heap.Release(reused);
        heap.Release(neighbor);
        Drop(heap, a);
    }
    /// <summary>Verifies frame exhaustion on exclusive append preserves length and retry succeeds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FrameExhaustionOnExclusiveAppendPreservesLengthAndRetrySucceeds()
    {
        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 7 * Page,
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
        for (int i = 1; i <= ExpandedVmMemoryProfile.FrameCount - 2; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(Page, 2 * Page, 30, false, out var a));
        Assert.AreEqual(0, heap.FreeFrames);
        var before = State(heap);
        var scalar = Scalar(30, 1);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushPrimitiveArrayIdentity(a, 30, scalar));
        Assert.AreEqual(before, State(heap));
        Size(heap, a, 30, Page, 2 * Page);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PushPrimitiveArrayIdentity(a, 30, scalar));
        Cell(heap, a, 30, Page, scalar);
        Assert.IsNull(heap.PopPrimitiveArrayIdentity(a, 30, out var value));
        Assert.AreEqual(scalar, value);
        Assert.IsNull(heap.ClearPrimitiveArrayIdentity(a, 30));
        Assert.IsNull(heap.ShrinkPrimitiveArrayIdentity(a, 30));
        Size(heap, a, 30, 0, 0);
        Drop(heap, a);
    }
}
