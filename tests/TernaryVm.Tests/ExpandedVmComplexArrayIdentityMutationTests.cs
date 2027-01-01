using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex array identity mutation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmComplexArrayIdentityMutationTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly int[] Tags = [32, 33];
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber word) => ExpandedVmHandle.Unpack(word);
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle Backing(ExpandedVmHeap h, TritNumber id) => H(h.Read(H(id), 1));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int, int, int, int, int, int) State(ExpandedVmHeap h) =>
        (h.LiveCount, h.LiveWords, h.MappedPages, h.ResidentPages, h.FreeFrames, h.ReservedTableEntries);
    /// <summary>Verifies scalar behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Scalar(int tag, long n)
    {
        int exponentWidth = tag == 32 ? 9 : 6;
        return TritNumber.Parse(new string('-', exponentWidth) + FromInt64(n, 27-exponentWidth));
    }
    /// <summary>Verifies heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="memory">The memory the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="identifiers">The identifiers the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHeap Heap(ExpandedVmMemory? memory = null, int words = 20 * Page, int identifiers = 256) =>
        new(memory ?? new ExpandedVmMemory(), 0, words, identifiers, ExpandedVmHandle.MaximumGeneration,
            enableStringOwnership: true, enableComplexArrayIdentities: true);
    /// <summary>Verifies create behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedCapacity">The fixed capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Create(ExpandedVmHeap h, int tag, int length, int capacity, bool fixedCapacity = false)
    {
        Assert.IsNull(h.CreateComplexArrayIdentity(length, capacity, tag, fixedCapacity, out var id));
        return id;
    }
    /// <summary>Verifies size behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
        private static void Size(ExpandedVmHeap h, TritNumber id, int tag, int length, int capacity)
    {
        Assert.IsNull(h.ComplexArrayIdentitySize(id, tag, out int l, out int c));
        Assert.AreEqual((length, capacity), (l,c));
        Assert.IsTrue(h.TryGetLiveHandle(Backing(h, id).Pack(), out _, out int words));
        Assert.AreEqual(4 + 2*capacity, words);
        h.ValidateAllocationInvariants();
    }
    /// <summary>Verifies cell behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <param name="real">The real the scenario value supplied by this test or contract helper.</param>
    /// <param name="imag">The imag the scenario value supplied by this test or contract helper.</param>
        private static void Cell(ExpandedVmHeap h, TritNumber id, int tag, int index, long real, long imag)
    {
        Assert.IsNull(h.LoadComplexArrayIdentity(id, index, tag, out var r, out var i));
        Assert.AreEqual((Scalar(tag, real), Scalar(tag, imag)), (r,i));
    }
    /// <summary>Verifies drop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="roots">The roots the scenario values supplied by this test or contract helper.</param>
        private static void Drop(ExpandedVmHeap h, params TritNumber[] roots)
    {
        foreach (var id in roots)
        {
            Assert.IsNull(h.ArrayIdentityReference(id, -1));
            h.ValidateAllocationInvariants();
        }
        Assert.AreEqual(0, h.LiveCount);
        Assert.AreEqual(0, h.LiveWords);
        Assert.AreEqual(0, h.MappedPages);
        Assert.AreEqual(0, h.ResidentPages);
    }
    /// <summary>Verifies limit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="memory">The memory the scenario value supplied by this test or contract helper.</param>
    /// <param name="available">The available the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static int Limit(ExpandedVmMemory memory, int available)
    {
        int address = ExpandedVmMemoryProfile.LogicalWords;
        while (memory.FreeFrames > available)
        {
            address -= Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.AreEqual(available, memory.FreeFrames);
        return address;
    }
    /// <summary>Verifies single push reserve pop clear shrink keep element counts and identity handles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SinglePushReservePopClearShrinkKeepElementCountsAndIdentityHandles()
    {
        foreach (int tag in Tags)
        {
            var h = Heap();
            var a = Create(h, tag, 0, 0);
            var original = Backing(h, a);
            Assert.IsNull(h.PushComplexArrayIdentity(a, tag, Scalar(tag, 1), Scalar(tag, -2)));
            Assert.AreEqual(original, Backing(h, a));
            Size(h, a, tag, 1, 1);
            Assert.IsNull(h.ReserveComplexArrayIdentity(a, 4, tag));
            Assert.AreEqual(original, Backing(h, a));
            Assert.IsNull(h.AppendComplexArrayIdentity(a, tag, Scalar(tag, 0), Scalar(tag, 3)));
            Assert.IsNull(h.SnapshotComplexArrayIdentity(a, tag, out var snap));
            Assert.IsNull(h.ArrayIdentityReference(a, 1));
            Assert.IsNull(h.PopComplexArrayIdentity(a, tag, out var r, out var i));
            Assert.AreEqual((Scalar(tag, 0), Scalar(tag, 3)), (r,i));
            Assert.AreNotEqual(original, Backing(h, a));
            Assert.AreEqual(original, Backing(h, snap));
            Size(h, a, tag, 1, 4);
            Cell(h, snap, tag, 1, 0, 3);
            var detached = Backing(h, a);
            Assert.AreEqual(Zero, h.Read(detached, 6));
            Assert.AreEqual(Zero, h.Read(detached, 7));
            Assert.IsNull(h.ShrinkComplexArrayIdentity(a, tag));
            Assert.AreEqual(detached, Backing(h, a));
            Size(h, a, tag, 1, 1);
            Cell(h, a, tag, 0, 1, -2);
            Assert.IsNull(h.ClearComplexArrayIdentity(a, tag));
            Assert.IsNull(h.ShrinkComplexArrayIdentity(a, tag));
            Size(h, a, tag, 0, 0);
            Assert.AreEqual(detached, Backing(h, a));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, h.PopComplexArrayIdentity(a, tag, out r, out i));
            Assert.AreEqual((Zero, Zero), (r,i));
            Size(h, snap, tag, 2, 4);
            Drop(h, a, snap, a);
        }
    }
    /// <summary>Verifies adaptive growth falls back in element units without consuming new exclusive handle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveGrowthFallsBackInElementUnitsWithoutConsumingNewExclusiveHandle()
    {
        foreach (int tag in Tags)
        foreach (var (words, expectedCapacity) in new[] { (42,12), (36,8), (32,6) })
        {
            var h = Heap(words: words, identifiers: 2);
            var a = Create(h, tag, 4, 4);
            var original = Backing(h, a);
            Assert.IsNull(h.StoreComplexArrayIdentity(a, 3, tag, Scalar(tag, 3), Scalar(tag, -4)));
            Assert.IsNull(h.PushAdaptiveComplexArrayIdentity(a, tag, Scalar(tag, 5), Scalar(tag, 6)));
            Size(h, a, tag, 5, expectedCapacity);
            Assert.AreEqual(original, Backing(h, a));
            Cell(h, a, tag, 3, 3, -4);
            Cell(h, a, tag, 4, 5, 6);
            Drop(h, a);
        }
    }
    /// <summary>Verifies fragmented reserve rejects then retries with the same handle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FragmentedReserveRejectsThenRetriesWithTheSameHandle()
    {
        foreach (int tag in Tags)
        {
            var h = Heap(words: 60);
            var a = Create(h, tag, 4, 4);
            Assert.IsNull(h.StoreComplexArrayIdentity(a, 3, tag, Scalar(tag, 7), Scalar(tag, 8)));
            Assert.IsTrue(h.TryAllocate(10, out var first));
            Assert.IsTrue(h.TryAllocate(10, out var hole));
            Assert.IsTrue(h.TryAllocate(10, out var last));
            h.Release(hole);
            var original = Backing(h, a);
            var before = State(h);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, h.ReserveComplexArrayIdentity(a, 8, tag));
            Assert.AreEqual(before, State(h));
            Assert.AreEqual(original, Backing(h, a));
            Size(h, a, tag, 4, 4);
            Cell(h, a, tag, 3, 7, 8);
            h.Release(last);
            Assert.IsNull(h.ReserveComplexArrayIdentity(a, 8, tag));
            Assert.AreEqual(original, Backing(h, a));
            Size(h, a, tag, 4, 8);
            Cell(h, a, tag, 3, 7, 8);
            h.Release(first);
            Drop(h, a);
        }
    }
    /// <summary>Verifies pair append and bulk append preflight both cold pages and metadata behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PairAppendAndBulkAppendPreflightBothColdPagesAndMetadata()
    {
        foreach (int tag in Tags)
        foreach (bool bulk in new[] { false, true })
        foreach (bool nonzero in new[] { false, true })
        {
            var memory = new ExpandedVmMemory();
            var h = Heap(memory);
            var a = Create(h, tag, 1091, 1500);
            var b = bulk ? Create(h, tag, 2, 2) : Zero;
            long r = nonzero ? 1 : 0;
            long i = nonzero ? -2 : 0;
            if (bulk && nonzero)
                Assert.IsNull(h.StoreComplexArrayIdentity(b, 0, tag, Scalar(tag, r), Scalar(tag, i)));
            int address = 4 + 2*1091;
            Assert.AreEqual(Page - 1, address % Page);
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(address).State);
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(address+1).State);
            int blocker = Limit(memory, 1);
            var before = State(h);
            // Executes a local helper step used by the surrounding test scenario.
                        TernaryVmTrap? Append() => bulk ? h.PushManyComplexArrayIdentity(a, b, tag, 0) :
                h.AppendComplexArrayIdentity(a, tag, Scalar(tag, r), Scalar(tag, i));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, Append());
            Assert.AreEqual(before, State(h));
            Size(h, a, tag, 1091, 1500);
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(address).State);
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(address+1).State);
            memory.Unmap(blocker);
            Assert.IsNull(Append());
            Size(h, a, tag, bulk ? 1093 : 1092, 1500);
            Cell(h, a, tag, 1091, r, i);
            if (bulk)
            {
                Cell(h, a, tag, 1092, 0, 0);
                Drop(h, a, b);
            }
            else Drop(h, a);
        }
    }
    /// <summary>Verifies copy slice concat bulk self append and pop respect fixed and mutable result policies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CopySliceConcatBulkSelfAppendAndPopRespectFixedAndMutableResultPolicies()
    {
        foreach (int tag in Tags)
        {
            var h = Heap();
            var a = Create(h, tag, 2, 4, fixedCapacity: true);
            Assert.IsNull(h.StoreComplexArrayIdentity(a, 0, tag, Scalar(tag, 1), Scalar(tag, 2)));
            Assert.IsNull(h.StoreComplexArrayIdentity(a, 1, tag, Scalar(tag, 3), Scalar(tag, 4)));
            Assert.IsNull(h.CopyComplexArrayIdentity(a, tag, out var copy));
            Assert.AreEqual(FromInt64(-tag), h.Read(Backing(h, copy), 3));
            Size(h, copy, tag, 2, 4);
            Assert.IsNull(h.PushManyComplexArrayIdentity(a, a, tag, 0));
            Size(h, a, tag, 4, 4);
            Cell(h, a, tag, 2, 1, 2);
            Cell(h, a, tag, 3, 3, 4);
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, h.PushAdaptiveComplexArrayIdentity(a, tag, Scalar(tag, 0), Scalar(tag, 0)));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, h.ReserveComplexArrayIdentity(a, 5, tag));
            Assert.IsNull(h.SnapshotComplexArrayIdentity(a, tag, out var snap));
            Assert.IsNull(h.PopManyComplexArrayIdentity(a, 3, tag, out var suffix));
            Size(h, a, tag, 1, 4);
            Size(h, suffix, tag, 3, 3);
            Assert.AreEqual(FromInt64(tag), h.Read(Backing(h, suffix), 3));
            Assert.AreEqual(FromInt64(-tag), h.Read(Backing(h, a), 3));
            Cell(h, suffix, tag, 0, 3, 4);
            Cell(h, suffix, tag, 1, 1, 2);
            Cell(h, suffix, tag, 2, 3, 4);
            Assert.IsNull(h.SliceComplexArrayIdentity(suffix, 1, 2, tag, out var slice));
            Assert.IsNull(h.ConcatComplexArrayIdentities(slice, copy, tag, out var concat));
            Size(h, concat, tag, 4, 4);
            Cell(h, concat, tag, 0, 1, 2);
            Cell(h, concat, tag, 1, 3, 4);
            Cell(h, concat, tag, 2, 1, 2);
            Cell(h, concat, tag, 3, 3, 4);
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, h.ShrinkComplexArrayIdentity(a, tag));
            Size(h, snap, tag, 4, 4);
            Drop(h, copy, concat, snap, suffix, slice, a);
        }
    }
    /// <summary>Verifies shared bulk pop reserves all three extents and frames before any publication behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedBulkPopReservesAllThreeExtentsAndFramesBeforeAnyPublication()
    {
        foreach (int tag in Tags)
        {
            var memory = new ExpandedVmMemory();
            var h = Heap(memory);
            var a = Create(h, tag, 1100, 1500);
            Assert.IsNull(h.StoreComplexArrayIdentity(a, 0, tag, Scalar(tag, 1), Scalar(tag, 2)));
            Assert.IsNull(h.StoreComplexArrayIdentity(a, 1099, tag, Scalar(tag, 7), Scalar(tag, 8)));
            Assert.IsNull(h.SnapshotComplexArrayIdentity(a, tag, out var snap));
            var b = Backing(h, a);
            int blocker = Limit(memory, 1);
            var state = State(h);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
                h.PopManyComplexArrayIdentity(a, 1099, tag, out var suffix));
            Assert.AreEqual(Zero, suffix);
            Assert.AreEqual(state, State(h));
            Assert.AreEqual(b, Backing(h, a));
            Assert.AreEqual(b, Backing(h, snap));
            Assert.AreEqual(FromInt64(2), h.Read(b, 0));
            Cell(h, a, tag, 1099, 7, 8);
            memory.Unmap(blocker);
            Assert.IsNull(h.PopManyComplexArrayIdentity(a, 1099, tag, out suffix));
            Size(h, a, tag, 1, 1500);
            Size(h, suffix, tag, 1099, 1099);
            Size(h, snap, tag, 1100, 1500);
            Cell(h, a, tag, 0, 1, 2);
            Cell(h, suffix, tag, 1098, 7, 8);
            Cell(h, snap, tag, 1099, 7, 8);
            Drop(h, suffix, a, snap);
        }
    }
    /// <summary>Verifies shared bulk pop identifier exhaustion and empty suffix are transactional behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedBulkPopIdentifierExhaustionAndEmptySuffixAreTransactional()
    {
        foreach (int tag in Tags)
        {
            var h = Heap(identifiers: 5);
            var a = Create(h, tag, 2, 3);
            Assert.IsNull(h.SnapshotComplexArrayIdentity(a, tag, out var snap));
            var original = Backing(h, a);
            var state = State(h);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, h.PopManyComplexArrayIdentity(a, 1, tag, out var result));
            Assert.AreEqual(Zero, result);
            Assert.AreEqual(state, State(h));
            Assert.AreEqual(original, Backing(h, a));
            Assert.IsNull(h.PopManyComplexArrayIdentity(a, 0, tag, out result));
            Size(h, result, tag, 0, 0);
            Assert.AreEqual(original, Backing(h, a));
            Assert.IsNull(h.ArrayIdentityReference(result, -1));
            Assert.IsNull(h.ArrayIdentityReference(snap, -1));
            Assert.IsNull(h.PopManyComplexArrayIdentity(a, 2, tag, out var suffix));
            Size(h, suffix, tag, 2, 2);
            Size(h, a, tag, 0, 3);
            Assert.AreEqual(original, Backing(h, a));
            Drop(h, a, suffix);
        }
    }
    /// <summary>Verifies malformed second components and mixed format operations never publish partial results behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedSecondComponentsAndMixedFormatOperationsNeverPublishPartialResults()
    {
        foreach (int tag in Tags)
        {
            var h = Heap();
            var a = Create(h, tag, 1, 3);
            var other = Create(h, tag == 32 ? 33 : 32, 1, 1);
            var b = Create(h, tag, 1, 1);
            var backing = Backing(h, b);
            Assert.IsNull(h.StoreComplexArrayIdentity(b, 0, tag, Scalar(tag, 1), Scalar(tag, 2)));
            var before = State(h);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,
                h.AppendComplexArrayIdentity(a, tag, Scalar(tag, 3), Zero));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, h.PushManyComplexArrayIdentity(a, other, tag, -1));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, h.ConcatComplexArrayIdentities(a, other, tag, out var wrong));
            Assert.AreEqual(Zero, wrong);
            h.Write(backing, 5, FromInt64(1)); // malformed nonnormalized F27
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, h.PushManyComplexArrayIdentity(a, b, tag, -1));
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, h.CopyComplexArrayIdentity(b, tag, out wrong));
            Assert.AreEqual(Zero, wrong);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, h.SliceComplexArrayIdentity(b, 0, 1, tag, out wrong));
            Assert.AreEqual(Zero, wrong);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, h.ConcatComplexArrayIdentities(a, b, tag, out wrong));
            Assert.AreEqual(Zero, wrong);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, h.PopManyComplexArrayIdentity(b, 1, tag, out wrong));
            Assert.AreEqual(Zero, wrong);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, h.PopComplexArrayIdentity(b, tag, out var r, out var i));
            Assert.AreEqual((Zero, Zero), (r,i));
            Assert.AreEqual(before, State(h));
            Size(h, a, tag, 1, 3);
            Size(h, b, tag, 1, 1);
            h.Write(backing, 5, Scalar(tag, 2));
            Drop(h, a, b, other);
        }
    }
    /// <summary>Verifies shrinking across page boundary reclaims whole tail pages and uses element capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShrinkingAcrossPageBoundaryReclaimsWholeTailPagesAndUsesElementCapacity()
    {
        foreach (int tag in Tags)
        {
            var h = Heap();
            var a = Create(h, tag, 1092, 1500);
            Assert.IsNull(h.StoreComplexArrayIdentity(a, 1091, tag, Scalar(tag, 1), Scalar(tag, 2)));
            Assert.IsNull(h.PopComplexArrayIdentity(a, tag, out var r, out var i));
            Assert.AreEqual((Scalar(tag, 1), Scalar(tag, 2)), (r,i));
            var before = h.MappedPages;
            Assert.IsNull(h.ShrinkComplexArrayIdentity(a, tag));
            Size(h, a, tag, 1091, 1091);
            Assert.IsLessThan(before, h.MappedPages);
            Assert.IsNull(h.ClearComplexArrayIdentity(a, tag));
            Assert.IsNull(h.ShrinkComplexArrayIdentity(a, tag));
            Size(h, a, tag, 0, 0);
            Assert.IsNull(h.PushComplexArrayIdentity(a, tag, Scalar(tag, 3), Scalar(tag, 4)));
            Cell(h, a, tag, 0, 3, 4);
            Drop(h, a);
        }
    }
}
