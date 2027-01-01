using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm adaptive push behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmAdaptivePushTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const int Frames = ExpandedVmMemoryProfile.FrameCount;
    /// <summary>Verifies allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHandle Allocate(ExpandedVmHeap heap, int words)
    {
        Assert.IsTrue(heap.TryAllocate(words, out var h));
        return h;
    }
    /// <summary>Verifies create behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHandle Create(ExpandedVmHeap heap, int capacity, int? length = null, int tag = 27)
    {
        var h = Allocate(heap, capacity + 3);
        heap.Write(h, 0, FromInt64(length ?? capacity));
        heap.Write(h, 1, FromInt64(capacity));
        heap.Write(h, 2, FromInt64(tag));
        return h;
    }
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Read(ExpandedVmHeap heap, ExpandedVmHandle h, int offset) =>
        ToInt64(heap.Read(h, offset));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies limited behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="frames">The frames the scenario value supplied by this test or contract helper.</param>
    /// <param name="memory">The memory the value produced by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHeap Limited(int pages, int frames, out ExpandedVmMemory memory)
    {
        memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, (pages + 1) * Page,
            ExpandedVmMemoryProfile.LogicalWords)) { AdaptiveMetrics = new() };
        // Occupy frames outside the tested heap, leaving exactly the requested budget.
        for (int i = 1; i <= Frames - frames; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, FromInt64(0));
        }
        Assert.AreEqual(frames, heap.FreeFrames);
        return heap;
    }
    /// <summary>Verifies reconcile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="m">The m the scenario value supplied by this test or contract helper.</param>
    
    private static void Reconcile(ExpandedVmAdaptiveMetrics m)
    {
        Assert.AreEqual(m.Attempts, m.Failures + m.SpareSuccesses + m.GrowthSuccesses);
        Assert.AreEqual(m.Candidates, m.LogicalRejects + m.StagingRejects + m.AppendRejects + m.GrowthSuccesses);
        Assert.AreEqual(m.GrowthSuccesses + m.SpareSuccesses, m.AppendStores);
    }
    /// <summary>Verifies checked order rounding and clamped duplicates behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CheckedOrderRoundingAndClampedDuplicates()
    {
        // Executes a local helper step used by the surrounding test scenario.
                static int[] Options(int c) => ExpandedVmHeap.AdaptiveCandidates(c).Select(x => x.Capacity).ToArray();
        const int max = ExpandedVmMemoryProfile.MaximumSingleWordArrayCapacity;
        CollectionAssert.AreEqual(new[] { 1 }, Options(0));
        CollectionAssert.AreEqual(new[] { 3, 2 }, Options(1));
        CollectionAssert.AreEqual(new[] { 15, 10, 8 }, Options(5));
        CollectionAssert.AreEqual(new[] { max, 300000000 }, Options(200000000));
        CollectionAssert.AreEqual(new[] { max }, Options(max - 1));
        Assert.HasCount(0, Options(max));
    }
    /// <summary>Verifies logical fallback keeps aliases and last generation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalFallbackKeepsAliasesAndLastGeneration()
    {
        foreach (var (limit, expected, rejected) in new[] { (26, 15, 0), (21, 10, 1), (19, 8, 2), (18, 5, 3) })
        foreach (bool profile in new[] { false, true })
        {
            var heap = new ExpandedVmHeap(0, limit, 1, 1);
            if (profile) heap.AdaptiveMetrics = new();
            var h = Create(heap, 5);
            var packed = h.Pack();
            heap.Write(h, 7, FromInt64(-1));
            var before = State(heap);
            var trap = heap.PushAdaptive(h, 42, 27);
            if (expected == 5)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, trap);
                Assert.AreEqual(before, State(heap));
            }
            else Assert.IsNull(trap);
            Assert.IsTrue(heap.TryGetLiveHandle(packed, out var alias, out int words));
            Assert.AreEqual(h, alias);
            Assert.AreEqual(expected + 3, words);
            Assert.AreEqual(expected == 5 ? 5L : 6L, Read(heap, alias, 0));
            Assert.AreEqual((long)expected, Read(heap, alias, 1));
            Assert.AreEqual(-1L, Read(heap, alias, 7));
            if (expected != 5) Assert.AreEqual(42L, Read(heap, alias, 8));
            if (heap.AdaptiveMetrics is { } m)
            {
                Assert.AreEqual((long)rejected, m.LogicalRejects);
                Reconcile(m);
            }
            heap.ValidateAllocationInvariants();
            heap.Release(alias);
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.PushAdaptive(h, 0, 27));
        }
    }
    /// <summary>Verifies bad headers widths and fixed capacity reject in order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BadHeadersWidthsAndFixedCapacityRejectInOrder()
    {
        var heap = new ExpandedVmHeap { AdaptiveMetrics = new() };
        var shortBlock = Allocate(heap, 2);
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.PushAdaptive(shortBlock, 0, 0));
        var h = Create(heap, 1, 0, -1);
        heap.Write(h, 3, FromInt64(99));
        heap.Write(h, 0, FromInt64(2));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PushAdaptive(h, 2, 28));
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.PushAdaptive(h, 2, 1));
        heap.Write(h, 0, FromInt64(0));
        heap.Write(h, 1, FromInt64(2));
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.PushAdaptive(h, 0, 1));
        heap.Write(h, 1, FromInt64(1));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.PushAdaptive(h, -2, 1));
        Assert.AreEqual(99L, Read(heap, h, 3));
        Assert.IsNull(heap.PushAdaptive(h, -1, 1));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.PushAdaptive(h, 2, 1));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushAdaptive(h, 1, 1));
        Assert.AreEqual(-1L, Read(heap, h, 3));
        Assert.AreEqual(-1L, Read(heap, h, 2));
        Assert.AreEqual(1L, Read(heap, h, 0));
        Reconcile(heap.AdaptiveMetrics!);
    }
    /// <summary>Verifies cold spare payload does not relocate or publish length on failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ColdSparePayloadDoesNotRelocateOrPublishLengthOnFailure()
    {
        var heap = Limited(2, 1, out var memory);
        var h = Create(heap, 727, 726);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushAdaptive(h, 0, 27));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(726L, Read(heap, h, 0));
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(Page).State);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PushAdaptive(h, 0, 27));
        Assert.AreEqual(727L, Read(heap, h, 0));
        Assert.AreEqual(ExpandedVmPageState.Resident, memory.Lookup(Page).State);
        Assert.AreEqual(0L, heap.AdaptiveMetrics!.Candidates);
        heap.ValidateAllocationInvariants();
        Reconcile(heap.AdaptiveMetrics!);
    }
    /// <summary>Verifies split header on empty growth needs one more frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SplitHeaderOnEmptyGrowthNeedsOneMoreFrame()
    {
        foreach (int frames in new[] { 1, 2 })
        {
            var heap = Limited(2, frames, out _);
            var neighbor = Allocate(heap, 724);
            heap.Write(neighbor, 723, FromInt64(-42));
            var h = Create(heap, 0);
            var before = State(heap);
            var fault = heap.PushAdaptive(h, 7, 27);
            if (frames == 1)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, fault);
                Assert.AreEqual(before, State(heap));
                Assert.AreEqual(0L, Read(heap, h, 1));
            }
            else
            {
                Assert.IsNull(fault);
                Assert.AreEqual(1L, Read(heap, h, 1));
                Assert.AreEqual(7L, Read(heap, h, 3));
            }
            Assert.AreEqual(-42L, Read(heap, neighbor, 723));
        }
    }
    /// <summary>Verifies spare store cannot dirty payload before missing length page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpareStoreCannotDirtyPayloadBeforeMissingLengthPage()
    {
        var heap = Limited(2, 1, out var memory);
        Allocate(heap, 728);
        var h = Allocate(heap, 4);
        heap.Write(h, 1, FromInt64(1));
        heap.Write(h, 2, FromInt64(-27));
        heap.Write(h, 3, FromInt64(-9));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushAdaptive(h, 0, 27));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(-9L, Read(heap, h, 3));
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(728).State);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PushAdaptive(h, 0, 27));
        Assert.AreEqual(0L, Read(heap, h, 3));
        Assert.AreEqual(1L, Read(heap, h, 0));
    }
    /// <summary>Verifies physical rejection retries first fit in earlier gap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PhysicalRejectionRetriesFirstFitInEarlierGap()
    {
        var heap = Limited(3, 2, out var memory);
        var h = Create(heap, 362);
        for (int i = 0; i < 362; i++) heap.Write(h, i + 3, FromInt64(i + 1));
        var gap = Allocate(heap, 727);
        var blocker = Allocate(heap, 2);
        heap.Release(gap);
        heap.GrowthMetrics = new();
        Assert.IsNull(heap.PushAdaptive(h, 19, 27));
        var m = heap.AdaptiveMetrics!;
        Assert.AreEqual(1L, m.StagingRejects);
        Assert.AreEqual(1L, m.Double);
        Assert.AreEqual(724L, Read(heap, h, 1));
        for (int i = 0; i < 362; i++) Assert.AreEqual(i + 1L, Read(heap, h, i + 3));
        Assert.AreEqual(19L, Read(heap, h, 365));
        Assert.AreEqual(0L, Read(heap, blocker, 0));
        Assert.AreEqual(ExpandedVmPageState.Unmapped, memory.Lookup(2 * Page).State);
        Assert.AreEqual(362L, m.CopyReads);
        Assert.AreEqual(362L, m.NonzeroCopies);
        Assert.AreEqual(0L, heap.GrowthMetrics!.PayloadWordsExamined);
        Assert.AreEqual(0L, heap.GrowthMetrics!.Relocations);
        Reconcile(m);
    }
    /// <summary>Verifies source frame funds only post detach append behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceFrameFundsOnlyPostDetachAppend()
    {
        var heap = Limited(5, 1, out var memory);
        var h = Create(heap, 726);
        heap.Write(h, 728, FromInt64(-42));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushAdaptive(h, 0, 27));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(3L, heap.AdaptiveMetrics!.StagingRejects);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PushAdaptive(h, 0, 27));
        Assert.AreEqual(2178L, Read(heap, h, 1));
        Assert.AreEqual(727L, Read(heap, h, 0));
        Assert.AreEqual(-42L, Read(heap, h, 728));
        Assert.AreEqual(0L, Read(heap, h, 729));
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(2, heap.ResidentPages);
        Reconcile(heap.AdaptiveMetrics!);
    }
    /// <summary>Verifies shared pages cannot pay for cold append behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedPagesCannotPayForColdAppend()
    {
        var heap = Limited(5, 3, out var memory);
        var left = Allocate(heap, 1);
        var h = Create(heap, 726);
        var right = Allocate(heap, 728);
        heap.Write(left, 0, FromInt64(41));
        heap.Write(right, 0, FromInt64(-42));
        var before = State(heap);
        // Executes a local helper step used by the surrounding test scenario.
                ExpandedVmPageLookup[] Mapping() => Enumerable.Range(0, 5).Select(i => memory.Lookup(i * Page)).ToArray();
        var mapping = Mapping();
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushAdaptive(h, 0, 27));
        Assert.AreEqual(before, State(heap));
        CollectionAssert.AreEqual(mapping, Mapping());
        heap.ValidateAllocationInvariants();
        Assert.AreEqual(3L, heap.AdaptiveMetrics!.AppendRejects);
        Assert.AreEqual(726L, Read(heap, h, 0));
        Assert.AreEqual(726L, Read(heap, h, 1));
        for (int i = 3; i < 729; i++) Assert.AreEqual(0L, Read(heap, h, i));
        Assert.AreEqual(41L, Read(heap, left, 0));
        Assert.AreEqual(-42L, Read(heap, right, 0));
        // The rejected reservations must leave the entire tail available.
        var tail = Allocate(heap, 3 * Page);
        heap.Write(tail, 0, FromInt64(1));
        Assert.AreEqual(1L, ToInt64(memory.Read(2 * Page)));
        Reconcile(heap.AdaptiveMetrics!);
    }
    /// <summary>Verifies sparse growth skips cold pages and preserves zeroes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SparseGrowthSkipsColdPagesAndPreservesZeroes()
    {
        // The source ends at address 1461 (exclusive). Its last three words
        // share page 2 with the replacement header at addresses 1461..1463.
        // Writing that header makes those zeroes resident before the copy scan.
        CheckSparseGrowth(1458, 729L);
    }
    /// <summary>Verifies page aligned replacement leaves source tail cold behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PageAlignedReplacementLeavesSourceTailCold()
    {
        // With the header included, the source occupies exactly two pages.
        CheckSparseGrowth(1455, 726L);
    }
    /// <summary>Verifies check sparse growth behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="expectedCopyReads">The expected copy reads the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckSparseGrowth(int capacity, long expectedCopyReads)
    {
        var heap = Limited(9, 2, out var memory);
        var h = Create(heap, capacity);
        int tail = capacity + 2;
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(tail).State);
        Assert.IsNull(heap.PushAdaptive(h, 17, 27));
        Assert.AreEqual(capacity + 1L, Read(heap, h, 0));
        Assert.AreEqual(3L * capacity, Read(heap, h, 1));
        Assert.AreEqual(0L, Read(heap, h, tail));
        Assert.AreEqual(17L, Read(heap, h, tail + 1));
        Assert.AreEqual(ExpandedVmPageState.Unmapped, memory.Lookup(Page).State);
        Assert.AreEqual(ExpandedVmPageState.Resident, memory.Lookup(2 * Page).State);
        var m = heap.AdaptiveMetrics!;
        Assert.AreEqual(726L, m.PreflightReads);
        Assert.AreEqual(expectedCopyReads, m.CopyReads);
        Assert.AreEqual(0L, m.NonzeroCopies);
        Assert.AreEqual(2, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
        Reconcile(m);
    }
    /// <summary>Verifies interleaved cases match c4 b including expected exhaustion behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InterleavedCasesMatchC4BIncludingExpectedExhaustion()
    {
        foreach (int count in new[] { 2, 3 })
        {
            var heap = Limited(count + 1, count + 1, out _);
            var arrays = new ExpandedVmHandle[count];
            for (int k = 0; k < count; k++)
            {
                var literal = Create(heap, 0);
                arrays[k] = Create(heap, 0);
                heap.Release(literal);
            }
            var lengths = new int[count];
            TernaryVmTrap? fault = null;
            for (int i = 1; i <= 726 && fault == null; i++)
                for (int k = 0; k < count; k++)
                {
                    fault = heap.PushAdaptive(arrays[k], (k + 1) * i, 27);
                    if (fault != null) break;
                    lengths[k]++;
                }
            var m = heap.AdaptiveMetrics!;
            if (count == 2)
            {
                Assert.IsNull(fault);
                Assert.AreEqual(11L, m.Triple);
                Assert.AreEqual(1L, m.Double);
                Assert.AreEqual(1L, m.ThreeHalves);
                Assert.AreEqual(1214L, m.LiveElementsRelocated);
            }
            else
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, fault);
                CollectionAssert.AreEqual(new[] { 487, 487, 486 }, lengths);
                Assert.AreEqual(4L, m.LogicalRejects);
                Assert.AreEqual(21L, m.GrowthSuccesses);
            }
            heap.ValidateAllocationInvariants();
            for (int k = 0; k < count; k++)
            {
                Assert.AreEqual((long)lengths[k], Read(heap, arrays[k], 0));
                for (int i = 1; i <= lengths[k]; i++)
                    Assert.AreEqual((long)(k + 1) * i, Read(heap, arrays[k], i + 2));
            }
            Reconcile(m);
        }
    }
    /// <summary>Verifies float adaptive logical fallback uses identical geometry and stable handles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatAdaptiveLogicalFallbackUsesIdenticalGeometryAndStableHandles()
    {
        foreach (int tag in new[] { 30, 31 })
        foreach (var (limit, expected, rejected) in new[] { (26, 15, 0), (21, 10, 1), (19, 8, 2), (18, 5, 3) })
        foreach (bool profile in new[] { false, true })
        {
            int formatId = tag == 30 ? 1 : 0;
            var format = TernaryVmFloatCodec.ReferenceFormat(formatId);
            long zero = ToInt64(TernaryVmFloatCodec.EncodeReference(
                Triad.Float.TernaryFloat.Finite(format, 0, format.Emin)));
            long nan = ToInt64(TernaryVmFloatCodec.EncodeReference(Triad.Float.TernaryFloat.NaN(format)));
            var heap = new ExpandedVmHeap(0, limit, 1, 1);
            if (profile) heap.AdaptiveMetrics = new();
            var h = Create(heap, 5, tag: tag);
            heap.Write(h, 7, FromInt64(nan));
            var packed = h.Pack();
            var before = State(heap);
            var fault = heap.PushAdaptive(h, zero, tag);
            if (expected == 5)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, fault);
                Assert.AreEqual(before, State(heap));
            }
            else
            {
                Assert.IsNull(fault);
                Assert.AreEqual(0L, Read(heap, h, 8)); // canonical scalar zero converted on append
            }
            Assert.IsTrue(heap.TryGetLiveHandle(packed, out var alias, out int words));
            Assert.AreEqual(h, alias);
            Assert.AreEqual(expected + 3, words);
            Assert.AreEqual(expected == 5 ? 5L : 6L, Read(heap, h, 0));
            Assert.AreEqual((long)expected, Read(heap, h, 1));
            Assert.AreEqual((long)tag, Read(heap, h, 2));
            Assert.AreEqual(nan, Read(heap, h, 7));
            if (heap.AdaptiveMetrics is { } m)
            {
                Assert.AreEqual((long)rejected, m.LogicalRejects);
                Reconcile(m);
            }
            heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies float adaptive frame preflight charges zero append and preserves source behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatAdaptiveFramePreflightChargesZeroAppendAndPreservesSource()
    {
        foreach (int tag in new[] { 30, 31 })
        {
            var format = TernaryVmFloatCodec.ReferenceFormat(tag == 30 ? 1 : 0);
            long zero = ToInt64(TernaryVmFloatCodec.EncodeReference(
                Triad.Float.TernaryFloat.Finite(format, 0, format.Emin)));
            long infinity = ToInt64(TernaryVmFloatCodec.EncodeReference(Triad.Float.TernaryFloat.PositiveInfinity(format)));
            var heap = Limited(5, 1, out var memory);
            var h = Create(heap, 726, tag: tag);
            heap.Write(h, 728, FromInt64(infinity));
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushAdaptive(h, zero, tag));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(726L, Read(heap, h, 0));
            Assert.AreEqual(infinity, Read(heap, h, 728));
            Assert.AreEqual(3L, heap.AdaptiveMetrics!.StagingRejects);
            memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
            Assert.IsNull(heap.PushAdaptive(h, zero, tag));
            Assert.AreEqual(2178L, Read(heap, h, 1));
            Assert.AreEqual(727L, Read(heap, h, 0));
            Assert.AreEqual(infinity, Read(heap, h, 728));
            Assert.AreEqual(0L, Read(heap, h, 729));
            Assert.AreEqual(0, heap.FreeFrames);
            Assert.AreEqual(2, heap.ResidentPages);
            Reconcile(heap.AdaptiveMetrics!);
            heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies char adaptive logical fallback uses identical geometry and stable handles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CharAdaptiveLogicalFallbackUsesIdenticalGeometryAndStableHandles()
    {
        const int tag = ExpandedVmMemoryProfile.CharArrayTag;
        foreach (var (limit, expected, rejected) in new[] { (26, 15, 0), (21, 10, 1), (19, 8, 2), (18, 5, 3) })
        foreach (bool profile in new[] { false, true })
        {
            var heap = new ExpandedVmHeap(0, limit, 1, 1);
            if (profile) heap.AdaptiveMetrics = new();
            var h = Create(heap, 5, tag: tag);
            var packed = h.Pack();
            heap.Write(h, 7, FromInt64(0x1F600));
            var before = State(heap);
            var fault = heap.PushAdaptive(h, 0, tag);
            if (expected == 5)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, fault);
                Assert.AreEqual(before, State(heap));
            }
            else
            {
                Assert.IsNull(fault);
                Assert.AreEqual(0L, Read(heap, h, 8));
            }
            Assert.IsTrue(heap.TryGetLiveHandle(packed, out var alias, out int words));
            Assert.AreEqual(h, alias);
            Assert.AreEqual(expected + 3, words);
            Assert.AreEqual(expected == 5 ? 5L : 6L, Read(heap, alias, 0));
            Assert.AreEqual((long)expected, Read(heap, alias, 1));
            Assert.AreEqual((long)tag, Read(heap, alias, 2));
            Assert.AreEqual(0x1F600L, Read(heap, alias, 7));
            if (heap.AdaptiveMetrics is { } m)
            {
                Assert.AreEqual((long)rejected, m.LogicalRejects);
                Reconcile(m);
            }
            heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies char adaptive frame preflight requires backing for explicit nul behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CharAdaptiveFramePreflightRequiresBackingForExplicitNul()
    {
        const int tag = ExpandedVmMemoryProfile.CharArrayTag;
        var heap = Limited(5, 1, out var memory);
        var h = Create(heap, 726, tag: tag);
        heap.Write(h, 728, FromInt64(0x10FFFF));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushAdaptive(h, 0, tag));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(726L, Read(heap, h, 0));
        Assert.AreEqual(0x10FFFFL, Read(heap, h, 728));
        Assert.AreEqual(3L, heap.AdaptiveMetrics!.StagingRejects);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PushAdaptive(h, 0, tag));
        Assert.AreEqual(2178L, Read(heap, h, 1));
        Assert.AreEqual(727L, Read(heap, h, 0));
        Assert.AreEqual(0x10FFFFL, Read(heap, h, 728));
        Assert.AreEqual(0L, Read(heap, h, 729));
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(2, heap.ResidentPages);
        Reconcile(heap.AdaptiveMetrics!);
        heap.ValidateAllocationInvariants();
    }
}
