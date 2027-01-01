using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm primitive array identity bulk behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmPrimitiveArrayIdentityBulkTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly int[] Tags = Enumerable.Range(1, 31).Append(81).ToArray();
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHandle H(TritNumber word) => ExpandedVmHandle.Unpack(word);
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Backing(ExpandedVmHeap heap, TritNumber identity) =>
        heap.Read(H(identity), 1);
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies scalar behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Scalar(int tag, int value)
    {
        if (tag is not (30 or 31)) return FromInt64(value);
        int exponentTrits = tag == 30 ? 9 : 6;
        return TritNumber.Parse(new string('-', exponentTrits) + FromInt64(value, 27 - exponentTrits));
    }
    /// <summary>Verifies create behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="values">The values the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedCapacity">The fixed capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Create(ExpandedVmHeap heap, int tag, int[] values,
        int capacity, bool fixedCapacity = false)
    {
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(values.Length, capacity, tag, fixedCapacity, out var identity));
        for (int i = 0; i < values.Length; i++)
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(identity, i, tag, Scalar(tag, values[i])));
        return identity;
    }
    /// <summary>Verifies size behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    
    private static void Size(ExpandedVmHeap heap, TritNumber identity, int tag, int length, int capacity)
    {
        Assert.IsNull(heap.PrimitiveArrayIdentitySize(identity, tag, out int actualLength, out int actualCapacity));
        Assert.AreEqual(length, actualLength);
        Assert.AreEqual(capacity, actualCapacity);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario values supplied by this test or contract helper.</param>
    
    private static void Values(ExpandedVmHeap heap, TritNumber identity, int tag, params int[] expected)
    {
        Size(heap, identity, tag, expected.Length,
            ReadInt(heap, Backing(heap, identity), 2));
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(identity, i, tag, out var actual));
            Assert.AreEqual(Scalar(tag, expected[i]), actual, $"tag {tag}, index {i}");
        }
    }
    /// <summary>Verifies read int behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="backing">The backing the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static int ReadInt(ExpandedVmHeap heap, TritNumber backing, int offset) =>
        (int)ToInt64(heap.Read(H(backing), offset));
    /// <summary>Verifies raw behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Raw(ExpandedVmHeap heap, TritNumber identity, int index) =>
        heap.Read(H(Backing(heap, identity)), ExpandedVmMemoryProfile.ArrayHeaderWords + 1 + index);
    /// <summary>Verifies drop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="identities">The identities the scenario values supplied by this test or contract helper.</param>
    
    private static void Drop(ExpandedVmHeap heap, params TritNumber[] identities)
    {
        foreach (var identity in identities)
            Assert.IsNull(heap.ArrayIdentityReference(identity, -1));
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies bulk append supports every registered scalar tag and detaches only while shared behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkAppendSupportsEveryRegisteredScalarTagAndDetachesOnlyWhileShared()
    {
        foreach (int tag in Tags)
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var destination = Create(heap, tag, [1], 1);
            Assert.IsNull(heap.ArrayIdentityReference(destination, 1));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(destination, tag, out var snapshot));
            var originalBacking = Backing(heap, destination);
            Assert.AreEqual(2L, ToInt64(heap.Read(H(destination), 0)));
            Assert.AreEqual(2L, ToInt64(heap.Read(H(originalBacking), 0)));
            var incoming = Create(heap, tag, [0, 1], 2);
            Assert.AreEqual(5, heap.LiveCount);

            Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(destination, incoming, tag, -1), $"tag {tag}");
            Size(heap, destination, tag, 3, 3);
            Assert.AreNotEqual(originalBacking, Backing(heap, destination));
            Assert.AreEqual(originalBacking, Backing(heap, snapshot));
            Assert.AreEqual(1L, ToInt64(heap.Read(H(originalBacking), 0)));
            Assert.AreEqual(1L, ToInt64(heap.Read(H(Backing(heap, destination)), 0)));
            Assert.AreEqual(6, heap.LiveCount);
            Values(heap, destination, tag, 1, 0, 1);
            Values(heap, snapshot, tag, 1);
            Values(heap, incoming, tag, 0, 1);

            var exclusiveBacking = Backing(heap, destination);
            Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(destination, incoming, tag, -1));
            Size(heap, destination, tag, 5, 9);
            Assert.AreEqual(exclusiveBacking, Backing(heap, destination));
            Values(heap, destination, tag, 1, 0, 1, 0, 1);

            Assert.IsNull(heap.PopManyPrimitiveArrayIdentity(destination, 2, tag, out var suffix));
            Size(heap, destination, tag, 3, 9);
            Size(heap, suffix, tag, 2, 2);
            Values(heap, destination, tag, 1, 0, 1);
            Values(heap, suffix, tag, 0, 1);
            Drop(heap, destination, destination, snapshot, incoming, suffix);
        }
    }
    /// <summary>Verifies self append and snapshot overlap use captured source values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SelfAppendAndSnapshotOverlapUseCapturedSourceValues()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var array = Create(heap, 12, [1, 0, 1], 4);
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(array, 12, out var snapshot));
        var empty = Create(heap, 12, [], 0);
        var unchanged = State(heap);
        var originalBacking = Backing(heap, array);
        Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(array, empty, 12, -1));
        Assert.AreEqual(unchanged, State(heap));
        Assert.AreEqual(originalBacking, Backing(heap, array));

        Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(array, snapshot, 12, -1));
        Size(heap, array, 12, 6, 12);
        Values(heap, array, 12, 1, 0, 1, 1, 0, 1);
        Values(heap, snapshot, 12, 1, 0, 1);

        var exclusiveBacking = Backing(heap, array);
        Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(array, array, 12, -1));
        Size(heap, array, 12, 12, 12);
        Assert.AreEqual(exclusiveBacking, Backing(heap, array));
        Values(heap, array, 12, 1, 0, 1, 1, 0, 1, 1, 0, 1, 1, 0, 1);
        Drop(heap, array, snapshot, empty);
    }
    /// <summary>Verifies bulk growth policies preserve the existing candidate order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkGrowthPoliciesPreserveTheExistingCandidateOrder()
    {
        foreach (var (policy, expectedCapacity) in new[] { (1L, 2), (2L, 2), (3L, 3), (-1L, 3) })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var destination = Create(heap, 12, [1], 1);
            var incoming = Create(heap, 12, [1], 1);
            Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(destination, incoming, 12, policy),
                $"growth policy {policy}");
            Size(heap, destination, 12, 2, expectedCapacity);
            Drop(heap, destination, incoming);
        }

        var spareOnlyHeap = new ExpandedVmHeap(enableStringOwnership: true);
        var spareOnly = Create(spareOnlyHeap, 12, [1], 2);
        var incomingValue = Create(spareOnlyHeap, 12, [1], 1);
        Assert.IsNull(spareOnlyHeap.PushManyPrimitiveArrayIdentity(spareOnly, incomingValue, 12, 0));
        Size(spareOnlyHeap, spareOnly, 12, 2, 2);
        Drop(spareOnlyHeap, spareOnly, incomingValue);

        var fixedHeap = new ExpandedVmHeap(enableStringOwnership: true);
        var fixedArray = Create(fixedHeap, 12, [1], 1, fixedCapacity: true);
        var fixedIncoming = Create(fixedHeap, 12, [1], 1);
        var before = State(fixedHeap);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds,
            fixedHeap.PushManyPrimitiveArrayIdentity(fixedArray, fixedIncoming, 12, -1));
        Assert.AreEqual(before, State(fixedHeap));
        Drop(fixedHeap, fixedArray, fixedIncoming);
    }
    /// <summary>Verifies pop many transfers suffix and preserves independent snapshot behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopManyTransfersSuffixAndPreservesIndependentSnapshot()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var source = Create(heap, 12, [1, 0, 1, 1], 6);
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(source, 12, out var snapshot));
        var sourceBacking = Backing(heap, source);

        Assert.IsNull(heap.PopManyPrimitiveArrayIdentity(source, 2, 12, out var suffix));
        Size(heap, source, 12, 2, 6);
        Size(heap, suffix, 12, 2, 2);
        Assert.AreNotEqual(sourceBacking, Backing(heap, source));
        Assert.AreEqual(sourceBacking, Backing(heap, snapshot));
        Assert.AreEqual(1L, ToInt64(heap.Read(H(sourceBacking), 0)));
        Assert.AreEqual(1L, ToInt64(heap.Read(H(Backing(heap, source)), 0)));
        Assert.AreEqual(1L, ToInt64(heap.Read(H(Backing(heap, suffix)), 0)));
        Values(heap, source, 12, 1, 0);
        Values(heap, suffix, 12, 1, 1);
        Values(heap, snapshot, 12, 1, 0, 1, 1);

        var exclusiveBacking = Backing(heap, source);
        Assert.IsNull(heap.PopManyPrimitiveArrayIdentity(source, 1, 12, out var last));
        Size(heap, source, 12, 1, 6);
        Size(heap, last, 12, 1, 1);
        Assert.AreEqual(exclusiveBacking, Backing(heap, source));
        Values(heap, source, 12, 1);
        Values(heap, last, 12, 0);

        var unchanged = Backing(heap, source);
        Assert.IsNull(heap.PopManyPrimitiveArrayIdentity(source, 0, 12, out var empty));
        Size(heap, source, 12, 1, 6);
        Size(heap, empty, 12, 0, 0);
        Assert.AreEqual(unchanged, Backing(heap, source));
        Drop(heap, source, snapshot, suffix, last, empty);
    }
    /// <summary>Verifies slice and concat copy exact storage into fresh growable identities for every tag behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SliceAndConcatCopyExactStorageIntoFreshGrowableIdentitiesForEveryTag()
    {
        foreach (int tag in Tags)
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var left = Create(heap, tag, [1, 0], 4, fixedCapacity: true);
            var right = Create(heap, tag, [0, 1], 3, fixedCapacity: true);
            var leftRaw = new[] { Raw(heap, left, 0), Raw(heap, left, 1) };
            var rightRaw = new[] { Raw(heap, right, 0), Raw(heap, right, 1) };

            Assert.IsNull(heap.ConcatPrimitiveArrayIdentities(left, right, tag, out var joined), $"tag {tag}");
            Size(heap, joined, tag, 4, 4);
            Assert.AreEqual((long)tag, ToInt64(heap.Read(H(Backing(heap, joined)), 3)));
            for (int i = 0; i < 2; i++)
            {
                Assert.AreEqual(leftRaw[i], Raw(heap, joined, i));
                Assert.AreEqual(rightRaw[i], Raw(heap, joined, i + 2));
            }
            Values(heap, joined, tag, 1, 0, 0, 1);

            Assert.IsNull(heap.SlicePrimitiveArrayIdentity(joined, 1, 2, tag, out var slice));
            Size(heap, slice, tag, 2, 2);
            Assert.AreEqual(Zero, Raw(heap, slice, 0));
            Assert.AreEqual(Raw(heap, joined, 2), Raw(heap, slice, 1));
            Values(heap, slice, tag, 0, 0);

            Assert.IsNull(heap.ConcatPrimitiveArrayIdentities(left, left, tag, out var self));
            Values(heap, self, tag, 1, 0, 1, 0);
            Assert.IsNull(heap.SlicePrimitiveArrayIdentity(left, 2, 0, tag, out var emptySlice));
            Assert.IsNull(heap.ConcatPrimitiveArrayIdentities(emptySlice, emptySlice, tag, out var emptyConcat));
            Size(heap, emptySlice, tag, 0, 0);
            Size(heap, emptyConcat, tag, 0, 0);
            Assert.AreNotEqual(emptySlice, emptyConcat);
            Assert.AreNotEqual(Backing(heap, emptySlice), Backing(heap, emptyConcat));

            Drop(heap, left, right, joined, slice, self, emptySlice, emptyConcat);
        }
    }
    /// <summary>Verifies invalid inputs and fragmentation failures preserve state and allow retry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidInputsAndFragmentationFailuresPreserveStateAndAllowRetry()
    {
        var heap = new ExpandedVmHeap(endExclusive: 30, enableStringOwnership: true);
        var destination = Create(heap, 12, [7], 1);
        var source = Create(heap, 12, [8], 1);
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(destination, 12, out var snapshot));
        Assert.IsTrue(heap.TryAllocate(5, out var first));
        Assert.IsTrue(heap.TryAllocate(5, out var middle));

        var before = State(heap);
        var oldBacking = Backing(heap, destination);
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall,
            heap.PushManyPrimitiveArrayIdentity(destination, source, 12, long.MaxValue));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds,
            heap.PushManyPrimitiveArrayIdentity(Zero, source, 12, -1));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch,
            heap.PushManyPrimitiveArrayIdentity(destination, source, 13, -1));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds,
            heap.ConcatPrimitiveArrayIdentities(destination, Zero, 12, out var invalidConcat));
        Assert.AreEqual(Zero, invalidConcat);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds,
            heap.SlicePrimitiveArrayIdentity(destination, long.MaxValue, 0, 12, out var invalidSlice));
        Assert.AreEqual(Zero, invalidSlice);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds,
            heap.PopManyPrimitiveArrayIdentity(destination, -1, 12, out var invalidPop));
        Assert.AreEqual(Zero, invalidPop);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(oldBacking, Backing(heap, destination));

        heap.Release(first);
        before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.PushManyPrimitiveArrayIdentity(destination, source, 12, -1));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(oldBacking, Backing(heap, destination));
        Assert.AreEqual(oldBacking, Backing(heap, snapshot));
        Values(heap, destination, 12, 7);
        Values(heap, snapshot, 12, 7);
        heap.ValidateAllocationInvariants();

        heap.Release(middle);
        Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(destination, source, 12, -1));
        Values(heap, destination, 12, 7, 8);
        Values(heap, snapshot, 12, 7);
        Drop(heap, destination, snapshot, source);
    }
    /// <summary>Verifies adaptive bulk growth falls back to the next feasible candidate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveBulkGrowthFallsBackToTheNextFeasibleCandidate()
    {
        var heap = new ExpandedVmHeap(endExclusive: 32, enableStringOwnership: true);
        var destination = Create(heap, 12, [1], 1);
        var source = Create(heap, 12, [2], 1);
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(destination, 12, out var snapshot));
        Assert.IsTrue(heap.TryAllocate(5, out var first));
        Assert.IsTrue(heap.TryAllocate(5, out var middle));
        heap.Release(first);

        Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(destination, source, 12, -1));
        Size(heap, destination, 12, 2, 2);
        Values(heap, destination, 12, 1, 2);
        Values(heap, snapshot, 12, 1);

        heap.Release(middle);
        Drop(heap, destination, snapshot, source);
    }
    /// <summary>Verifies corrupt copied values and dirty spare slots are rejected without mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CorruptCopiedValuesAndDirtySpareSlotsAreRejectedWithoutMutation()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var destination = Create(heap, 29, [0], 2);
        var source = Create(heap, 29, [1], 1);
        heap.Write(H(Backing(heap, destination)), 5, FromInt64(1));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
            heap.PushManyPrimitiveArrayIdentity(destination, source, 29, -1));
        Assert.AreEqual(before, State(heap));
        Size(heap, destination, 29, 1, 2);
        Drop(heap, destination, source);

        var cleanHeap = new ExpandedVmHeap(enableStringOwnership: true);
        destination = Create(cleanHeap, 29, [], 1);
        source = Create(cleanHeap, 29, [1], 1);
        cleanHeap.Write(H(Backing(cleanHeap, source)), 4, FromInt64(2));
        before = State(cleanHeap);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
            cleanHeap.PushManyPrimitiveArrayIdentity(destination, source, 29, -1));
        Assert.AreEqual(before, State(cleanHeap));
        Size(cleanHeap, destination, 29, 0, 1);
        Drop(cleanHeap, destination, source);
    }
    /// <summary>Verifies logical capacity overflow is rejected before allocation or mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalCapacityOverflowIsRejectedBeforeAllocationOrMutation()
    {
        int maximum = ExpandedVmMemoryProfile.LogicalWords - 6;
        int length = maximum / 2 + 1;
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(length, length, 12, false, out var array));
        var before = State(heap);

        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.PushManyPrimitiveArrayIdentity(array, array, 12, -1));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.ConcatPrimitiveArrayIdentities(array, array, 12, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Size(heap, array, 12, length, length);
        Drop(heap, array);
    }
    /// <summary>Verifies identifier exhaustion and physical frame exhaustion preserve state and retry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentifierExhaustionAndPhysicalFrameExhaustionPreserveStateAndRetry()
    {
        var identifiers = new ExpandedVmHeap(identifierCount: 6, enableStringOwnership: true);
        var a = Create(identifiers, 12, [1], 1);
        var b = Create(identifiers, 12, [2], 1);
        Assert.IsTrue(identifiers.TryAllocate(1, out var blocker1));
        Assert.IsTrue(identifiers.TryAllocate(1, out var blocker2));
        var before = State(identifiers);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            identifiers.ConcatPrimitiveArrayIdentities(a, b, 12, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(identifiers));
        Values(identifiers, a, 12, 1);
        Values(identifiers, b, 12, 2);
        identifiers.Release(blocker1);
        identifiers.Release(blocker2);
        Assert.IsNull(identifiers.ConcatPrimitiveArrayIdentities(a, b, 12, out var joined));
        Values(identifiers, joined, 12, 1, 2);
        Drop(identifiers, a, b, joined);

        var popIdentifiers = new ExpandedVmHeap(identifierCount: 6, enableStringOwnership: true);
        var popSource = Create(popIdentifiers, 12, [1, 2], 2);
        Assert.IsNull(popIdentifiers.SnapshotPrimitiveArrayIdentity(popSource, 12, out var popSnapshot));
        Assert.IsTrue(popIdentifiers.TryAllocate(1, out var popBlocker1));
        Assert.IsTrue(popIdentifiers.TryAllocate(1, out var popBlocker2));
        before = State(popIdentifiers);
        var popBacking = Backing(popIdentifiers, popSource);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            popIdentifiers.PopManyPrimitiveArrayIdentity(popSource, 1, 12, out var failedSuffix));
        Assert.AreEqual(Zero, failedSuffix);
        Assert.AreEqual(before, State(popIdentifiers));
        Assert.AreEqual(popBacking, Backing(popIdentifiers, popSource));
        Assert.AreEqual(popBacking, Backing(popIdentifiers, popSnapshot));
        popIdentifiers.Release(popBlocker1);
        popIdentifiers.Release(popBlocker2);
        Assert.IsNull(popIdentifiers.PopManyPrimitiveArrayIdentity(popSource, 1, 12, out var suffix));
        Values(popIdentifiers, popSource, 12, 1);
        Values(popIdentifiers, popSnapshot, 12, 1, 2);
        Values(popIdentifiers, suffix, 12, 2);
        Drop(popIdentifiers, popSource, popSnapshot, suffix);

        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 7 * Page,
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(Page, 2 * Page, 12, false, out var destination));
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, 12, false, out var source));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(source, 0, 12, FromInt64(1)));
        for (int i = 1; i <= ExpandedVmMemoryProfile.FrameCount - 2; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.AreEqual(0, heap.FreeFrames);
        var physicalBefore = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.PushManyPrimitiveArrayIdentity(destination, source, 12, -1));
        Assert.AreEqual(physicalBefore, State(heap));
        Size(heap, destination, 12, Page, 2 * Page);
        Assert.IsNull(heap.PrimitiveArrayIdentitySize(destination, 12, out _, out _));
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(destination, source, 12, -1));
        Size(heap, destination, 12, Page + 1, 2 * Page);
        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(destination, Page, 12, out var value));
        Assert.AreEqual(FromInt64(1), value);
        Assert.IsNull(heap.ArrayIdentityReference(destination, -1));
        Assert.IsNull(heap.ArrayIdentityReference(source, -1));
        heap.ValidateAllocationInvariants();
    }
}
