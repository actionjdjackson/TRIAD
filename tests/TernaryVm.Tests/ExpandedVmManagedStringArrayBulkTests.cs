using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array bulk behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayBulkTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber value) => ExpandedVmHandle.Unpack(value);
    /// <summary>Verifies count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Count(ExpandedVmHeap heap, TritNumber value) => ToInt64(heap.Read(H(value), 0));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages, heap.FreeFrames, heap.ReservedTableEntries);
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
    /// <summary>Verifies string behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber String(ExpandedVmHeap heap, string text)
    {
        Assert.IsNull(heap.CreateString(Utf9TEncoding.Instance.Encode(text), out var s));
        return s;
    }
    /// <summary>Verifies raw behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHandle Raw(ExpandedVmHeap heap, int words)
    {
        Assert.IsTrue(heap.TryAllocate(words, out var h));
        return h;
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
    /// <summary>Verifies empty behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    
    private static void Empty(ExpandedVmHeap heap)
    {
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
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
    /// <summary>Verifies bulk candidates clamp deduplicate and respect selected factor behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkCandidatesClampDeduplicateAndRespectSelectedFactor()
    {
        // Executes a local helper step used by the surrounding test scenario.
                static int[] Options(int capacity, int required, long policy) =>
            ExpandedVmHeap.ManagedStringArrayBulkCandidates(capacity, required, policy).ToArray();
        const int max = ExpandedVmMemoryProfile.LogicalWords - 4;
        CollectionAssert.AreEqual(new[] {30, 23}, Options(10, 23, -1));
        CollectionAssert.AreEqual(new[] {30, 20, 15}, Options(10, 11, -1));
        CollectionAssert.AreEqual(new[] {8}, Options(5, 6, 1));
        CollectionAssert.AreEqual(new[] {10}, Options(5, 6, 2));
        CollectionAssert.AreEqual(new[] {15}, Options(5, 6, 3));
        CollectionAssert.AreEqual(new[] {19}, Options(0, 19, -1));
        CollectionAssert.AreEqual(new[] {max}, Options(max - 1, max, -1));
        Assert.HasCount(0, Options(5, 6, 0));
        Assert.HasCount(0, Options(5, 5, -1));
    }
    /// <summary>Verifies bulk parent profile separates new parents relocation and failed preflight behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkParentProfileSeparatesNewParentsRelocationAndFailedPreflight()
    {
        var metrics = new ExpandedVmGrowthMetrics();
        var heap = new ExpandedVmHeap(enableStringOwnership: true) { GrowthMetrics = metrics };
        var a = Array(heap, 2, 2);
        var empty = Array(heap, 0, 0);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushManyManagedStrings(a, a, 0));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PopManyManagedStrings(a, 3, out _));
        Assert.AreEqual(2L, metrics.ManagedStringArrayParentAllocations);
        Assert.AreEqual(10L, metrics.ManagedStringArrayParentInitialWords);
        Assert.AreEqual(0L, metrics.ManagedStringArrayBulkRelocations);
        Assert.AreEqual(0L, metrics.ManagedStringArrayBulkPushSuccesses);
        Assert.AreEqual(0L, metrics.ManagedStringArrayBulkPopSuccesses);

        Assert.IsNull(heap.PushManyManagedStrings(a, a, 2));
        Assert.IsNull(heap.PushManyManagedStrings(a, empty, 2));
        Assert.IsNull(heap.PopManyManagedStrings(a, 2, out var tail));
        Assert.IsNull(heap.PopManyManagedStrings(a, 0, out var zeroTail));
        Assert.AreEqual(4L, metrics.ManagedStringArrayParentAllocations);
        Assert.AreEqual(20L, metrics.ManagedStringArrayParentInitialWords);
        Assert.AreEqual(1L, metrics.ManagedStringArrayBulkRelocations);
        Assert.AreEqual(8L, metrics.ManagedStringArrayBulkReplacementWords);
        Assert.AreEqual(2L, metrics.ManagedStringArrayBulkPushSuccesses);
        Assert.AreEqual(2L, metrics.ManagedStringArrayBulkPopSuccesses);
        Assert.AreEqual(0L, metrics.ManagedStringArrayParentReleases);
        // The previous scalar growth schema is intentionally not redefined.
        Assert.AreEqual(0L, metrics.Requests);
        Assert.AreEqual(0L, metrics.Relocations);

        Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
        ReleaseArray(heap, a);
        Assert.AreEqual(0L, metrics.ManagedStringArrayParentReleases);
        ReleaseArray(heap, a);
        ReleaseArray(heap, empty);
        ReleaseArray(heap, tail);
        ReleaseArray(heap, zeroTail);
        Assert.AreEqual(metrics.ManagedStringArrayParentAllocations, metrics.ManagedStringArrayParentReleases);
        Empty(heap);
    }
    /// <summary>Verifies fixed spare append and suffix transfer preserve parent and exact edges behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedSpareAppendAndSuffixTransferPreserveParentAndExactEdges()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 1, 5, true);
        var b = Array(heap, 3, 3);
        var x = String(heap, "😀");
        Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(b, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(b, 2, x));
        Assert.AreEqual(4L, Count(heap, x));
        Assert.IsNull(heap.PushManyManagedStrings(a, b, 0));
        Size(heap, a, 4, 5, true);
        Size(heap, b, 3, 3);
        Slots(heap, a, x, x, Zero, x, Zero);
        Slots(heap, b, x, Zero, x);
        Assert.AreEqual(6L, Count(heap, x));
        Assert.AreEqual(2L, Count(heap, a));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushManyManagedStrings(a, b, -1));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(6L, Count(heap, x));

        // An intentionally saturated count must not prevent a transfer.
        heap.Write(H(x), 0, FromInt64(ExpandedVmOwnershipWord.MaximumCount));
        Assert.IsNull(heap.PopManyManagedStrings(a, 3, out var suffix));
        Assert.AreEqual(ExpandedVmOwnershipWord.MaximumCount, Count(heap, x));
        heap.Write(H(x), 0, FromInt64(6));
        Size(heap, a, 1, 5, true);
        Size(heap, suffix, 3, 3);
        Slots(heap, a, x, Zero, Zero, Zero, Zero);
        Slots(heap, suffix, x, Zero, x);
        Assert.AreEqual(1L, Count(heap, suffix));
        Assert.AreEqual(2L, Count(heap, a));
        Assert.IsNull(heap.PopManyManagedStrings(a, 0, out var empty));
        Assert.AreNotEqual(a, empty);
        Size(heap, empty, 0, 0);
        Assert.IsNull(heap.PushManyManagedStrings(a, empty, -1));
        Size(heap, a, 1, 5, true);
        ReleaseArray(heap, empty);
        ReleaseArray(heap, b);
        ReleaseArray(heap, a);
        ReleaseArray(heap, a);
        Assert.AreEqual(3L, Count(heap, x));
        ReleaseArray(heap, suffix);
        Assert.AreEqual(1L, Count(heap, x));
        ReleaseString(heap, x);
        Empty(heap);
    }
    /// <summary>Verifies self append relocates only once without new identifier behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SelfAppendRelocatesOnlyOnceWithoutNewIdentifier()
    {
        var heap = new ExpandedVmHeap(identifierCount: 2, generationLimit: 1, enableStringOwnership: true);
        var a = Array(heap, 3, 3);
        var x = String(heap, "A");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 2, x));
        Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
        // All identifiers are issued. Self-append captures exactly the
        // original prefix, even when the original extent is detached.
        Assert.IsNull(heap.PushManyManagedStrings(a, a, -1));
        Size(heap, a, 6, 9);
        Slots(heap, a, x, Zero, x, x, Zero, x, Zero, Zero, Zero);
        Assert.AreEqual(5L, Count(heap, x));
        Assert.AreEqual(2L, Count(heap, a));
        Assert.AreEqual(2, heap.LiveCount);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PopManyManagedStrings(a, 3, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Size(heap, a, 6, 9);
        Assert.AreEqual(5L, Count(heap, x));
        ReleaseArray(heap, a);
        ReleaseArray(heap, a);
        ReleaseString(heap, x);
        Empty(heap);
    }
    /// <summary>Verifies adaptive logical fallback uses adjusted candidates and is atomic on failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveLogicalFallbackUsesAdjustedCandidatesAndIsAtomicOnFailure()
    {
        // 9 + 6 + 5 live words; candidates 15, 10, 8 need 19, 14, 12 words.
        foreach (var (limit, capacity) in new[] { (39, 15), (34, 10), (32, 8), (31, 0) })
        {
            var metrics = new ExpandedVmGrowthMetrics();
            var heap = new ExpandedVmHeap(0, limit, identifierCount: 3, generationLimit: 1, enableStringOwnership: true)
                { GrowthMetrics = metrics };
            var a = Array(heap, 5, 5);
            var b = Array(heap, 2, 2);
            var x = String(heap, "A");
            Assert.IsNull(heap.StoreManagedStringElement(a, 4, x));
            Assert.IsNull(heap.StoreManagedStringElement(b, 0, x));
            Assert.IsNull(heap.StoreManagedStringElement(b, 1, x));
            var before = State(heap);
            var trap = heap.PushManyManagedStrings(a, b, -1);
            long rejected = capacity switch { 15 => 0, 10 => 1, 8 => 2, _ => 3 };
            Assert.AreEqual(rejected + (capacity == 0 ? 0 : 1), metrics.ManagedStringArrayBulkCandidateAttempts);
            Assert.AreEqual(rejected, metrics.ManagedStringArrayBulkLogicalRejects);
            Assert.AreEqual(0L, metrics.ManagedStringArrayBulkPhysicalRejects);
            Assert.AreEqual(capacity is 10 or 8 ? 1L : 0L, metrics.ManagedStringArrayBulkFallbackRelocations);
            if (capacity == 0)
            {
                Assert.AreEqual("words", metrics.TerminalArrayFailure?.Cause);
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, trap);
                Assert.AreEqual(before, State(heap));
                Size(heap, a, 5, 5);
                Assert.AreEqual(4L, Count(heap, x));
            }
            else
            {
                Assert.IsNull(trap);
                Assert.IsNull(metrics.TerminalArrayFailure);
                Size(heap, a, 7, capacity);
                Assert.AreEqual(6L, Count(heap, x));
                Assert.AreEqual(x, heap.Read(H(a), 9));
                Assert.AreEqual(x, heap.Read(H(a), 10));
            }
            Size(heap, b, 2, 2);
            Slots(heap, b, x, x);
            heap.ValidateAllocationInvariants();
            ReleaseArray(heap, a);
            ReleaseArray(heap, b);
            ReleaseString(heap, x);
            Empty(heap);
        }
    }
    /// <summary>Verifies spare append preflights every cold page before retaining behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpareAppendPreflightsEveryColdPageBeforeRetaining()
    {
        var heap = Limited(5, 3, out var memory);
        var a = Array(heap, 0, 2 * Page, true);
        var b = Array(heap, Page + 1, Page + 1);
        var x = String(heap, "A");
        Assert.IsNull(heap.StoreManagedStringElement(b, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(b, Page, x));
        Assert.AreEqual(0, heap.FreeFrames);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushManyManagedStrings(a, b, 0));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(3L, Count(heap, x));
        Size(heap, a, 0, 2 * Page, true);
        Assert.AreEqual(Zero, heap.Read(H(a), 4));
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(Page).State);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PushManyManagedStrings(a, b, 0));
        Size(heap, a, Page + 1, 2 * Page, true);
        Assert.AreEqual(x, heap.Read(H(a), 4));
        Assert.AreEqual(x, heap.Read(H(a), 4 + Page));
        Assert.AreEqual(5L, Count(heap, x));
        ReleaseArray(heap, a);
        ReleaseArray(heap, b);
        ReleaseString(heap, x);
        Empty(heap);
    }
    /// <summary>Verifies growth append may spend only exclusive detached source frames behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowthAppendMaySpendOnlyExclusiveDetachedSourceFrames()
    {
        foreach (bool shared in new[] { false, true })
        {
            var heap = Limited(6, 3, out var memory);
            ExpandedVmHandle left = default;
            if (shared)
            {
                left = Raw(heap, 1);
                heap.Write(left, 0, FromInt64(41));
            }
            var a = Array(heap, Page - 4, Page - 4);
            var b = Array(heap, 1, 1);
            var x = String(heap, "A");
            Assert.IsNull(heap.StoreManagedStringElement(b, 0, x));
            var filler = Raw(heap, Page - 10 - (shared ? 1 : 0));
            Assert.AreEqual(1, heap.FreeFrames);
            var before = State(heap);
            var trap = heap.PushManyManagedStrings(a, b, -1);
            if (shared)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, trap);
                Assert.AreEqual(before, State(heap));
                Size(heap, a, Page - 4, Page - 4);
                Assert.AreEqual(2L, Count(heap, x));
                // Canonical zero does not require the cold append page.
                Assert.IsNull(heap.StoreManagedStringElement(b, 0, Zero));
                Assert.IsNull(heap.PushManyManagedStrings(a, b, -1));
                Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(3 * Page).State);
                Assert.AreEqual(Zero, heap.Read(H(a), Page));
            }
            else
            {
                Assert.IsNull(trap);
                Assert.AreEqual(ExpandedVmPageState.Unmapped, memory.Lookup(0).State);
                Assert.AreEqual(ExpandedVmPageState.Resident, memory.Lookup(3 * Page).State);
                Assert.AreEqual(x, heap.Read(H(a), Page));
                Assert.AreEqual(3L, Count(heap, x));
            }
            Size(heap, a, Page - 3, 3 * (Page - 4));
            Assert.AreEqual(0, heap.FreeFrames);
            ReleaseArray(heap, a);
            ReleaseArray(heap, b);
            ReleaseString(heap, x);
            heap.Release(filler);
            if (shared)
            {
                Assert.AreEqual(41L, ToInt64(heap.Read(left, 0)));
                heap.Release(left);
            }
            Empty(heap);
        }
    }
    /// <summary>Verifies physical staging fallback can select an earlier gap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PhysicalStagingFallbackCanSelectAnEarlierGap()
    {
        var heap = Limited(4, 2, out _);
        var metrics = new ExpandedVmGrowthMetrics();
        heap.GrowthMetrics = metrics;
        var a = Array(heap, 361, 361);
        var b = Array(heap, 1, 1);
        var x = String(heap, "A");
        Assert.IsNull(heap.StoreManagedStringElement(a, 360, x));
        Assert.IsNull(heap.StoreManagedStringElement(b, 0, x));
        var gap = Raw(heap, 727);
        var blocker = Raw(heap, 2);
        heap.Release(gap);
        // Triple would stage header and last prefix slot on two cold
        // pages; double fits the earlier gap with just one cold page.
        Assert.AreEqual(1, heap.FreeFrames);
        Assert.IsNull(heap.PushManyManagedStrings(a, b, -1));
        Assert.AreEqual(2L, metrics.ManagedStringArrayBulkCandidateAttempts);
        Assert.AreEqual(0L, metrics.ManagedStringArrayBulkLogicalRejects);
        Assert.AreEqual(1L, metrics.ManagedStringArrayBulkPhysicalRejects);
        Assert.AreEqual(1L, metrics.ManagedStringArrayBulkFallbackRelocations);
        Size(heap, a, 362, 722);
        Assert.AreEqual(x, heap.Read(H(a), 364));
        Assert.AreEqual(x, heap.Read(H(a), 365));
        Assert.AreEqual(4L, Count(heap, x));
        Size(heap, b, 1, 1);
        Slots(heap, b, x);
        ReleaseArray(heap, a);
        ReleaseArray(heap, b);
        ReleaseString(heap, x);
        heap.Release(blocker);
        Empty(heap);
    }
    /// <summary>Verifies pop allocation failure leaves suffix and identifier untouched behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopAllocationFailureLeavesSuffixAndIdentifierUntouched()
    {
        var heap = Limited(5, 2, out var memory);
        var a = Array(heap, Page - 4, Page - 4);
        var x = String(heap, "A");
        Assert.IsNull(heap.StoreManagedStringElement(a, Page - 5, x));
        var filler = Raw(heap, Page - 5);
        Assert.AreEqual(0, heap.FreeFrames);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.PopManyManagedStrings(a, Page - 4, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Size(heap, a, Page - 4, Page - 4);
        Assert.AreEqual(x, heap.Read(H(a), Page - 1));
        Assert.AreEqual(2L, Count(heap, x));
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.PopManyManagedStrings(a, Page - 4, out var suffix));
        Assert.AreEqual(filler.Identifier + 1, H(suffix).Identifier);
        Size(heap, a, 0, Page - 4);
        Size(heap, suffix, Page - 4, Page - 4);
        Assert.AreEqual(Zero, heap.Read(H(a), Page - 1));
        Assert.AreEqual(x, heap.Read(H(suffix), Page - 1));
        Assert.AreEqual(2L, Count(heap, x));
        ReleaseArray(heap, a);
        ReleaseArray(heap, suffix);
        ReleaseString(heap, x);
        heap.Release(filler);
        Empty(heap);
    }
    /// <summary>Verifies aggregate overflow invalid operands and corrupt slots fail closed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AggregateOverflowInvalidOperandsAndCorruptSlotsFailClosed()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Array(heap, 1, 1);
        var b = Array(heap, 3, 3);
        var x = String(heap, "A");
        var y = String(heap, "B");
        Assert.IsNull(heap.StoreManagedStringElement(b, 0, y));
        Assert.IsNull(heap.StoreManagedStringElement(b, 1, x));
        Assert.IsNull(heap.StoreManagedStringElement(b, 2, x));
        var before = State(heap);
        long maximum = ExpandedVmOwnershipWord.MaximumCount;
        heap.Write(H(x), 0, FromInt64(maximum - 1));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.PushManyManagedStrings(a, b, -1));
        Assert.AreEqual(maximum - 1, Count(heap, x));
        Assert.AreEqual(2L, Count(heap, y));
        heap.Write(H(x), 0, FromInt64(3));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, heap.PushManyManagedStrings(a, b, 4294967296L));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushManyManagedStrings(a, b, 0));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PushManyManagedStrings(a, x, -1));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PopManyManagedStrings(b, -1, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PopManyManagedStrings(b, 4294967296L, out failed));
        Assert.AreEqual(Zero, failed);
        heap.Write(H(x), 0, FromInt64(1));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.PopManyManagedStrings(b, 2, out failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.PushManyManagedStrings(a, b, -1));
        heap.Write(H(x), 0, FromInt64(3));
        heap.Write(H(b), 6, a); // a parent cannot occupy a string slot
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PushManyManagedStrings(a, b, -1));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PopManyManagedStrings(b, 1, out failed));
        Assert.AreEqual(Zero, failed);
        heap.Write(H(b), 6, x);
        Assert.AreEqual(before, State(heap));
        Size(heap, a, 1, 1);
        Size(heap, b, 3, 3);
        Slots(heap, b, y, x, x);
        ReleaseArray(heap, a);
        ReleaseArray(heap, b);
        ReleaseString(heap, x);
        ReleaseString(heap, y);
        Empty(heap);
    }
    /// <summary>Verifies randomized bulk operations match independent list and capacity model behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RandomizedBulkOperationsMatchIndependentListAndCapacityModel()
    {
        foreach (bool profile in new[] { false, true })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            if (profile) heap.GrowthMetrics = new();
            var a = Array(heap, 0, 0);
            var b = Array(heap, 3, 3);
            var x = String(heap, "😀");
            var y = String(heap, "B");
            var batch = new[] { x, Zero, y };
            Assert.IsNull(heap.StoreManagedStringElement(b, 0, x));
            Assert.IsNull(heap.StoreManagedStringElement(b, 2, y));
            var model = new List<TritNumber>();
            int capacity = 0;
            var random = new Random(3676);
            for (int step = 0; step < 200; step++)
            {
                if (model.Count > 32 || (model.Count > 0 && random.Next(3) == 0))
                {
                    int remove = random.Next(model.Count + 1);
                    var expected = model.Skip(model.Count - remove).ToArray();
                    Assert.IsNull(heap.PopManyManagedStrings(a, remove, out var suffix));
                    Size(heap, suffix, remove, remove);
                    Slots(heap, suffix, expected);
                    model.RemoveRange(model.Count - remove, remove);
                    ReleaseArray(heap, suffix);
                }
                else
                {
                    bool self = model.Count > 0 && random.Next(2) == 0;
                    var incoming = self ? model.ToArray() : batch;
                    int policy = new[] { -1, 1, 2, 3 }[random.Next(4)];
                    int required = model.Count + incoming.Length;
                    if (required > capacity)
                    {
                        int geometric = policy switch { 1 => (3 * capacity + 1) / 2, 2 => 2 * capacity, _ => 3 * capacity };
                        capacity = Math.Max(required, geometric);
                    }
                    Assert.IsNull(heap.PushManyManagedStrings(a, self ? a : b, policy));
                    model.AddRange(incoming);
                }
                Size(heap, a, model.Count, capacity);
                Slots(heap, a, model.ToArray());
                if (model.Count < capacity) Assert.AreEqual(Zero, heap.Read(H(a), 4 + model.Count));
                Assert.AreEqual(2L + model.Count(s => s.Equals(x)), Count(heap, x));
                Assert.AreEqual(2L + model.Count(s => s.Equals(y)), Count(heap, y));
                heap.ValidateAllocationInvariants();
            }
            Assert.IsLessThanOrEqualTo(2, heap.ManagedStringArrayBulkScratchPeakEntries);
            ReleaseArray(heap, a);
            ReleaseArray(heap, b);
            ReleaseString(heap, x);
            ReleaseString(heap, y);
            Empty(heap);
        }
    }
    /// <summary>Verifies array pressure distinguishes identifier extent and frame failures behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArrayPressureDistinguishesIdentifierExtentAndFrameFailures()
    {
        var ids = new ExpandedVmHeap(0, 100, identifierCount: 1, enableStringOwnership: true)
            { GrowthMetrics = new() };
        var a = Array(ids, 1, 1);
        var before = State(ids);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, ids.CopyManagedStringArray(a, out _));
        Assert.AreEqual("identifiers", ids.GrowthMetrics!.TerminalArrayFailure?.Cause);
        Assert.AreEqual(before, State(ids));

        var gaps = new ExpandedVmHeap(0, 20, enableStringOwnership: true) { GrowthMetrics = new() };
        var left = Raw(gaps, 6);
        var b = Array(gaps, 4, 4);
        gaps.Release(left);
        before = State(gaps);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, gaps.PopManyManagedStrings(b, 4, out _));
        var gap = gaps.GrowthMetrics!.TerminalArrayFailure!;
        Assert.AreEqual("fragmentation", gap.Cause);
        Assert.AreEqual(12, gap.FreeWords);
        Assert.AreEqual(6, gap.LargestExtent);
        Assert.AreEqual(8, gap.RequestedWords);
        Assert.AreEqual(before, State(gaps));

        var pages = Limited(4, 1, out _);
        pages.GrowthMetrics = new();
        var c = Array(pages, 0, Page - 4);
        before = State(pages);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, pages.CopyManagedStringArray(c, out _));
        var frame = pages.GrowthMetrics!.TerminalArrayFailure!;
        Assert.AreEqual("frames", frame.Cause);
        Assert.AreEqual(1, frame.ColdFrames!.Value);
        Assert.AreEqual(0, frame.FreeFrames);
        Assert.AreEqual(before, State(pages));
    }
    /// <summary>Verifies exact first growth is opt in and falls back without publishing a rejection behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactFirstGrowthIsOptInAndFallsBackWithoutPublishingARejection()
    {
        foreach (int limit in new[] { 40, 16, 15 })
        {
            var heap = new ExpandedVmHeap(0, limit, enableStringOwnership: true);
            var metrics = new ExpandedVmGrowthMetrics();
            heap.GrowthMetrics = metrics;
            var trial = new ExpandedVmHeap.FirstGrowthTrial(2, 20);
            heap.ResearchFirstGrowth = trial;
            var a = Array(heap, 0, 0);
            var b = Array(heap, 2, 2);
            var before = State(heap);
            var trap = heap.PushManyManagedStrings(a, b, -1);
            Assert.IsTrue(trial.Attempted);
            Assert.AreEqual(limit == 40, trial.Accepted);
            Assert.AreEqual(limit == 40 ? 1L : 2L, metrics.ManagedStringArrayBulkCandidateAttempts);
            if (limit == 15)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, trap);
                Assert.AreEqual(before, State(heap));
                Size(heap, a, 0, 0);
                Assert.AreEqual(6, metrics.TerminalArrayFailure!.RequestedWords);
            }
            else
            {
                Assert.IsNull(trap);
                Assert.IsNull(metrics.TerminalArrayFailure);
                Size(heap, a, 2, limit == 40 ? 20 : 2);
                Assert.AreEqual(limit == 40 ? 0L : 1L, metrics.ManagedStringArrayBulkFallbackRelocations);
            }
            ReleaseArray(heap, a);
            ReleaseArray(heap, b);
            Empty(heap);
        }
    }
    /// <summary>Verifies exact first growth ignores fixed policies and mismatched batches behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactFirstGrowthIgnoresFixedPoliciesAndMismatchedBatches()
    {
        foreach (var (policy, batch) in new[] { (1, 2), (2, 2), (3, 2), (-1, 3) })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var trial = new ExpandedVmHeap.FirstGrowthTrial(batch, 20);
            heap.ResearchFirstGrowth = trial;
            var a = Array(heap, 0, 0);
            var b = Array(heap, 2, 2);
            Assert.IsNull(heap.PushManyManagedStrings(a, b, policy));
            Assert.IsFalse(trial.Attempted);
            Size(heap, a, 2, 2);
            ReleaseArray(heap, a);
            ReleaseArray(heap, b);
            Empty(heap);
        }
    }
}
