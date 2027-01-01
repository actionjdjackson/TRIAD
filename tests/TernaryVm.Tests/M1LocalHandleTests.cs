using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 local handle behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1LocalHandleTests
{
    private static readonly M1ObjectDescriptor Descriptor = new(1, 729, 5, 3);
    /// <summary>Verifies foundation assembly has no legacy vm dependency behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FoundationAssemblyHasNoLegacyVmDependency()
    {
        var names = typeof(M1LocalHandle).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        CollectionAssert.DoesNotContain(names, "TernaryVm.Core");
        CollectionAssert.DoesNotContain(names, "TernaryAlu");
        CollectionAssert.DoesNotContain(names, "TernaryVm");
    }
    /// <summary>Verifies frozen codec and reserved fields behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FrozenCodecAndReservedFields()
    {
        Assert.AreEqual(0L, default(M1LocalHandle).Pack());
        Assert.AreEqual(3_720_129L, new M1LocalHandle(42, 7).Pack());
        Assert.AreEqual(531_440L, new M1LocalHandle(531_440, 1).Pack());
        Assert.AreEqual(-531_442L, new M1LocalHandle(531_440, 14_348_906).Pack());
        foreach (int id in new[] { 1, 265720, 265721, 531440 })
        foreach (int generation in new[] { 1, 7174453, 7174454, 14348906 })
        {
            var handle = new M1LocalHandle(id, generation);
            Assert.IsTrue(M1LocalHandle.TryDecode(handle.Pack(), out var actual));
            Assert.AreEqual(handle, actual);
        }
        foreach (long invalid in new[] { 1L, -1, 531441, -531441,
            M1LocalHandle.MaximumWord + 1, -M1LocalHandle.MaximumWord - 1, long.MaxValue, long.MinValue })
            Assert.IsFalse(M1LocalHandle.TryDecode(invalid, out _), invalid.ToString());
        Assert.IsTrue(M1LocalHandle.TryDecode(0, out var nil));
        Assert.AreEqual(default, nil);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new M1LocalHandle(0, 1).Pack());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new M1LocalHandle(1, 0).Pack());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => M1ReferenceWord.Numeric(long.MaxValue));
    }
    /// <summary>Verifies numeric forgery foreign tags and pid reuse cannot access slots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NumericForgeryForeignTagsAndPidReuseCannotAccessSlots()
    {
        var directory = new M1ProcessDirectory();
        var a = directory.Create(7);
        var b = directory.Create(8);
        Assert.AreEqual(M1HandleStatus.Success, a.TryInstall(Descriptor, out var owner));
        Assert.AreEqual(M1HandleStatus.Success, b.TryInstall(new(2, 800, 4, 4), out var foreign));
        Assert.AreEqual(531_442L, owner.Word); // slot 1, generation 1
        Assert.AreEqual(owner.Word, foreign.Word);
        Assert.AreEqual(M1HandleStatus.Success, a.TryBorrow(owner, out var borrowed));
        foreach (var bad in new[] { foreign, M1ReferenceWord.Numeric(owner.Word), default,
            borrowed with { Word = new M1LocalHandle(2, 1).Pack() },
            borrowed with { Tag = new M1ProtectedTag(owner.Tag!.Incarnation, owner.Tag.Handle) },
            borrowed with { Owner = new M1OwnerToken(owner.Tag!) } })
        {
            Assert.AreEqual(M1HandleStatus.InvalidHandle, a.TryInspect(bad, out _, out _));
            Assert.AreEqual(M1HandleStatus.InvalidHandle, a.TryRetain(bad, out _));
            var copy = bad;
            Assert.AreEqual(M1HandleStatus.InvalidHandle, a.TryRelease(ref copy, out _));
            Assert.AreEqual(bad, copy);
        }
        Assert.AreEqual(M1HandleStatus.Success, a.TryInspect(owner, out var found, out var owners));
        Assert.AreEqual(Descriptor, found);
        Assert.AreEqual(1L, owners);
        Assert.HasCount(1, directory.Exit(7, a));
        Assert.IsTrue(a.Closed);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, a.TryInspect(borrowed, out _, out _));
        var replacement = directory.Create(7);
        Assert.AreEqual(M1HandleStatus.Success, replacement.TryInstall(Descriptor, out var fresh));
        Assert.AreEqual(owner.Word, fresh.Word);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, replacement.TryInspect(borrowed, out _, out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, replacement.TryInspect(owner, out _, out _));
        Assert.ThrowsExactly<InvalidOperationException>(() => directory.Exit(7, a));
        Assert.AreEqual(M1HandleStatus.Success, replacement.TryInspect(fresh, out _, out _));
        Assert.AreEqual(M1HandleStatus.Success, b.TryInspect(foreign, out _, out _));
        a.ValidateInvariants(); b.ValidateInvariants(); replacement.ValidateInvariants();
    }
    /// <summary>Verifies ownership retain move release and overflow are transactional behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OwnershipRetainMoveReleaseAndOverflowAreTransactional()
    {
        var table = new M1LocalHandleTable(new M1Incarnation(1), 3, 2, 0);
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var a));
        Assert.AreEqual(M1HandleStatus.Success, table.TryBorrow(a, out var borrow));
        var duplicateOwner = a;
        Assert.AreEqual(M1HandleStatus.Success, table.TryRetain(borrow, out var b));
        Assert.AreEqual(M1HandleStatus.ReferenceOverflow, table.TryRetain(a, out var failed));
        Assert.AreEqual(default, failed);
        Assert.AreEqual(2L, table.TotalOwners);
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, table.TryRelease(ref borrow, out var final));
        Assert.IsNull(final);
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, table.TryMove(ref borrow, out _));
        Assert.AreEqual(2L, table.TotalOwners);

        Assert.AreEqual(M1HandleStatus.Success, table.TryMove(ref a, out var moved));
        Assert.AreEqual(default, a);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, table.TryInspect(duplicateOwner, out _, out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, table.TryRelease(ref duplicateOwner, out _));
        Assert.AreEqual(2L, table.TotalOwners);
        Assert.AreEqual(M1HandleStatus.Success, table.TryRelease(ref moved, out final));
        Assert.IsNull(final);
        Assert.AreEqual(1L, table.TotalOwners);
        Assert.AreEqual(M1HandleStatus.Success, table.TryInspect(borrow, out _, out var count));
        Assert.AreEqual(1L, count);
        Assert.AreEqual(M1HandleStatus.Success, table.TryRelease(ref b, out final));
        Assert.AreEqual(Descriptor, final);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, table.TryInspect(borrow, out _, out _));
        Assert.AreEqual(0L, table.TotalOwners);
        Assert.AreEqual(0, table.LiveCount);
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var next));
        Assert.AreEqual(new M1LocalHandle(1, 2).Pack(), next.Word);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, table.TryInspect(borrow, out _, out _));
        table.ValidateInvariants();
    }
    /// <summary>Verifies real architectural retirement does not wrap or consume on rejection behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RealArchitecturalRetirementDoesNotWrapOrConsumeOnRejection()
    {
        var table = new M1LocalHandleTable(new M1Incarnation(3), 2, M1LocalHandle.MaximumWord, 14_348_904);
        Assert.ThrowsExactly<ArgumentException>(() => table.TryInstall(new(1, ExpandedMemoryGeometry.LogicalWords - 1, 2, 1), out _));
        Assert.AreEqual(2, table.AvailableSlots);
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var a));
        Assert.AreEqual(new M1LocalHandle(1, 14_348_905).Pack(), a.Word);
        Assert.AreEqual(M1HandleStatus.Success, table.TryBorrow(a, out var old));
        Assert.AreEqual(M1HandleStatus.Success, table.TryRelease(ref a, out _));
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var last));
        Assert.AreEqual(new M1LocalHandle(1, 14_348_906).Pack(), last.Word);
        Assert.AreEqual(M1HandleStatus.Success, table.TryBorrow(last, out var lastBorrow));
        Assert.AreEqual(M1HandleStatus.Success, table.TryRelease(ref last, out _));
        Assert.AreEqual(1, table.RetiredCount);
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var next));
        Assert.AreEqual(new M1LocalHandle(2, 1).Pack(), next.Word);
        Assert.AreEqual(M1HandleStatus.HandleLimitExceeded, table.TryInstall(Descriptor, out var failed));
        Assert.AreEqual(default, failed);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, table.TryInspect(old, out _, out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, table.TryInspect(lastBorrow, out _, out _));
        Assert.AreEqual(M1HandleStatus.Success, table.TryRelease(ref next, out _));
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var again));
        Assert.AreEqual(new M1LocalHandle(2, 2).Pack(), again.Word);
        table.ValidateInvariants();
    }
    /// <summary>Verifies lowest available slot and teardown releases each local slot once behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LowestAvailableSlotAndTeardownReleasesEachLocalSlotOnce()
    {
        var table = new M1LocalHandleTable(new M1Incarnation(4), 3, 4, 0);
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var first));
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(new(2, 50, 8, 4), out var second));
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(new(3, 70, 8, 4), out var third));
        Assert.AreEqual(M1HandleStatus.HandleLimitExceeded, table.TryInstall(Descriptor, out _));
        Assert.AreEqual(M1HandleStatus.Success, table.TryRelease(ref third, out _));
        Assert.AreEqual(M1HandleStatus.Success, table.TryRelease(ref first, out _));
        Assert.AreEqual(M1HandleStatus.Success, table.TryInstall(Descriptor, out var newFirst));
        Assert.AreEqual(new M1LocalHandle(1, 2).Pack(), newFirst.Word);
        Assert.AreEqual(M1HandleStatus.Success, table.TryRetain(second, out var owner));
        var closed = table.Close();
        CollectionAssert.AreEqual(new[] { Descriptor, new M1ObjectDescriptor(2, 50, 8, 4) }, closed.ToArray());
        Assert.IsFalse(owner.Owner!.Active);
        Assert.IsFalse(second.Owner!.Active);
        Assert.AreEqual(0L, table.TotalOwners);
        Assert.AreEqual(0, table.AvailableSlots);
        Assert.IsEmpty(table.Close());
        Assert.AreEqual(M1HandleStatus.InvalidHandle, table.TryInstall(Descriptor, out _));
        table.ValidateInvariants();
    }
}
