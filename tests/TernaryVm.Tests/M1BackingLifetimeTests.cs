using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 backing lifetime behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1BackingLifetimeTests
{
    /// <summary>Verifies table behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="slots">The slots the scenario value supplied by this test or contract helper.</param>
    /// <param name="pins">The pins the scenario value supplied by this test or contract helper.</param>
    /// <param name="seed">The seed the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1LocalHandleTable Table(int words = 20, int slots = 3, long pins = 3, int seed = 0) =>
        new(new M1Incarnation(1), slots, 3, seed, words, pins);
    /// <summary>Verifies install behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="table">The table the scenario value supplied by this test or contract helper.</param>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1ReferenceWord Install(M1LocalHandleTable table, int start, int length)
    {
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(new(1, start, length, length), out var reference));
        return reference;
    }
    /// <summary>Verifies pin behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="table">The table the scenario value supplied by this test or contract helper.</param>
    /// <param name="reference">The reference the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1KernelPin Pin(M1LocalHandleTable table, M1ReferenceWord reference)
    {
        Assert.AreEqual(M1HandleStatus.Success, table.TryPin(reference, out var pin));
        Assert.IsNotNull(pin);
        return pin;
    }
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="table">The table the scenario value supplied by this test or contract helper.</param>
    /// <param name="reference">The reference the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        private static void Read(M1LocalHandleTable table, M1ReferenceWord reference, int offset, long expected)
    {
        Assert.AreEqual(M1HandleStatus.Success, table.TryReadWord(reference, offset, out var value));
        Assert.AreEqual(expected, value);
    }
    /// <summary>Verifies ledger behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="table">The table the scenario value supplied by this test or contract helper.</param>
    /// <param name="live">The live the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="pins">The pins the scenario value supplied by this test or contract helper.</param>
    /// <param name="nonzero">The nonzero the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaimed">The reclaimed the scenario value supplied by this test or contract helper.</param>
        private static void Ledger(M1LocalHandleTable table, int live, int words, int pins, int nonzero, long reclaimed)
    {
        Assert.AreEqual(live, table.BackingCount);
        Assert.AreEqual(words, table.BackingWords);
        Assert.AreEqual(pins, table.PinCount);
        Assert.AreEqual(nonzero, table.NonzeroWords);
        Assert.AreEqual(reclaimed, table.ReclaimedCount);
        table.ValidateInvariants();
    }
    /// <summary>Verifies last ordinary owner invalidates aliases while two pins keep backing alive behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LastOrdinaryOwnerInvalidatesAliasesWhileTwoPinsKeepBackingAlive()
    {
        var t = Table();
        var owner = Install(t, 2, 4);
        Assert.AreEqual(M1HandleStatus.Success, t.TryBorrow(owner, out var borrow));
        Assert.AreEqual(M1HandleStatus.Success, t.TryRetain(owner, out var retained));
        Assert.AreEqual(M1HandleStatus.Success, t.TryWriteWord(borrow, 1, 42));
        var first = Pin(t, borrow);
        var second = Pin(t, retained);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref owner, out var local));
        Assert.IsNull(local);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref retained, out local));
        Assert.AreEqual(new M1ObjectDescriptor(1, 2, 4, 4), local);
        Assert.AreEqual(0, t.LiveCount);
        Assert.AreEqual(0L, t.TotalOwners);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryReadWord(borrow, 1, out var failed));
        Assert.AreEqual(0L, failed);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryPin(borrow, out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryRelocate(borrow, 9));
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded, t.TryInstall(new(1, 3, 1, 1), out _));
        Ledger(t, 1, 4, 2, 1, 0);
        Assert.AreEqual(M1HandleStatus.Success, t.TryReadPin(first, 1, out var word));
        Assert.AreEqual(42L, word);
        Assert.AreEqual(M1HandleStatus.Success, t.TryWritePin(first, 0, -21));
        Assert.AreEqual(M1HandleStatus.Success, t.TryUnpin(first));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryUnpin(first));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryReadPin(first, 0, out _));
        Assert.AreEqual(M1HandleStatus.Success, t.TryReadPin(second, 0, out word));
        Assert.AreEqual(-21L, word);
        Ledger(t, 1, 4, 1, 2, 0);
        Assert.AreEqual(M1HandleStatus.Success, t.TryUnpin(second));
        Ledger(t, 0, 0, 0, 0, 1);
        var reused = Install(t, 2, 4);
        Assert.AreEqual(new M1LocalHandle(1, 2).Pack(), reused.Word);
        for (int i = 0; i < 4; i++) Read(t, reused, i, 0);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryReadWord(borrow, 0, out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryReadPin(second, 0, out _));
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref reused, out _));
        Ledger(t, 0, 0, 0, 0, 2);
    }
    /// <summary>Verifies move preserves all aliases and sparse payload even when extents overlap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MovePreservesAllAliasesAndSparsePayloadEvenWhenExtentsOverlap()
    {
        var t = Table();
        var owner = Install(t, 2, 5);
        Assert.AreEqual(M1HandleStatus.Success, t.TryBorrow(owner, out var alias));
        Assert.AreEqual(M1HandleStatus.Success, t.TryRetain(alias, out var retained));
        Assert.AreEqual(M1HandleStatus.Success, t.TryWriteWord(alias, 0, -321));
        Assert.AreEqual(M1HandleStatus.Success, t.TryWriteWord(retained, 4, M1LocalHandle.MaximumWord));
        long word = owner.Word;
        var blocker = Install(t, 12, 3);
        Assert.AreEqual(M1HandleStatus.Success, t.TryWriteWord(blocker, 2, 99));
        var pin = Pin(t, alias);
        Assert.AreEqual(M1HandleStatus.ObjectBusy, t.TryRelocate(alias, 2));
        Assert.AreEqual(M1HandleStatus.ObjectBusy, t.TryRelocate(alias, 4));
        Assert.AreEqual(M1HandleStatus.ObjectBounds, t.TryRelocate(alias, 16));
        Assert.AreEqual(M1HandleStatus.Success, t.TryUnpin(pin));
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded, t.TryRelocate(alias, 10));
        Assert.AreEqual(M1HandleStatus.Success, t.TryInspect(alias, out var old, out var owners));
        Assert.AreEqual(2, old.Base);
        Assert.AreEqual(2L, owners);
        Read(t, alias, 0, -321); Read(t, blocker, 2, 99);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelocate(retained, 4)); // overlapping move
        Assert.AreEqual(word, owner.Word);
        Assert.AreEqual(word, alias.Word);
        Assert.AreEqual(word, retained.Word);
        foreach (var r in new[] { owner, alias, retained })
        {
            Assert.AreEqual(M1HandleStatus.Success, t.TryInspect(r, out var current, out owners));
            Assert.AreEqual(4, current.Base);
            Assert.AreEqual(2L, owners);
            Read(t, r, 0, -321);
            Read(t, r, 1, 0);
            Read(t, r, 4, M1LocalHandle.MaximumWord);
        }
        var oldRange = Install(t, 2, 2);
        Read(t, oldRange, 0, 0); Read(t, oldRange, 1, 0);
        Read(t, blocker, 2, 99);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelocate(alias, 4)); // unpinned no-op
        Ledger(t, 3, 10, 0, 3, 0);
        t.Close();
        Ledger(t, 0, 0, 0, 0, 3);
    }
    /// <summary>Verifies pin limits foreign forged tokens and teardown are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PinLimitsForeignForgedTokensAndTeardownAreChecked()
    {
        var directory = new M1ProcessDirectory();
        var a = directory.Create(7);
        var b = directory.Create(8);
        var first = Install(a, 1, 3);
        var second = Install(b, 1, 3);
        Assert.AreEqual(first.Word, second.Word);
        var p = Pin(a, first);
        var q = Pin(b, second);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, b.TryReadPin(p, 0, out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, a.TryUnpin(q));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, a.TryUnpin(new M1KernelPin(p.Backing)));
        Assert.AreEqual(M1HandleStatus.Success, a.TryWritePin(p, 0, 11));
        Assert.AreEqual(M1HandleStatus.Success, b.TryWritePin(q, 0, -11));
        Assert.AreEqual(M1HandleStatus.Success, a.TryRelease(ref first, out _));
        var another = Install(a, 10, 2);
        var r = Pin(a, another);
        Assert.HasCount(1, directory.Exit(7, a)); // one orphan plus one live slot
        Assert.IsFalse(p.Active);
        Assert.IsFalse(r.Active);
        Ledger(a, 0, 0, 0, 0, 2);
        Assert.IsEmpty(a.Close());
        var replacement = directory.Create(7);
        var fresh = Install(replacement, 1, 3);
        Assert.AreEqual(second.Word, fresh.Word);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, replacement.TryInspectPin(p, out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, a.TryReadPin(p, 0, out _));
        Read(replacement, fresh, 0, 0);
        Assert.AreEqual(M1HandleStatus.Success, b.TryReadPin(q, 0, out var v));
        Assert.AreEqual(-11L, v);
        Ledger(b, 1, 3, 1, 1, 0);
        var limited = Table(pins: 1);
        var local = Install(limited, 0, 1);
        var held = Pin(limited, local);
        Assert.AreEqual(M1HandleStatus.ReferenceOverflow, limited.TryPin(local, out var rejected));
        Assert.IsNull(rejected);
        Ledger(limited, 1, 1, 1, 0, 0);
        Assert.AreEqual(M1HandleStatus.Success, limited.TryUnpin(held));
        _ = Pin(limited, local);
        limited.Close();
        Ledger(limited, 0, 0, 0, 0, 1);
    }
    /// <summary>Verifies failed backing install does not consume slot and retired pinned slot can be reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedBackingInstallDoesNotConsumeSlotAndRetiredPinnedSlotCanBeReclaimed()
    {
        var t = Table(words: 10, slots: 2, seed: M1LocalHandle.MaximumGeneration - 1);
        var last = Install(t, 0, 4);
        Assert.AreEqual(new M1LocalHandle(1, M1LocalHandle.MaximumGeneration).Pack(), last.Word);
        var pinned = Pin(t, last);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref last, out _));
        Assert.AreEqual(1, t.RetiredCount);
        Assert.AreEqual(1, t.AvailableSlots);
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded, t.TryInstall(new(1, 3, 2, 2), out var failed));
        Assert.AreEqual(default, failed);
        Assert.AreEqual(M1HandleStatus.ObjectBounds, t.TryInstall(new(1, 9, 2, 2), out failed));
        Assert.AreEqual(default, failed);
        Assert.AreEqual(1, t.AvailableSlots);
        var other = Install(t, 4, 6);
        Assert.AreEqual(new M1LocalHandle(2, 1).Pack(), other.Word);
        Ledger(t, 2, 10, 1, 0, 0);
        Assert.AreEqual(M1HandleStatus.Success, t.TryUnpin(pinned));
        Assert.AreEqual(M1HandleStatus.HandleLimitExceeded, t.TryInstall(new(1, 0, 4, 4), out _));
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref other, out _));
        var next = Install(t, 0, 4);
        Assert.AreEqual(new M1LocalHandle(2, 2).Pack(), next.Word);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref next, out _));
        Ledger(t, 0, 0, 0, 0, 3);
    }
    /// <summary>Verifies architectural end and signed word bounds do not wrap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArchitecturalEndAndSignedWordBoundsDoNotWrap()
    {
        var t = new M1LocalHandleTable(new M1Incarnation(1));
        var r = Install(t, ExpandedMemoryGeometry.LogicalWords - 2, 2);
        Assert.AreEqual(M1HandleStatus.Success, t.TryWriteWord(r, 1, -M1LocalHandle.MaximumWord));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => t.TryWriteWord(r, 0, M1LocalHandle.MaximumWord + 1));
        Assert.AreEqual(M1HandleStatus.ObjectBounds, t.TryReadWord(r, int.MaxValue, out var failed));
        Assert.AreEqual(0L, failed);
        Assert.AreEqual(M1HandleStatus.ObjectBounds, t.TryRelocate(r, int.MaxValue));
        Assert.AreEqual(M1HandleStatus.ObjectBounds, t.TryRelocate(r, ExpandedMemoryGeometry.LogicalWords - 1));
        Read(t, r, 0, 0); Read(t, r, 1, -M1LocalHandle.MaximumWord);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelocate(r, 0));
        Read(t, r, 1, -M1LocalHandle.MaximumWord);
        t.Close();
        Ledger(t, 0, 0, 0, 0, 1);
    }
}
