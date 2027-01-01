using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array copy behavior and validates the documented test or verification contract.</summary>

public sealed partial class ExpandedVmManagedStringArrayCopyTests
{
    /// <summary>Verifies identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedCapacity">The fixed capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Identity(ExpandedVmHeap heap, int length, int capacity, bool fixedCapacity = false)
    {
        Assert.IsNull(heap.CreateArrayIdentity(length, capacity, fixedCapacity, out var id));
        Assert.IsTrue(heap.TryGetLiveHandle(id, out _, out int words));
        Assert.AreEqual(2, words);
        return id;
    }
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Backing(ExpandedVmHeap heap, TritNumber id) => heap.Read(H(id), 1);
    /// <summary>Verifies snapshot behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Snapshot(ExpandedVmHeap heap, TritNumber id)
    {
        Assert.IsNull(heap.SnapshotArrayIdentity(id, out var snapshot));
        Assert.AreNotEqual(id, snapshot);
        Assert.AreEqual(Backing(heap, id), Backing(heap, snapshot));
        return snapshot;
    }
    /// <summary>Verifies drop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="roots">The roots the scenario values supplied by this test or contract helper.</param>
    
    private static void Drop(ExpandedVmHeap heap, params TritNumber[] roots)
    {
        foreach (var root in roots)
        {
            Assert.IsNull(heap.ArrayIdentityReference(root, -1));
            heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies identity guest services are opt in and append does not grow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityGuestServicesAreOptInAndAppendDoesNotGrow()
    {
        const string program = "LI r0, 0\nLI r2, 1\nLI r3, 82\nLI r5, 3680\nSYS 13\n" +
            "LI r2, 0\nLI r5, 3684\nSYS 13\nSYS 13\nHALT";
        foreach (bool enabled in new[] { false, true })
        {
            var image = new TernaryVmImage(new TernaryVmAssembler().Assemble(program).Words, version: 5);
            var vm = new ExpandedVmMachine(image, enableStringServices: true,
                enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: enabled);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(enabled ? TernaryVmTrap.IndexOutOfBounds : TernaryVmTrap.InvalidSystemCall, vm.Trap);
            Assert.AreEqual(enabled ? 2 : 0, vm.Heap.LiveCount);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies identity append detaches without growing and href reclaims behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityAppendDetachesWithoutGrowingAndHrefReclaims()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Identity(heap, 0, 1);
        var b = Snapshot(heap, a);
        Assert.IsNull(heap.AppendArrayIdentity(a, Zero));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.AppendArrayIdentity(a, Zero));
        Assert.IsNull(heap.ArrayIdentitySize(a, out int length, out int capacity));
        Assert.AreEqual(1, length);
        Assert.AreEqual(1, capacity);
        Assert.IsNull(heap.ArrayIdentitySize(b, out length, out capacity));
        Assert.AreEqual(0, length);
        Assert.AreEqual(1, capacity);
        Assert.IsNull(heap.ManagedObjectReference(a, 1, true));
        Assert.IsNull(heap.ManagedObjectReference(a, -1, true));
        Assert.IsNull(heap.ManagedObjectReference(a, -1, true));
        Assert.IsNull(heap.ManagedObjectReference(b, -1, true));
        Reclaimed(heap);
    }
    /// <summary>Verifies identity aliases and snapshots have separate counts and exact word costs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityAliasesAndSnapshotsHaveSeparateCountsAndExactWordCosts()
    {
        foreach (bool profile in new[] { false, true })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            if (profile) heap.GrowthMetrics = new();
            var a = Identity(heap, 100, 100);
            Assert.AreEqual(106, heap.LiveWords);
            var alias = a;
            Assert.IsNull(heap.ArrayIdentityReference(a, 1));
            var old = Backing(heap, a);
            Assert.AreEqual(2L, Count(heap, a));
            Assert.AreEqual(1L, Count(heap, old));
            var saved = Snapshot(heap, a);
            Assert.AreEqual(108, heap.LiveWords);
            Assert.AreEqual(2L, Count(heap, old));
            var value = String(heap, "A");
            int childWords = heap.LiveWords - 108;
            Assert.IsNull(heap.StoreArrayIdentity(alias, 0, value));
            Assert.AreEqual(212, heap.LiveWords - childWords);
            Assert.AreNotEqual(old, Backing(heap, a));
            Assert.AreEqual(old, Backing(heap, saved));
            Assert.AreEqual(1L, Count(heap, old));
            Assert.IsNull(heap.LoadArrayIdentity(a, 0, out var loaded));
            Assert.AreEqual(value, loaded);
            Assert.IsNull(heap.LoadArrayIdentity(saved, 0, out var empty));
            Assert.AreEqual(Zero, empty);
            Drop(heap, saved, alias, a);
            Assert.AreEqual(2L, Count(heap, value));
            ReleaseString(heap, value);
            ReleaseString(heap, loaded);
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies identity store push reserve and pop follow writer only behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityStorePushReserveAndPopFollowWriterOnly()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Identity(heap, 1, 1);
        var x = String(heap, "A😀");
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        Assert.IsNull(heap.ArrayIdentityReference(a, 1));
        var saved = Snapshot(heap, a);
        Assert.IsNull(heap.PushArrayIdentity(a, x));
        Slots(heap, Backing(heap, saved), x);
        Slots(heap, Backing(heap, a), x, x);
        Assert.IsNull(heap.ArrayIdentitySize(a, out int length, out int capacity));
        Assert.AreEqual(2, length);
        Assert.AreEqual(3, capacity);
        var before = Snapshot(heap, a);
        Assert.IsNull(heap.ReserveArrayIdentity(a, 8));
        Assert.IsNull(heap.ArrayIdentitySize(before, out _, out int previous));
        Assert.AreEqual(3, previous);
        var original = Backing(heap, a);
        Assert.IsNull(heap.PushManyArrayIdentity(a, a, -1));
        Assert.AreEqual(original, Backing(heap, a));
        var other = Snapshot(heap, a);
        Assert.IsNull(heap.PopArrayIdentity(other, out var removed));
        Assert.AreEqual(x, removed);
        Assert.IsNull(heap.ArrayIdentitySize(other, out int shortLength, out _));
        Assert.AreEqual(3, shortLength);
        Assert.IsNull(heap.ArrayIdentitySize(a, out int longLength, out _));
        Assert.AreEqual(4, longLength);
        Slots(heap, Backing(heap, other), x, x, x, Zero);
        Drop(heap, saved, before, other, a, a);
        Assert.AreEqual(2L, Count(heap, x));
        ReleaseString(heap, x);
        ReleaseString(heap, removed);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity bulk self append suffix and explicit copies preserve topology behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityBulkSelfAppendSuffixAndExplicitCopiesPreserveTopology()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Identity(heap, 3, 3);
        var x = String(heap, "X");
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        Assert.IsNull(heap.StoreArrayIdentity(a, 1, x));
        var saved = Snapshot(heap, a);
        Assert.IsNull(heap.PushManyArrayIdentity(a, a, 2));
        Slots(heap, Backing(heap, a), x, x, Zero, x, x, Zero);
        Slots(heap, Backing(heap, saved), x, x, Zero);
        var whole = Snapshot(heap, a);
        Assert.IsNull(heap.PopManyArrayIdentity(a, 4, out var tail));
        Slots(heap, Backing(heap, a), x, x, Zero, Zero, Zero, Zero);
        Slots(heap, Backing(heap, tail), Zero, x, x, Zero);
        Slots(heap, Backing(heap, whole), x, x, Zero, x, x, Zero);
        Assert.IsNull(heap.PopManyArrayIdentity(tail, 4, out var moved));
        Assert.IsNull(heap.ArrayIdentitySize(tail, out int remaining, out _));
        Assert.AreEqual(0, remaining);
        Slots(heap, Backing(heap, moved), Zero, x, x, Zero);
        Assert.IsNull(heap.CopyArrayIdentity(saved, false, out var shallow));
        Assert.IsNull(heap.CopyArrayIdentity(saved, true, out var deep));
        Assert.AreNotEqual(Backing(heap, saved), Backing(heap, shallow));
        Slots(heap, Backing(heap, shallow), x, x, Zero);
        var clone = heap.Read(H(Backing(heap, deep)), 4);
        Assert.AreNotEqual(x, clone);
        Assert.AreNotEqual(Zero, clone);
        Slots(heap, Backing(heap, deep), clone, clone, Zero);
        Assert.AreEqual(2L, Count(heap, clone));
        Drop(heap, a, tail, moved, whole, saved, shallow, deep);
        Assert.AreEqual(1L, Count(heap, x));
        ReleaseString(heap, x);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity rejects bypass and stale handles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityRejectsBypassAndStaleHandles()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var id = Identity(heap, 1, 1);
        var storage = Backing(heap, id);
        foreach (var word in new[] { id, storage })
        {
            Assert.IsTrue(heap.IsManagedObject(H(word)));
            Assert.IsFalse(heap.TryRelease(word));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.StoreManagedStringElement(word, 0, Zero));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ManagedObjectReference(word, -1));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ReserveArray(H(word), 2, 1));
        }
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ArrayIdentityReference(storage, 1));
        var legacy = Array(heap, 1, 1);
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.SnapshotArrayIdentity(legacy, out _));
        ReleaseArray(heap, legacy);
        Drop(heap, id);
        var fresh = Identity(heap, 1, 1);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StoreArrayIdentity(id, 0, Zero));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ArrayIdentityReference(id, -1));
        Drop(heap, fresh);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity failures leave counts handles and contents intact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityFailuresLeaveCountsHandlesAndContentsIntact()
    {
        var heap = new ExpandedVmHeap(endExclusive: Page, enableStringOwnership: true);
        var a = Identity(heap, 1, Page - 8);
        var b = Snapshot(heap, a);
        var prior = State(heap);
        Assert.AreEqual(Page, heap.LiveWords);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PushArrayIdentity(a, Zero));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PopArrayIdentity(a, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.PopManyArrayIdentity(a, 1, out var rejected));
        Assert.AreEqual(Zero, rejected);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CopyArrayIdentity(a, true, out _));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StoreArrayIdentity(a, -1, Zero));
        Assert.AreEqual(prior, State(heap));
        Assert.AreEqual(Backing(heap, a), Backing(heap, b));
        Assert.AreEqual(2L, Count(heap, Backing(heap, a)));
        Drop(heap, b);
        Assert.IsNull(heap.PushArrayIdentity(a, Zero));
        Drop(heap, a);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity batch checks identifiers and cold frames before commit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityBatchChecksIdentifiersAndColdFramesBeforeCommit()
    {
        var heap = new ExpandedVmHeap(identifierCount: 1, enableStringOwnership: true);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CreateArrayIdentity(0, 0, false, out _));
        Reclaimed(heap);
        var ordinary = Array(heap, 0, 0);
        Assert.AreEqual(new ExpandedVmHandle(0, 1), H(ordinary));
        ReleaseArray(heap, ordinary);
        heap = Limited(3, 1, out _);
        var before = State(heap);
        // The storage header fits, but the identity straddles two pages.
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.CreateArrayIdentity(0, Page - 5, false, out _));
        Assert.AreEqual(before, State(heap));
        var a = Identity(heap, 0, Page - 6);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.SnapshotArrayIdentity(a, out _));
        Assert.AreEqual(1L, Count(heap, Backing(heap, a)));
        Drop(heap, a);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity fixed policy overflow and release failure are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityFixedPolicyOverflowAndReleaseFailureAreAtomic()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Identity(heap, 1, 1, true);
        var x = String(heap, "A");
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
        var b = Snapshot(heap, a);
        var original = Backing(heap, a);
        var prior = State(heap);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushArrayIdentity(a, x));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.ReserveArrayIdentity(b, 2));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PopManyArrayIdentity(a, 2, out _));
        heap.Write(H(x), 0, FromInt64(ExpandedVmOwnershipWord.MaximumCount));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.PopArrayIdentity(b, out _));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.CopyArrayIdentity(b, false, out _));
        Assert.AreEqual(prior, State(heap));
        Assert.AreEqual(original, Backing(heap, b));
        // Replacing the saturated child needs no retain of the removed slot.
        Assert.IsNull(heap.StoreArrayIdentity(a, 0, Zero));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.PushArrayIdentity(a, x));
        heap.Write(H(x), 0, Zero);
        var damaged = State(heap);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ArrayIdentityReference(b, -1));
        Assert.AreEqual(damaged, State(heap));
        Assert.AreEqual(1L, Count(heap, b));
        heap.Write(H(x), 0, FromInt64(2));
        Drop(heap, a, b);
        ReleaseString(heap, x);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity random trace matches eager lists after every operation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityRandomTraceMatchesEagerListsAfterEveryOperation()
    {
        var rng = new Random(71203);
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var values = new[] { Zero, String(heap, "A"), String(heap, "😀") };
        var roots = Enumerable.Range(0, 5).Select(_ => Identity(heap, 0, 0)).ToArray();
        var lists = roots.Select(_ => new List<TritNumber>()).ToArray();
        for (int step = 0; step < 2000; step++)
        {
            int i = rng.Next(roots.Length), j = rng.Next(roots.Length);
            var item = values[rng.Next(values.Length)];
            var dest = lists[i];
            switch (rng.Next(9))
            {
                case 0:
                    Assert.IsNull(heap.ArrayIdentityReference(roots[j], 1));
                    Drop(heap, roots[i]);
                    roots[i] = roots[j];
                    lists[i] = lists[j];
                    break;
                case 1:
                case 2:
                    var snapshot = Snapshot(heap, roots[j]);
                    Drop(heap, roots[i]);
                    roots[i] = snapshot;
                    lists[i] = new(lists[j]);
                    break;
                case 3 when dest.Count > 0:
                    int index = rng.Next(dest.Count);
                    Assert.IsNull(heap.StoreArrayIdentity(roots[i], index, item));
                    dest[index] = item;
                    break;
                case 4 when dest.Count > 0:
                    Assert.IsNull(heap.PopArrayIdentity(roots[i], out var popped));
                    Assert.AreEqual(dest[^1], popped);
                    ReleaseString(heap, popped);
                    dest.RemoveAt(dest.Count - 1);
                    break;
                case 5 when dest.Count + lists[j].Count <= 24:
                    Assert.IsNull(heap.PushManyArrayIdentity(roots[i], roots[j], -1));
                    dest.AddRange(lists[j].ToArray());
                    break;
                case 6:
                    int count = rng.Next(dest.Count + 1);
                    Assert.IsNull(heap.PopManyArrayIdentity(roots[i], count, out var suffix));
                    Slots(heap, Backing(heap, suffix), dest.TakeLast(count).ToArray());
                    dest.RemoveRange(dest.Count - count, count);
                    Drop(heap, suffix);
                    break;
                case 7:
                    Assert.IsNull(heap.ReserveArrayIdentity(roots[i], rng.Next(32)));
                    break;
                default:
                    Assert.IsNull(heap.PushArrayIdentity(roots[i], item));
                    dest.Add(item);
                    break;
            }
            for (int k = 0; k < roots.Length; k++)
            {
                Assert.IsNull(heap.ArrayIdentitySize(roots[k], out int length, out _));
                Assert.AreEqual(lists[k].Count, length);
                Slots(heap, Backing(heap, roots[k]), lists[k].ToArray());
                Assert.AreEqual((long)lists.Count(x => ReferenceEquals(x, lists[k])), Count(heap, roots[k]));
            }
            heap.ValidateAllocationInvariants();
        }
        Drop(heap, roots);
        foreach (var value in values) ReleaseString(heap, value);
        Reclaimed(heap);
    }
    /// <summary>Verifies identity alias store can retry after snapshot release under pressure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityAliasStoreCanRetryAfterSnapshotReleaseUnderPressure()
    {
        foreach (bool profile in new[] { false, true })
        {
            var heap = new ExpandedVmHeap(endExclusive: Page, enableStringOwnership: true);
            if (profile) heap.GrowthMetrics = new();
            var x = String(heap, "x");
            var y = String(heap, "y");
            var a = Identity(heap, 1, Page - heap.LiveWords - 8);
            Assert.IsNull(heap.StoreArrayIdentity(a, 0, x));
            var alias = a;
            Assert.IsNull(heap.ManagedObjectReference(alias, 1, true));
            var saved = Snapshot(heap, a);
            var storage = Backing(heap, a);
            var before = State(heap);
            Assert.AreEqual(Page, heap.LiveWords);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StoreArrayIdentity(alias, 0, y));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(storage, Backing(heap, a));
            Assert.AreEqual(storage, Backing(heap, saved));
            Assert.AreEqual(2L, Count(heap, storage));
            Assert.AreEqual(2L, Count(heap, a));
            Assert.AreEqual(2L, Count(heap, x));
            Assert.AreEqual(1L, Count(heap, y));
            Slots(heap, storage, x);
            heap.ValidateAllocationInvariants();
            Drop(heap, saved);
            Assert.IsNull(heap.StoreArrayIdentity(alias, 0, y));
            Assert.AreEqual(storage, Backing(heap, a));
            Slots(heap, storage, y);
            Assert.AreEqual(1L, Count(heap, x));
            Assert.AreEqual(2L, Count(heap, y));
            Drop(heap, alias, a);
            ReleaseString(heap, x);
            ReleaseString(heap, y);
            Reclaimed(heap);
        }
    }
}
