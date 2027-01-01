using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array copy behavior and validates the documented test or verification contract.</summary>

public sealed partial class ExpandedVmManagedStringArrayCopyTests
{
    /// <summary>Verifies snapshot pressure logical thresholds and retry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SnapshotPressureLogicalThresholdsAndRetry()
    {
        string? path = Environment.GetEnvironmentVariable("TRIAD_4D4C_CSV");
        using var report = string.IsNullOrWhiteSpace(path) ? null :
            new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
        report?.WriteLine("capacity,dense,budget,identity,snapshot_success,store_success,retry_success");
        foreach (int capacity in new[] { 6, 100, 725 })
        foreach (bool dense in new[] { false, true })
        foreach (bool identity in new[] { false, true })
        {
            int b = capacity + 4;
            // Two short strings occupy five words each.
            foreach (int budget in new[] { 10+b+4, 10+2*b-1, 10+2*b, 10+2*b+3, 10+2*b+4 }.Distinct())
            {
                var heap = new ExpandedVmHeap(endExclusive: budget, enableStringOwnership: true);
                var x = String(heap, "x");
                var y = String(heap, "y");
                Assert.AreEqual(10, heap.LiveWords);
                var a = identity ? Identity(heap, capacity, capacity) : Array(heap, capacity, capacity);
                for (int i = 0; i < (dense ? capacity : 1); i++)
                    Assert.IsNull(identity ? heap.StoreArrayIdentity(a, i, x) : heap.StoreManagedStringElement(a, i, x));
                var before = State(heap);
                TritNumber saved;
                var fault = identity ? heap.SnapshotArrayIdentity(a, out saved) : heap.CopyManagedStringArray(a, out saved);
                bool snapshot = fault is null;
                Assert.AreEqual(identity || budget >= 10+2*b, snapshot);
                bool store = false, retry = false;
                if (!snapshot)
                {
                    Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, fault);
                    Assert.AreEqual(before, State(heap));
                    Slots(heap, a, x);
                    Assert.AreEqual(1L + (dense ? capacity : 1), Count(heap, x));
                }
                else
                {
                    var storage = identity ? Backing(heap, a) : a;
                    var prior = State(heap);
                    long refs = Count(heap, x);
                    fault = identity ? heap.StoreArrayIdentity(a, 0, y) : heap.StoreManagedStringElement(a, 0, y);
                    store = fault is null;
                    Assert.AreEqual(!identity || budget >= 10+2*b+4, store);
                    if (!store)
                    {
                        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, fault);
                        Assert.AreEqual(prior, State(heap));
                        Assert.AreEqual(storage, Backing(heap, a));
                        Assert.AreEqual(storage, Backing(heap, saved));
                        Assert.AreEqual(2L, Count(heap, storage));
                        Assert.AreEqual(refs, Count(heap, x));
                        Assert.AreEqual(1L, Count(heap, y));
                        Slots(heap, storage, x);
                        heap.ValidateAllocationInvariants();
                        Drop(heap, saved);
                        Assert.IsNull(heap.StoreArrayIdentity(a, 0, y));
                        Assert.AreEqual(storage, Backing(heap, a));
                        retry = true;
                    }
                    else
                    {
                        Slots(heap, identity ? Backing(heap, saved) : saved, x);
                        if (identity) Drop(heap, saved); else ReleaseArray(heap, saved);
                    }
                    Slots(heap, identity ? Backing(heap, a) : a, y);
                }
                if (identity) Drop(heap, a); else ReleaseArray(heap, a);
                ReleaseString(heap, x);
                ReleaseString(heap, y);
                Reclaimed(heap);
                report?.WriteLine($"{capacity},{dense},{budget},{identity},{snapshot},{store},{retry}");
            }
        }
    }
}
