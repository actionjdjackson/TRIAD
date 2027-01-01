using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array copy behavior and validates the documented test or verification contract.</summary>

public sealed partial class ExpandedVmManagedStringArrayCopyTests
{
    /// <summary>Verifies identity slice concat retain occurrences and isolate writes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void IdentitySliceConcatRetainOccurrencesAndIsolateWrites()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Identity(heap, 3, 8, true);
        var x = String(heap, "A😀");
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        Assert.IsNull(heap.StoreArrayIdentity(a, 2, x));
        var saved = Snapshot(heap, a);
        var original = Backing(heap, a);
        Assert.IsNull(heap.ConcatArrayIdentities(a, saved, out var both));
        Assert.IsNull(heap.SliceArrayIdentity(both, 1, 3, out var part));
        Assert.AreEqual(9L, Count(heap, x)); // root + 2 original + 4 joined + 2 sliced
        Assert.AreNotEqual(original, Backing(heap, both));
        Assert.AreNotEqual(original, Backing(heap, part));
        Assert.AreNotEqual(Backing(heap, both), Backing(heap, part));
        Slots(heap, Backing(heap, both), x, Zero, x, x, Zero, x);
        Slots(heap, Backing(heap, part), Zero, x, x);
        foreach (var (id, size) in new[] { (both, 6), (part, 3) })
        {
            Assert.IsNull(heap.ArrayIdentitySize(id, out int length, out int capacity));
            Assert.AreEqual(size, length);
            Assert.AreEqual(size, capacity);
            Assert.IsNull(heap.ReserveArrayIdentity(id, size + 1));
        }
        Assert.IsNull(heap.StoreArrayIdentity(part, 1, Zero));
        Assert.AreEqual(8L, Count(heap, x));
        Slots(heap, original, x, Zero, x);
        Slots(heap, Backing(heap, both), x, Zero, x, x, Zero, x);
        Drop(heap, a, saved, both);
        Assert.AreEqual(2L, Count(heap, x));
        Drop(heap, part);
        ReleaseString(heap, x);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity slice concat check kinds ranges and empty results behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentitySliceConcatCheckKindsRangesAndEmptyResults()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Identity(heap, 1, 1);
        var legacy = Array(heap, 0, 0);
        var before = State(heap);
        foreach (var wrong in new[] { legacy, Backing(heap, a) })
        {
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.SliceArrayIdentity(wrong, 0, 0, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ConcatArrayIdentities(a, wrong, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ConcatArrayIdentities(wrong, a, out _));
        }
        foreach (var (start, count) in new[] { (-1L, 0L), (0L, -1L), (1L, 1L), (1L << 32, 0L), (1L, long.MaxValue) })
        {
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.SliceArrayIdentity(a, start, count, out var failed));
            Assert.AreEqual(Zero, failed);
        }
        Assert.AreEqual(before, State(heap));
        Assert.IsNull(heap.SliceArrayIdentity(a, 1, 0, out var empty));
        Assert.IsNull(heap.ConcatArrayIdentities(empty, empty, out var joined));
        Assert.AreNotEqual(empty, joined);
        Assert.AreNotEqual(Backing(heap, empty), Backing(heap, joined));
        Assert.IsNull(heap.ArrayIdentitySize(joined, out int length, out int capacity));
        Assert.AreEqual(0, length);
        Assert.AreEqual(0, capacity);
        Drop(heap, a, empty, joined);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ConcatArrayIdentities(a, a, out _));
        ReleaseArray(heap, legacy);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity slice concat reject before retaining or publishing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentitySliceConcatRejectBeforeRetainingOrPublishing()
    {
        // Leave one identifier available. Storage fits alone, but its identity cannot.
        var heap = new ExpandedVmHeap(identifierCount: 4, enableStringOwnership: true);
        var a = Identity(heap, 1, 1);
        var x = String(heap, "x");
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.SliceArrayIdentity(a, 0, 1, out var slice));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ConcatArrayIdentities(a, a, out var joined));
        Assert.AreEqual(Zero, slice);
        Assert.AreEqual(Zero, joined);
        Assert.AreEqual(2L, Count(heap, x));
        long almostFull = ExpandedVmOwnershipWord.MaximumCount - 1;
        heap.Write(H(x), 0, FromInt64(almostFull));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.ConcatArrayIdentities(a, a, out _));
        Assert.AreEqual(almostFull, Count(heap, x));
        heap.Write(H(x), 0, FromInt64(2));
        Assert.AreEqual(before, State(heap));
        Slots(heap, Backing(heap, a), x);
        Drop(heap, a);
        ReleaseString(heap, x);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity slice concat require the guest capability behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentitySliceConcatRequireTheGuestCapability()
    {
        foreach (int selector in new[] { 3693, 3694 })
        {
            var image = new TernaryVmImage(new TernaryVmAssembler().Assemble(
                $"LI r5, {selector}\nSYS 13\nHALT").Words, version: 5);
            var vm = new ExpandedVmMachine(image, enableStringServices: true,
                enableStringOwnership: true, enableStringArrays: true);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100));
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, vm.Trap);
            Assert.AreEqual(0, vm.Heap.LiveCount);
        }
    }
}
