using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array growth behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayGrowthTests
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
    
    private static void Size(ExpandedVmHeap heap, TritNumber a, int length, int capacity)
    {
        Assert.IsNull(heap.ManagedStringArraySize(a, out int actualLength, out int actualCapacity));
        Assert.AreEqual(length, actualLength);
        Assert.AreEqual(capacity, actualCapacity);
        Assert.IsTrue(heap.TryGetLiveHandle(a, out var handle, out int extent));
        Assert.AreEqual(H(a), handle);
        Assert.AreEqual(capacity + 4, extent);
    }
    /// <summary>Verifies empty behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    
    private static void Empty(ExpandedVmHeap heap)
    {
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies reconcile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="metrics">The metrics the scenario value supplied by this test or contract helper.</param>
    
    private static void Reconcile(ExpandedVmAdaptiveMetrics metrics)
    {
        Assert.AreEqual(metrics.Attempts, metrics.Failures + metrics.SpareSuccesses + metrics.GrowthSuccesses);
        Assert.AreEqual(metrics.Candidates,
            metrics.LogicalRejects + metrics.StagingRejects + metrics.AppendRejects + metrics.GrowthSuccesses);
        Assert.AreEqual(metrics.GrowthSuccesses + metrics.SpareSuccesses, metrics.AppendStores);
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
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true)
        {
            ManagedStringArrayAdaptiveMetrics = new(),
            AdaptiveMetrics = new()
        };
        for (int i = 1; i <= ExpandedVmMemoryProfile.FrameCount - frames; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.AreEqual(frames, heap.FreeFrames);
        return heap;
    }
    /// <summary>Verifies managed capacity order accounts for the extra header word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ManagedCapacityOrderAccountsForTheExtraHeaderWord()
    {
        // Executes a local helper step used by the surrounding test scenario.
                static int[] Options(int capacity) =>
            ExpandedVmHeap.ManagedStringArrayAdaptiveCandidates(capacity).Select(c => c.Capacity).ToArray();
        const int max = ExpandedVmMemoryProfile.LogicalWords - 4;
        CollectionAssert.AreEqual(new[] {1}, Options(0));
        CollectionAssert.AreEqual(new[] {3, 2}, Options(1));
        CollectionAssert.AreEqual(new[] {15, 10, 8}, Options(5));
        CollectionAssert.AreEqual(new[] {max, 300000000}, Options(200000000));
        CollectionAssert.AreEqual(new[] {max}, Options(max - 1));
        Assert.HasCount(0, Options(max));
    }
    /// <summary>Verifies reserve moves parent and child obligations without recounting or issuing handles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReserveMovesParentAndChildObligationsWithoutRecountingOrIssuingHandles()
    {
        var heap = new ExpandedVmHeap(identifierCount: 2, generationLimit: 1, enableStringOwnership: true);
        var a = Array(heap, 2, 3);
        var s = String(heap, "A😀");
        Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, s));
        Assert.IsNull(heap.StoreManagedStringElement(a, 1, s));
        Assert.AreEqual(3L, Count(heap, s));
        // No further identifiers are available. Parent identity/generation
        // must survive both moves, including a sparse multi-page reserve.
        Assert.IsNull(heap.ReserveManagedStringArray(a, 2 * Page));
        Assert.IsNull(heap.ReserveManagedStringArray(a, 4 * Page));
        Size(heap, a, 2, 4 * Page);
        Assert.AreEqual(2L, Count(heap, a));
        Assert.AreEqual(3L, Count(heap, s));
        Assert.AreEqual(s, heap.Read(H(a), 4));
        Assert.AreEqual(s, heap.Read(H(a), 5));
        Assert.AreEqual(Zero, heap.Read(H(a), 4 * Page + 3));
        Assert.AreEqual(2, heap.LiveCount);
        heap.ValidateAllocationInvariants();
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(1L, Count(heap, s));
        Assert.IsNull(heap.StringReference(s, -1));
        Empty(heap);
    }
    /// <summary>Verifies logical fallback preserves identity duplicate slots and counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalFallbackPreservesIdentityDuplicateSlotsAndCounts()
    {
        // Live before growth = parent 9 + child 5. Candidates need 19,
        // 14 or 12 more contiguous words respectively.
        foreach (var (limit, expected, rejected) in new[] {(33, 15, 0), (28, 10, 1), (26, 8, 2), (25, 5, 3)})
        foreach (bool profile in new[] {false, true})
        {
            var heap = new ExpandedVmHeap(0, limit, 2, 1, enableStringOwnership: true);
            if (profile) heap.ManagedStringArrayAdaptiveMetrics = new();
            var a = Array(heap, 5, 5);
            var s = String(heap, "A");
            Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, s));
            Assert.IsNull(heap.StoreManagedStringElement(a, 4, s));
            var before = State(heap);
            var trap = heap.PushManagedStringAdaptive(a, s);
            if (expected == 5)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, trap);
                Assert.AreEqual(before, State(heap));
                Assert.AreEqual(3L, Count(heap, s));
                Size(heap, a, 5, 5);
            }
            else
            {
                Assert.IsNull(trap);
                Size(heap, a, 6, expected);
                Assert.AreEqual(4L, Count(heap, s));
                Assert.AreEqual(s, heap.Read(H(a), 9));
            }
            Assert.AreEqual(2L, Count(heap, a));
            Assert.AreEqual(s, heap.Read(H(a), 4));
            Assert.AreEqual(s, heap.Read(H(a), 8));
            Assert.AreEqual(Zero, heap.Read(H(a), 5));
            if (heap.ManagedStringArrayAdaptiveMetrics is { } metrics)
            {
                Assert.AreEqual((long)rejected, metrics.LogicalRejects);
                Reconcile(metrics);
            }
            heap.ValidateAllocationInvariants();
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.AreEqual(1L, Count(heap, s));
            Assert.IsNull(heap.StringReference(s, -1));
            Empty(heap);
        }
    }
    /// <summary>Verifies split managed header reserve preflight includes ownership word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SplitManagedHeaderReservePreflightIncludesOwnershipWord()
    {
        var heap = Limited(3, 1, out var memory);
        var neighbor = Raw(heap, Page - 7);
        heap.Write(neighbor, Page - 8, FromInt64(41));
        var a = Array(heap, 0, 0); // start Page-7, extent four words
        // Replacement starts at Page-3; its four header words straddle pages.
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ReserveManagedStringArray(a, 1));
        Assert.AreEqual(before, State(heap));
        Size(heap, a, 0, 0);
        Assert.AreEqual(1L, Count(heap, a));
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.ReserveManagedStringArray(a, 1));
        Size(heap, a, 0, 1);
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(1L, Count(heap, a));
        Assert.AreEqual(41L, ToInt64(heap.Read(neighbor, Page - 8)));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        heap.Release(neighbor);
        Empty(heap);
    }
    /// <summary>Verifies physical fallback retries earlier gap and retains only new child edge behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PhysicalFallbackRetriesEarlierGapAndRetainsOnlyNewChildEdge()
    {
        var heap = Limited(3, 2, out _);
        var a = Array(heap, 361, 361); // occupies 365 words
        var s = String(heap, "A"); // next 5 words, shares source page
        Assert.IsNull(heap.StoreManagedStringElement(a, 360, s));
        var gap = Raw(heap, 727);
        var blocker = Raw(heap, 2);
        heap.Release(gap);

        // Triple moves after blocker and stages the last live cell on a
        // second cold page. Double fits the earlier gap with one cold page.
        Assert.IsNull(heap.PushManagedStringAdaptive(a, s));
        Size(heap, a, 362, 722);
        Assert.AreEqual(s, heap.Read(H(a), 364));
        Assert.AreEqual(s, heap.Read(H(a), 365));
        Assert.AreEqual(3L, Count(heap, s));
        var metrics = heap.ManagedStringArrayAdaptiveMetrics!;
        Assert.AreEqual(1L, metrics.StagingRejects);
        Assert.AreEqual(1L, metrics.Double);
        Assert.AreEqual(361L, metrics.LiveElementsRelocated);
        Assert.AreEqual(361L, metrics.CopyReads);
        Assert.AreEqual(1L, metrics.NonzeroCopies);
        Assert.AreEqual(0L, heap.AdaptiveMetrics!.Attempts);
        Assert.AreEqual(0L, heap.AdaptiveMetrics!.CopyReads);
        Reconcile(metrics);
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(1L, Count(heap, s));
        Assert.IsNull(heap.StringReference(s, -1));
        heap.Release(blocker);
        Empty(heap);
    }
    /// <summary>Verifies zero append bypasses cold payload frame requirement but nonzero append rejects behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ZeroAppendBypassesColdPayloadFrameRequirementButNonzeroAppendRejects()
    {
        var heap = Limited(5, 3, out var memory);
        var left = Raw(heap, 1);
        heap.Write(left, 0, FromInt64(41));
        var a = Array(heap, 725, 725); // [1,730), shares both source pages
        var s = String(heap, "A"); // occupies [730,735), makes page 1 resident
        var right = Raw(heap, Page - 6); // ends at 2*Page, new array starts aligned
        Assert.AreEqual(2, heap.ResidentPages);
        var before = State(heap);

        // All candidates can stage a header on page 2, but page 3 is
        // cold at the append position and source pages are shared.
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushManagedStringAdaptive(a, s));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(1L, Count(heap, s));
        Size(heap, a, 725, 725);
        Assert.AreEqual(3L, heap.ManagedStringArrayAdaptiveMetrics!.AppendRejects);

        // Empty string is canonical zero. It does not need page 3 to be
        // resident before publication, unlike raw scalar HSTORE.
        Assert.IsNull(heap.PushManagedStringAdaptive(a, Zero));
        Size(heap, a, 726, 2175);
        Assert.AreEqual(Zero, heap.Read(H(a), 729));
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(3 * Page).State);
        Assert.AreEqual(1L, Count(heap, s));
        Reconcile(heap.ManagedStringArrayAdaptiveMetrics!);
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.IsNull(heap.StringReference(s, -1));
        heap.Release(right);
        Assert.AreEqual(41L, ToInt64(heap.Read(left, 0)));
        heap.Release(left);
        Empty(heap);
    }
    /// <summary>Verifies nonzero append can use exclusive source frame only after detach behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NonzeroAppendCanUseExclusiveSourceFrameOnlyAfterDetach()
    {
        var heap = Limited(5, 3, out var memory);
        var a = Array(heap, 725, 725); // exclusive source page 0
        // Put child on page 1 but leave a page-aligned replacement extent.
        var s = String(heap, "A");
        var filler = Raw(heap, Page - 5);
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(1, heap.FreeFrames);
        Assert.IsNull(heap.PushManagedStringAdaptive(a, s));
        Size(heap, a, 726, 2175);
        Assert.AreEqual(ExpandedVmPageState.Unmapped, memory.Lookup(0).State);
        Assert.AreEqual(ExpandedVmPageState.Resident, memory.Lookup(3 * Page).State);
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(2L, Count(heap, s));
        Assert.AreEqual(s, heap.Read(H(a), 729));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.IsNull(heap.StringReference(s, -1));
        heap.Release(filler);
        Empty(heap);
    }
    /// <summary>Verifies invalid reserve fixed capacity and retain overflow never move the object behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidReserveFixedCapacityAndRetainOverflowNeverMoveTheObject()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true) { ManagedStringArrayAdaptiveMetrics = new() };
        var fixedArray = Array(heap, 0, 1, fixedCapacity: true);
        var a = Array(heap, 1, 1);
        var s = String(heap, "A");
        Assert.IsNull(heap.PushManagedStringAdaptive(fixedArray, s));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushManagedStringAdaptive(fixedArray, s));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.ReserveManagedStringArray(fixedArray, 2));
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.ReserveManagedStringArray(a, -1));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.ReserveManagedStringArray(a, 4294967296L));
        Assert.IsNull(heap.ReserveManagedStringArray(fixedArray, 1));
        long maximum = ExpandedVmOwnershipWord.MaximumCount;
        heap.Write(H(s), 0, FromInt64(maximum));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.PushManagedStringAdaptive(a, s));
        Assert.AreEqual(maximum, Count(heap, s));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PushManagedStringAdaptive(a, fixedArray));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds,
            heap.PushManagedStringAdaptive(a, new ExpandedVmHandle(5, 1).Pack()));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ReserveManagedStringArray(s, 2));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(0L, heap.ManagedStringArrayAdaptiveMetrics!.Candidates);
        Size(heap, a, 1, 1);
        heap.Write(H(s), 0, FromInt64(2));
        Assert.IsNull(heap.ManagedStringArrayReference(fixedArray, -1));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.IsNull(heap.StringReference(s, -1));
        Empty(heap);
        Reconcile(heap.ManagedStringArrayAdaptiveMetrics!);
    }
    /// <summary>Verifies adaptive trace matches independent list and capacity model behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveTraceMatchesIndependentListAndCapacityModel()
    {
        foreach (bool profile in new[] {false, true})
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            if (profile) heap.ManagedStringArrayAdaptiveMetrics = new();
            var a = Array(heap, 0, 0);
            var values = new[] {Zero, String(heap, "😀"), String(heap, "B")};
            var model = new List<int>();
            var rng = new Random(62027);
            int expectedCapacity = 0;
            for (int step = 0; step < 250; step++)
            {
                if (model.Count > 0 && rng.Next(4) == 0)
                {
                    Assert.IsNull(heap.PopManagedStringElement(a, out var result));
                    Assert.AreEqual(values[model[^1]], result);
                    Assert.IsNull(heap.StringReference(result, -1));
                    model.RemoveAt(model.Count - 1);
                }
                else
                {
                    if (model.Count == expectedCapacity)
                        expectedCapacity = expectedCapacity == 0 ? 1 : expectedCapacity * 3;
                    int value = rng.Next(values.Length);
                    Assert.IsNull(heap.PushManagedStringAdaptive(a, values[value]));
                    model.Add(value);
                }
                Size(heap, a, model.Count, expectedCapacity);
                for (int i = 0; i < model.Count; i++)
                    Assert.AreEqual(values[model[i]], heap.Read(H(a), 4 + i));
                for (int i = 1; i < values.Length; i++)
                    Assert.AreEqual(1L + model.Count(v => v == i), Count(heap, values[i]));
                heap.ValidateAllocationInvariants();
            }
            if (heap.ManagedStringArrayAdaptiveMetrics is { } metrics) Reconcile(metrics);
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            foreach (var value in values) Assert.IsNull(heap.StringReference(value, -1));
            Empty(heap);
        }
    }
}
