using Triad.TernaryAlu;
using Triad.Text;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array identity mutation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayIdentityMutationTests
{
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber word) => ExpandedVmHandle.Unpack(word);
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Backing(ExpandedVmHeap heap, TritNumber id) => heap.Read(H(id), 1);
    /// <summary>Verifies count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Count(ExpandedVmHeap heap, TritNumber word) => ToInt64(heap.Read(H(word), 0));
    /// <summary>Verifies size behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    
    private static void Size(ExpandedVmHeap heap, TritNumber id, int length, int capacity)
    {
        Assert.IsNull(heap.ArrayIdentitySize(id, out int l, out int c));
        Assert.AreEqual(length, l);
        Assert.AreEqual(capacity, c);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies shared clear retains snapshot edges and exclusive clear reclaims duplicate children behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedClearRetainsSnapshotEdgesAndExclusiveClearReclaimsDuplicateChildren()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.IsNull(heap.CreateString(Utf9TEncoding.Instance.Encode("shared"), out var child));
        Assert.IsNull(heap.CreateArrayIdentity(0, 4, false, out var a));
        Assert.IsNull(heap.AppendArrayIdentity(a, child));
        Assert.IsNull(heap.AppendArrayIdentity(a, child));
        Assert.IsNull(heap.StringReference(child, -1));
        Assert.IsNull(heap.SnapshotArrayIdentity(a, out var b));
        Assert.AreEqual(2L, Count(heap, child));
        var old = Backing(heap, b);
        Assert.IsNull(heap.ClearArrayIdentity(a));
        Assert.AreNotEqual(old, Backing(heap, a));
        Assert.AreEqual(old, Backing(heap, b));
        Assert.AreEqual(2L, Count(heap, child));
        Size(heap, a, 0, 4);
        Size(heap, b, 2, 4);
        Assert.IsNull(heap.ShrinkArrayIdentity(a));
        Size(heap, a, 0, 0);
        Assert.IsNull(heap.SnapshotArrayIdentity(b, out var c));
        Assert.IsNull(heap.ShrinkArrayIdentity(b));
        Size(heap, b, 2, 2);
        Size(heap, c, 2, 4);
        Assert.AreEqual(4L, Count(heap, child));
        Assert.IsNull(heap.ClearArrayIdentity(b));
        Assert.AreEqual(2L, Count(heap, child));
        Assert.IsNull(heap.ClearArrayIdentity(c));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringReference(child, 0));
        Assert.IsNull(heap.ArrayIdentityReference(a, -1));
        Assert.IsNull(heap.ArrayIdentityReference(b, -1));
        Assert.IsNull(heap.ArrayIdentityReference(c, -1));
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies clear preflights duplicate counts and fixed shrink preserves policy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ClearPreflightsDuplicateCountsAndFixedShrinkPreservesPolicy()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.IsNull(heap.CreateString(Utf9TEncoding.Instance.Encode("duplicate"), out var child));
        Assert.IsNull(heap.CreateArrayIdentity(0, 2, true, out var a));
        Assert.IsNull(heap.AppendArrayIdentity(a, child));
        Assert.IsNull(heap.AppendArrayIdentity(a, child));
        Assert.IsNull(heap.ShrinkArrayIdentity(a));
        heap.Write(H(child), 0, FromInt64(1)); // corrupted count below multiplicity
        var before = (heap.LiveWords, heap.LiveCount, heap.ResidentPages);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ClearArrayIdentity(a));
        Assert.AreEqual(before, (heap.LiveWords, heap.LiveCount, heap.ResidentPages));
        Assert.AreEqual(child, heap.Read(H(Backing(heap, a)), 4));
        Assert.AreEqual(child, heap.Read(H(Backing(heap, a)), 5));
        Size(heap, a, 2, 2);
        heap.Write(H(child), 0, FromInt64(3));
        Assert.IsNull(heap.ClearArrayIdentity(a));
        Assert.AreEqual(1L, Count(heap, child));
        Size(heap, a, 0, 2);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.ShrinkArrayIdentity(a));
        Assert.AreEqual(FromInt64(-82), heap.Read(H(Backing(heap, a)), 3));
        Assert.IsNull(heap.ArrayIdentityReference(a, -1));
        Assert.IsNull(heap.StringReference(child, -1));
        Assert.AreEqual(0, heap.LiveWords);
        heap.ValidateAllocationInvariants();
    }
}
