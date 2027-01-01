using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm memory behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmMemoryTests
{
    private static readonly TritNumber Zero = TritNumber.Parse(new string('0', 27));
    private static readonly TritNumber One = TritNumber.Parse(new string('0', 26) + "+");
    /// <summary>Verifies demand zero and boundary access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DemandZeroAndBoundaryAccess()
    {
        var memory = new ExpandedVmMemory();
        memory.Map(0);
        memory.Map(729);
        memory.Map(387419760);
        Assert.AreEqual(3, memory.MappedPages);
        Assert.AreEqual(Zero, memory.Read(387420488));
        Assert.AreEqual(Zero, memory.Read(728));
        Assert.AreEqual(0, memory.AllocatedFrames);
        memory.Write(728, One);
        memory.Write(729, One);
        memory.Write(387420488, One);
        Assert.AreEqual(One, memory.Read(728));
        Assert.AreEqual(One, memory.Read(729));
        Assert.AreEqual(One, memory.Read(387420488));
        Assert.AreEqual(Zero, memory.Read(730));
        Assert.AreEqual(3, memory.ResidentPages);
        Assert.AreEqual(memory.ResidentPages, memory.AllocatedFrames);
        Assert.AreEqual(2187, memory.ResidentWords);
        memory.Write(728, Zero);
        Assert.AreEqual(3, memory.AllocatedFrames);
        Assert.AreEqual(Zero, memory.Read(728));
    }
    /// <summary>Verifies exhaustion preserves mappings and allows reuse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExhaustionPreservesMappingsAndAllowsReuse()
    {
        var memory = new ExpandedVmMemory();
        for (int i = 0; i < 730; i++) memory.Map(i * 729L);
        for (int i = 0; i < 729; i++) memory.Write(i * 729L + 728, One);
        const long pending = 531441;
        Assert.IsFalse(memory.TryWrite(pending, One));
        Assert.ThrowsExactly<InvalidOperationException>(() => memory.Write(pending, One));
        Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(pending).State);
        Assert.AreEqual(Zero, memory.Read(pending));
        Assert.AreEqual(730, memory.MappedPages);
        Assert.AreEqual(729, memory.AllocatedFrames);
        Assert.AreEqual(729, memory.ResidentPages);
        Assert.AreEqual(One, memory.Read(728));
        Assert.IsTrue(memory.TryWrite(0, One));
        memory.Unmap(0);
        Assert.IsTrue(memory.TryWrite(pending, One));
        Assert.AreEqual(Zero, memory.Read(pending + 728));
        Assert.AreEqual(One, memory.Read(pending));
        Assert.AreEqual(One, memory.Read(1457));
        Assert.AreEqual(memory.ResidentPages, memory.AllocatedFrames);
        for (int i = 1; i < 730; i++) memory.Unmap(i * 729L);
        Assert.AreEqual(0, memory.MappedPages);
        Assert.AreEqual(0, memory.AllocatedFrames);
        Assert.AreEqual(0, memory.ResidentPages);
        Assert.AreEqual(729, memory.ReservedTableEntries);
    }
    /// <summary>Verifies invalid operations do not allocate or release frames behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidOperationsDoNotAllocateOrReleaseFrames()
    {
        var memory = new ExpandedVmMemory();
        memory.Map(0);
        Assert.ThrowsExactly<ArgumentException>(() => memory.Write(0, TritNumber.Parse("+")));
        Assert.ThrowsExactly<ArgumentNullException>(() => memory.Write(0, null!));
        Assert.ThrowsExactly<InvalidOperationException>(() => memory.Read(729));
        Assert.ThrowsExactly<InvalidOperationException>(() => memory.Write(729, One));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => memory.Read(-1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => memory.Write(387420489, One));
        Assert.AreEqual(0, memory.AllocatedFrames);
        memory.Write(0, One);
        Assert.ThrowsExactly<ArgumentException>(() => memory.Unmap(1));
        Assert.ThrowsExactly<InvalidOperationException>(() => memory.Map(0));
        Assert.AreEqual(One, memory.Read(0));
        Assert.AreEqual(1, memory.AllocatedFrames);
        memory.Unmap(0);
        Assert.ThrowsExactly<InvalidOperationException>(() => memory.Unmap(0));
        memory.Map(0);
        Assert.AreEqual(Zero, memory.Read(0));
        Assert.AreEqual(0, memory.AllocatedFrames);
        memory.Unmap(0);
        Assert.AreEqual(0, memory.MappedPages);
    }
}
