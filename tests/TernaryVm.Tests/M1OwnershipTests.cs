using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 ownership behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1OwnershipTests
{
    /// <summary>Verifies table behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="slots">The slots the scenario value supplied by this test or contract helper.</param>
    /// <param name="owners">The owners the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1LocalHandleTable Table(int slots = 10, int owners = 4, int words = 40) =>
        new(new M1Incarnation(1), slots, owners, 0, words, 4);
    /// <summary>Verifies install behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="fields">The fields the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ReferenceWord Install(M1LocalHandleTable t, int start, params int[] fields)
    {
        Assert.AreEqual(M1HandleStatus.Success, t.TryInstall(new(1, start, 3, 3), fields, out var r));
        return r;
    }
    /// <summary>Verifies load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    /// <param name="parent">The parent the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ReferenceWord Load(M1LocalHandleTable t, M1ReferenceWord parent, int offset)
    {
        Assert.AreEqual(M1HandleStatus.Success, t.TryLoadOwning(parent, offset, out var value));
        Assert.IsNull(value.Owner);
        return value;
    }
    /// <summary>Verifies owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    /// <param name="reference">The reference the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Owners(M1LocalHandleTable t, M1ReferenceWord reference, long expected)
    {
        Assert.AreEqual(M1HandleStatus.Success, t.TryInspect(reference, out _, out long owners));
        Assert.AreEqual(expected, owners);
        t.ValidateInvariants();
    }
    /// <summary>Verifies release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    /// <param name="r">The r the value supplied and updated by this test or contract helper.</param>
    
    private static void Release(M1LocalHandleTable t, ref M1ReferenceWord r)
    {
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref r, out _));
        Assert.AreEqual(default, r);
        t.ValidateInvariants();
    }
    /// <summary>Verifies empty behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaimed">The reclaimed the scenario value supplied by this test or contract helper.</param>
    
    private static void Empty(M1LocalHandleTable t, long reclaimed)
    {
        t.ValidateInvariants();
        Assert.AreEqual(0, t.LiveCount);
        Assert.AreEqual(0L, t.TotalOwners);
        Assert.AreEqual(0, t.BackingCount);
        Assert.AreEqual(0, t.BackingWords);
        Assert.AreEqual(0, t.NonzeroWords);
        Assert.AreEqual(0, t.OwningFieldCount);
        Assert.AreEqual(0, t.OwningEdgeCount);
        Assert.AreEqual(0, t.PinCount);
        Assert.AreEqual(reclaimed, t.ReclaimedCount);
    }
    /// <summary>Verifies diamond and duplicate edges keep one child alive until last owning field disappears behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DiamondAndDuplicateEdgesKeepOneChildAliveUntilLastOwningFieldDisappears()
    {
        var t = Table();
        var root = Install(t, 0, 0, 1);
        var left = Install(t, 3, 0, 1);
        var right = Install(t, 6, 0);
        var child = Install(t, 9);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(root, [new(0, left), new(1, right)]));
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(left, [new(0, child), new(1, child)]));
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(right, 0, child));
        Owners(t, child, 4);
        Assert.AreEqual(5, t.OwningEdgeCount);
        var staleChild = Load(t, left, 0);
        Assert.AreEqual(staleChild, Load(t, right, 0));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryRelease(ref staleChild, out _));
        Release(t, ref child);
        Release(t, ref left);
        Release(t, ref right);
        Owners(t, staleChild, 3);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(root, 0, default));
        Owners(t, staleChild, 1);
        Assert.AreEqual(3, t.BackingCount);
        Release(t, ref root);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryInspect(staleChild, out _, out _));
        Empty(t, 4);
    }
    /// <summary>Verifies batch checks transient multiplicity before release and self replacement is count neutral behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BatchChecksTransientMultiplicityBeforeReleaseAndSelfReplacementIsCountNeutral()
    {
        var t = Table(owners: 3);
        var parent = Install(t, 0, 0, 1);
        var x = Install(t, 3);
        var y = Install(t, 6);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(parent, [new(0, x), new(1, x)]));
        Owners(t, x, 3);
        var bx = Load(t, parent, 0);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(parent, [new(0, bx), new(1, x)]));
        // Changed offsets retain before release: even a net-neutral move can
        // overflow when the destination differs, and must preserve every field.
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(parent, 1, y));
        Assert.AreEqual(M1HandleStatus.Success, t.TryRetain(x, out var extra));
        Assert.AreEqual(M1HandleStatus.ReferenceOverflow, t.TryStoreOwning(parent, [new(0, y), new(1, x)]));
        Assert.AreEqual(bx, Load(t, parent, 0));
        Assert.AreEqual(y.Word, Load(t, parent, 1).Word);
        Owners(t, x, 3);
        Owners(t, y, 2);
        Release(t, ref extra);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(parent, [new(0, y), new(1, x)]));
        Owners(t, x, 2);
        Owners(t, y, 2);
        // Late failure after planning an earlier change must not publish it.
        Assert.AreEqual(M1HandleStatus.ObjectBounds, t.TryStoreOwning(parent, [new(0, x), new(3, y)]));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryStoreOwning(parent, [new(0, x), new(0, y)]));
        Assert.AreEqual(y.Word, Load(t, parent, 0).Word);
        Assert.AreEqual(x.Word, Load(t, parent, 1).Word);
        Release(t, ref x);
        Release(t, ref y);
        Release(t, ref parent);
        Empty(t, 3);
    }
    /// <summary>Verifies cycles and invalid provenance reject before changing any field behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CyclesAndInvalidProvenanceRejectBeforeChangingAnyField()
    {
        var t = Table();
        var foreign = Table();
        var a = Install(t, 0, 0, 1);
        var b = Install(t, 3, 0, 1);
        var c = Install(t, 6, 0);
        var foreignA = Install(foreign, 0);
        Assert.AreEqual(a.Word, foreignA.Word);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(a, 0, b));
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(b, 0, c));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryStoreOwning(c, 0, a));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryStoreOwning(a, 1, a));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryStoreOwning(b, [new(0, default), new(1, a)]));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryStoreOwning(b, [new(0, default), new(1, foreignA)]));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryStoreOwning(a, 0, M1ReferenceWord.Numeric(b.Word)));
        var copied = b;
        Release(t, ref b);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryStoreOwning(a, 0, copied));
        Assert.AreEqual(c.Word, Load(t, Load(t, a, 0), 0).Word);
        Assert.AreEqual(default, Load(t, a, 1));
        Assert.AreEqual(default, Load(t, c, 0));
        Owners(t, c, 2);
        t.Close();
        foreign.Close();
        Empty(t, 3);
        Empty(foreign, 1);
    }
    /// <summary>Verifies pin held orphan keeps children through slot reuse and final unpin behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PinHeldOrphanKeepsChildrenThroughSlotReuseAndFinalUnpin()
    {
        var t = Table();
        var parent = Install(t, 0, 0);
        var child = Install(t, 3, 0);
        var leaf = Install(t, 6);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(parent, 0, child));
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(child, 0, leaf));
        Assert.AreEqual(M1HandleStatus.Success, t.TryPin(parent, out var p));
        Assert.AreEqual(M1HandleStatus.Success, t.TryPin(parent, out var q));
        var stale = parent;
        Release(t, ref leaf); Release(t, ref child); Release(t, ref parent);
        Assert.AreEqual(2, t.LiveCount);
        Assert.AreEqual(3, t.BackingCount);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryLoadOwning(stale, 0, out _));
        var replacement = Install(t, 9, 0);
        Assert.AreNotEqual(stale.Word, replacement.Word);
        Assert.AreEqual(M1HandleStatus.Success, t.TryLoadOwningPin(p, 0, out var heldChild));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryWritePin(p, 0, 0));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryReadPin(p, 0, out _));
        Owners(t, heldChild, 1);
        Assert.AreEqual(M1HandleStatus.Success, t.TryUnpin(p));
        Owners(t, heldChild, 1);
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryLoadOwningPin(p, 0, out _));
        Assert.AreEqual(M1HandleStatus.Success, t.TryUnpin(q));
        Assert.AreEqual(M1HandleStatus.InvalidHandle, t.TryInspect(heldChild, out _, out _));
        Release(t, ref replacement);
        Empty(t, 4);
    }
    /// <summary>Verifies replacing ancestor with descendant retains before cascading release and relocation preserves fields behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplacingAncestorWithDescendantRetainsBeforeCascadingReleaseAndRelocationPreservesFields()
    {
        var t = Table();
        var a = Install(t, 0, 0);
        var b = Install(t, 3, 0);
        var c = Install(t, 6);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(a, 0, b));
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(b, 0, c));
        Assert.AreEqual(M1HandleStatus.Success, t.TryWriteWord(a, 2, 73));
        Release(t, ref c); Release(t, ref b);
        var descendant = Load(t, Load(t, a, 0), 0);
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(a, 0, descendant));
        Owners(t, descendant, 1);
        Assert.AreEqual(2, t.BackingCount);
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelocate(a, 1));
        Assert.AreEqual(descendant, Load(t, a, 0));
        Assert.AreEqual(M1HandleStatus.Success, t.TryReadWord(a, 2, out var word));
        Assert.AreEqual(73L, word);
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryWriteWord(a, 0, descendant.Word));
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryLoadOwning(a, 2, out _));
        Release(t, ref a);
        Empty(t, 3);
    }
    /// <summary>Verifies invalid layouts do not consume generation and close destroys edge owners and pins behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidLayoutsDoNotConsumeGenerationAndCloseDestroysEdgeOwnersAndPins()
    {
        var t = Table();
        Assert.AreEqual(M1HandleStatus.ObjectBounds, t.TryInstall(new(1, 0, 3, 3), [3], out var bad));
        Assert.AreEqual(default, bad);
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryInstall(new(1, 0, 3, 3), [1, 1], out bad));
        var root = Install(t, 0, 0);
        Assert.AreEqual(new M1LocalHandle(1, 1).Pack(), root.Word);
        var child = Install(t, 3, 0);
        var leaf = Install(t, 6);
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryWriteWord(root, 0, 0));
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(root, 0, child));
        Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(child, 0, leaf));
        Assert.AreEqual(M1HandleStatus.Success, t.TryPin(root, out var pin));
        Release(t, ref child); Release(t, ref leaf); Release(t, ref root);
        Assert.HasCount(2, t.Close());
        Assert.IsNotNull(pin);
        Assert.IsFalse(pin.Active);
        Assert.IsEmpty(t.Close());
        Empty(t, 3);
    }
    /// <summary>Verifies deep acyclic chain reclaims iteratively behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepAcyclicChainReclaimsIteratively()
    {
        const int n = 4096;
        var t = Table(slots: n, words: n * 3);
        var root = Install(t, 0, 0);
        var previous = root;
        for (int i = 1; i < n; i++)
        {
            var next = Install(t, i * 3, 0);
            Assert.AreEqual(M1HandleStatus.Success, t.TryStoreOwning(previous, 0, next));
            if (i > 1) Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref previous, out _));
            previous = next;
        }
        Assert.AreEqual(M1HandleStatus.OwnershipViolation, t.TryStoreOwning(previous, 0, root));
        Assert.AreEqual(M1HandleStatus.Success, t.TryRelease(ref previous, out _));
        t.ValidateInvariants();
        Release(t, ref root);
        Empty(t, n);
    }
}
