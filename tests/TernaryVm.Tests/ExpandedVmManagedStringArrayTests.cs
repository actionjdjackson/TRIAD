using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHeap Heap() => new(enableStringOwnership: true);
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
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber String(ExpandedVmHeap heap, string value)
    {
        Assert.IsNull(heap.CreateString(Utf9TEncoding.Instance.Encode(value), out var reference));
        return reference;
    }
    /// <summary>Verifies array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedCapacity">The fixed capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Array(ExpandedVmHeap heap, int length, int capacity, bool fixedCapacity = false)
    {
        Assert.IsNull(heap.CreateManagedStringArray(length, capacity, fixedCapacity, out var reference));
        return reference;
    }
    /// <summary>Verifies check size behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="array">The array the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckSize(ExpandedVmHeap heap, TritNumber array, int length, int capacity)
    {
        Assert.IsNull(heap.ManagedStringArraySize(array, out int actualLength, out int actualCapacity));
        Assert.AreEqual(length, actualLength);
        Assert.AreEqual(capacity, actualCapacity);
    }
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    
    private static void Reclaimed(ExpandedVmHeap heap)
    {
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies four word protected layout and canonical empty slots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FourWordProtectedLayoutAndCanonicalEmptySlots()
    {
        var heap = Heap();
        var a = Array(heap, Page + 1, 2 * Page, fixedCapacity: true);
        Assert.IsTrue(heap.IsManagedStringArray(H(a)));
        Assert.IsFalse(heap.IsManagedString(H(a)));
        Assert.AreEqual(1L, Count(heap, a));
        Assert.AreEqual((long)Page + 1, ToInt64(heap.Read(H(a), 1)));
        Assert.AreEqual(2L * Page, ToInt64(heap.Read(H(a), 2)));
        Assert.AreEqual(-82L, ToInt64(heap.Read(H(a), 3)));
        Assert.AreEqual(2 * Page + 4, heap.LiveWords);
        Assert.AreEqual(3, heap.MappedPages);
        Assert.AreEqual(1, heap.ResidentPages);
        CheckSize(heap, a, Page + 1, 2 * Page);
        var before = State(heap);
        Assert.IsNull(heap.LoadManagedStringElement(a, Page, out var empty));
        Assert.AreEqual(Zero, empty);
        Assert.IsNull(heap.StoreManagedStringElement(a, Page, Zero));
        Assert.AreEqual(before, State(heap));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(0, heap.ManagedStringArrayScratchPeakEntries);
        Reclaimed(heap);
        var emptyArray = Array(heap, 0, 0);
        Assert.AreNotEqual(Zero, emptyArray); // Empty arrays still own identity/capacity.
        Assert.AreEqual(4, heap.LiveWords);
        Assert.IsNull(heap.ManagedStringArrayReference(emptyArray, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies aliased parent does not multiply child edges and duplicate slots release together behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AliasedParentDoesNotMultiplyChildEdgesAndDuplicateSlotsReleaseTogether()
    {
        var heap = Heap();
        var x = String(heap, "A😀");
        var y = String(heap, "B");
        var a = Array(heap, 4, 4);
        for (int i = 0; i < 3; i++)
            Assert.IsNull(heap.StoreManagedStringElement(a, i, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 3, y));
        Assert.AreEqual(4L, Count(heap, x));
        Assert.AreEqual(2L, Count(heap, y));
        Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
        Assert.AreEqual(2L, Count(heap, a));
        Assert.AreEqual(4L, Count(heap, x));
        Assert.IsNull(heap.StringReference(y, -1)); // Only the array owns y.
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(1L, Count(heap, a));
        Assert.AreEqual(4L, Count(heap, x));
        Assert.AreEqual(1L, Count(heap, y));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(1L, Count(heap, x));
        Assert.AreEqual(2, heap.ManagedStringArrayScratchPeakEntries);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringReference(y, 0));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ManagedStringArrayReference(a, 0));
        Assert.IsNull(heap.StringReference(x, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies owning load and pop keep results live after parent destruction behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OwningLoadAndPopKeepResultsLiveAfterParentDestruction()
    {
        var heap = Heap();
        var a = Array(heap, 0, 2, fixedCapacity: true);
        var s = String(heap, "😀");
        Assert.IsNull(heap.AppendManagedStringWithinCapacity(a, s));
        Assert.IsNull(heap.AppendManagedStringWithinCapacity(a, s));
        Assert.AreEqual(3L, Count(heap, s));
        Assert.IsNull(heap.StringReference(s, -1));
        Assert.IsNull(heap.LoadManagedStringElement(a, 0, out var loaded));
        Assert.AreEqual(s, loaded);
        Assert.AreEqual(3L, Count(heap, s));
        Assert.IsNull(heap.PopManagedStringElement(a, out var popped));
        Assert.AreEqual(s, popped);
        Assert.AreEqual(3L, Count(heap, s)); // Transfer, not retain+release.
        Assert.AreEqual(Zero, heap.Read(H(a), 5));
        CheckSize(heap, a, 1, 2);
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(2L, Count(heap, s));
        Assert.IsNull(heap.StringAt(loaded, 0, out int scalar));
        Assert.AreEqual(0x1F600, scalar);
        Assert.IsNull(heap.StringReference(popped, -1));
        Assert.IsNull(heap.StringReference(loaded, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies replacement releases old last owner and identity store does not overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplacementReleasesOldLastOwnerAndIdentityStoreDoesNotOverflow()
    {
        var heap = Heap();
        var a = Array(heap, 1, 1);
        var x = String(heap, "old");
        var y = String(heap, "new");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StringReference(x, -1));
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, y));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringReference(x, 0));
        Assert.AreEqual(2L, Count(heap, y));
        long maximum = ExpandedVmOwnershipWord.MaximumCount;
        heap.Write(H(y), 0, FromInt64(maximum));
        var before = State(heap);
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, y));
        Assert.AreEqual(maximum, Count(heap, y));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.LoadManagedStringElement(a, 0, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        heap.Write(H(y), 0, FromInt64(2));
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, Zero));
        Assert.AreEqual(1L, Count(heap, y));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.IsNull(heap.StringReference(y, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies final release rejects insufficient duplicate count before any child mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FinalReleaseRejectsInsufficientDuplicateCountBeforeAnyChildMutation()
    {
        var heap = Heap();
        var a = Array(heap, 3, 3);
        var x = String(heap, "x");
        var y = String(heap, "y");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        Assert.IsNull(heap.StoreManagedStringElement(a, 1, y));
        Assert.IsNull(heap.StoreManagedStringElement(a, 2, y));
        Assert.IsNull(heap.StringReference(x, -1));
        Assert.IsNull(heap.StringReference(y, -1));
        heap.Write(H(y), 0, FromInt64(1)); // Corrupt duplicate count.
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(1L, Count(heap, a));
        Assert.AreEqual(1L, Count(heap, x));
        Assert.AreEqual(1L, Count(heap, y));
        Assert.AreEqual(x, heap.Read(H(a), 4));
        Assert.AreEqual(y, heap.Read(H(a), 5));
        Assert.AreEqual(y, heap.Read(H(a), 6));
        heap.Write(H(y), 0, FromInt64(2));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies final release and replacement reject stale and wrong kind children atomically behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FinalReleaseAndReplacementRejectStaleAndWrongKindChildrenAtomically()
    {
        var heap = Heap();
        var a = Array(heap, 2, 2);
        var x = String(heap, "x");
        var stale = String(heap, "stale");
        Assert.IsNull(heap.StringReference(stale, -1));
        Assert.IsTrue(heap.TryAllocate(5, out var raw));
        // Forged typed marker does not confer trusted ownership kind.
        heap.Write(raw, 0, FromInt64(1));
        heap.Write(raw, 1, FromInt64(1));
        heap.Write(raw, 2, FromInt64(1));
        heap.Write(raw, 3, FromInt64(83));
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        var badCases = new[] { (stale, TernaryVmTrap.MemoryBounds),
            (raw.Pack(), TernaryVmTrap.BufferTypeMismatch), (a, TernaryVmTrap.BufferTypeMismatch) };
        foreach (var (bad, trap) in badCases)
        {
            var before = State(heap);
            Assert.AreEqual(trap, heap.StoreManagedStringElement(a, 1, bad));
            Assert.AreEqual(Zero, heap.Read(H(a), 5));
            heap.Write(H(a), 5, bad); // Inject corrupt child with trusted diagnostic access.
            Assert.AreEqual(trap, heap.ManagedStringArrayReference(a, -1));
            Assert.AreEqual(trap, heap.StoreManagedStringElement(a, 1, x));
            Assert.AreEqual(trap, heap.PopManagedStringElement(a, out var popped));
            Assert.AreEqual(Zero, popped);
            Assert.AreEqual(2L, Count(heap, x));
            Assert.AreEqual(1L, Count(heap, a));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(bad, heap.Read(H(a), 5));
            heap.Write(H(a), 5, Zero);
        }
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.IsNull(heap.StringReference(x, -1));
        heap.Release(raw);
        Reclaimed(heap);
    }
    /// <summary>Verifies retain overflow and malformed header reject before mutating slots or counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RetainOverflowAndMalformedHeaderRejectBeforeMutatingSlotsOrCounts()
    {
        var heap = Heap();
        var a = Array(heap, 1, 2);
        var x = String(heap, "x");
        var y = String(heap, "y");
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        long maximum = ExpandedVmOwnershipWord.MaximumCount;
        heap.Write(H(y), 0, FromInt64(maximum));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.StoreManagedStringElement(a, 0, y));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.AppendManagedStringWithinCapacity(a, y));
        Assert.AreEqual(x, heap.Read(H(a), 4));
        Assert.AreEqual(Zero, heap.Read(H(a), 5));
        CheckSize(heap, a, 1, 2);
        Assert.AreEqual(2L, Count(heap, x));
        Assert.AreEqual(maximum, Count(heap, y));
        heap.Write(H(a), 0, FromInt64(maximum));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.ManagedStringArrayReference(a, 1));
        Assert.AreEqual(maximum, Count(heap, a));
        heap.Write(H(a), 0, FromInt64(1));
        heap.Write(H(a), 2, FromInt64(4294967298L));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(2L, Count(heap, x));
        heap.Write(H(a), 2, FromInt64(2));
        heap.Write(H(y), 0, FromInt64(1));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.IsNull(heap.StringReference(x, -1));
        Assert.IsNull(heap.StringReference(y, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies frame exhaustion does not retain child and final release needs no free frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FrameExhaustionDoesNotRetainChildAndFinalReleaseNeedsNoFreeFrame()
    {
        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 5 * Page,
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
        var x = String(heap, "A");
        var a = Array(heap, Page, Page + 1);
        Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
        // x and the header/first slot occupy one page. Exhaust all other
        // frames outside the heap, leaving later array slots demand-zero.
        Assert.AreEqual(1, heap.ResidentPages);
        for (int i = 1; i < ExpandedVmMemoryProfile.FrameCount; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        var before = State(heap);
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StoreManagedStringElement(a, Page - 1, x));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.AppendManagedStringWithinCapacity(a, x));
        Assert.AreEqual(2L, Count(heap, x));
        Assert.AreEqual(before, State(heap));
        Assert.IsNull(heap.AppendManagedStringWithinCapacity(a, Zero)); // No zero-page materialization.
        Assert.IsNull(heap.PopManagedStringElement(a, out var popped));
        Assert.AreEqual(Zero, popped);
        Assert.AreEqual(before, State(heap));
        Assert.IsNull(heap.StringReference(x, -1));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Assert.AreEqual(1, heap.ManagedStringArrayScratchPeakEntries);
        Reclaimed(heap);
        Assert.AreEqual(1, heap.FreeFrames);
    }
    /// <summary>Verifies failed creation does not consume identifier or extent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedCreationDoesNotConsumeIdentifierOrExtent()
    {
        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 5 * Page,
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
        for (int i = 1; i < ExpandedVmMemoryProfile.FrameCount; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.IsTrue(heap.TryAllocate(Page - 3, out var raw));
        var state = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CreateManagedStringArray(0, 0, false, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(state, State(heap));
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        var a = Array(heap, 0, 0);
        Assert.AreEqual(new ExpandedVmHandle(1, 1), H(a));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        heap.Release(raw);
        Reclaimed(heap);
    }
    /// <summary>Verifies bounds modes profiles and raw operations fail closed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundsModesProfilesAndRawOperationsFailClosed()
    {
        var legacy = new ExpandedVmHeap();
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, legacy.CreateManagedStringArray(1, 1, false, out var failed));
        Assert.AreEqual(Zero, failed);
        var heap = Heap();
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, heap.CreateManagedStringArray(2, 1, false, out _));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CreateManagedStringArray(0, long.MaxValue, false, out _));
        var a = Array(heap, 0, 0, fixedCapacity: true);
        var s = String(heap, "s");
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.AppendManagedStringWithinCapacity(a, s));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PopManagedStringElement(a, out _));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StoreManagedStringElement(a, 4294967296L, s));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, heap.ManagedStringArrayReference(a, 4294967296L));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.StringReference(a, -1));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ManagedStringArrayReference(s, 0));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ManagedStringArrayReference(Zero, 0));
        Assert.IsFalse(heap.TryRelease(a));
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.Release(H(a)));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ReserveArray(H(a), 1, 1));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PushAdaptive(H(a), 1, 1));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(1L, Count(heap, s));
        Assert.IsNull(heap.StringReference(s, -1));
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies guest raw services cannot access or destroy host created managed array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestRawServicesCannotAccessOrDestroyHostCreatedManagedArray()
    {
        foreach (int selector in new[] {3647, 3648, 3649, 3651, 3653})
        {
            long packed = ToInt64(new ExpandedVmHandle(0, 1).Pack());
            var image = new TernaryVmImage(new TernaryVmAssembler().Assemble(
                $"LI r0, {packed}\nLI r2, 0\nLI r3, 1\nLI r5, {selector}\nSYS 13\nHALT").Words, version: 5);
            var vm = new ExpandedVmMachine(image, enableAdaptivePush: true,
                enableStringServices: true, enableStringOwnership: true);
            var a = Array(vm.Heap, 0, 1);
            Assert.AreEqual(packed, ToInt64(a));
            var before = State(vm.Heap);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, vm.Trap);
            Assert.AreEqual(before, State(vm.Heap));
            Assert.AreEqual(1L, Count(vm.Heap, a));
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(a, -1));
            Reclaimed(vm.Heap);
        }
    }
    /// <summary>Verifies deterministic differential trace matches independent slot model behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeterministicDifferentialTraceMatchesIndependentSlotModel()
    {
        const int capacity = 12;
        var heap = Heap();
        var values = new[] { Zero, String(heap, "A"), String(heap, "B"), String(heap, "😀") };
        var a = Array(heap, 0, capacity);
        var model = new List<int>();
        var rng = new Random(62026);
        for (int step = 0; step < 400; step++)
        {
            int operation = rng.Next(4), value = rng.Next(values.Length);
            if (operation == 0 && model.Count < capacity)
            {
                Assert.IsNull(heap.AppendManagedStringWithinCapacity(a, values[value]));
                model.Add(value);
            }
            else if (operation == 1 && model.Count > 0)
            {
                int index = rng.Next(model.Count);
                Assert.IsNull(heap.StoreManagedStringElement(a, index, values[value]));
                model[index] = value;
            }
            else if (operation == 2 && model.Count > 0)
            {
                Assert.IsNull(heap.PopManagedStringElement(a, out var result));
                Assert.AreEqual(values[model[^1]], result);
                model.RemoveAt(model.Count - 1);
                Assert.IsNull(heap.StringReference(result, -1));
            }
            else if (model.Count > 0)
            {
                int index = rng.Next(model.Count);
                Assert.IsNull(heap.LoadManagedStringElement(a, index, out var result));
                Assert.AreEqual(values[model[index]], result);
                Assert.IsNull(heap.StringReference(result, -1));
            }
            CheckSize(heap, a, model.Count, capacity);
            for (int i = 0; i < capacity; i++)
                Assert.AreEqual(i < model.Count ? values[model[i]] : Zero, heap.Read(H(a), i + 4));
            for (int i = 1; i < values.Length; i++)
                Assert.AreEqual(1L + model.Count(v => v == i), Count(heap, values[i]));
            heap.ValidateAllocationInvariants();
        }
        Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
        for (int i = 1; i < values.Length; i++)
        {
            Assert.AreEqual(1L, Count(heap, values[i]));
            Assert.IsNull(heap.StringReference(values[i], -1));
        }
        Reclaimed(heap);
    }
    /// <summary>Verifies repeated array lifetimes reuse one logical page and two identifiers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedArrayLifetimesReuseOneLogicalPageAndTwoIdentifiers()
    {
        var heap = new ExpandedVmHeap(0, Page, 2, 256, enableStringOwnership: true);
        var empty = State(heap);
        var previous = Zero;
        for (int generation = 1; generation <= 128; generation++)
        {
            var a = Array(heap, 0, Page - 9); // 4 + (Page - 9) + 5 = one page.
            var s = String(heap, "A");
            Assert.AreEqual(new ExpandedVmHandle(0, generation), H(a));
            Assert.AreEqual(new ExpandedVmHandle(1, generation), H(s));
            if (generation > 1)
                Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ManagedStringArrayReference(previous, 0));
            Assert.IsNull(heap.AppendManagedStringWithinCapacity(a, s));
            Assert.IsNull(heap.AppendManagedStringWithinCapacity(a, s));
            Assert.IsNull(heap.StringReference(s, -1));
            Assert.AreEqual(Page, heap.LiveWords);
            Assert.AreEqual(1, heap.ResidentPages);
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.AreEqual(empty, State(heap));
            Assert.AreEqual(1, heap.ManagedStringArrayScratchPeakEntries);
            previous = a;
            heap.ValidateAllocationInvariants();
        }
    }
}
