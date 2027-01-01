using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm page table behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmPageTableTests
{
    /// <summary>Verifies sparse tables and reclamation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SparseTablesAndReclamation()
    {
        var table = new ExpandedVmPageTable();
        Assert.AreEqual(729, table.ReservedTableEntries);
        table.Map(0);
        table.Map(729, 0);
        Assert.AreEqual(1458, table.ReservedTableEntries);
        table.Map(531441, 728);
        table.Map(387419760);
        Assert.AreEqual(3, table.AllocatedLeafTables);
        Assert.AreEqual(4, table.MappedPages);
        Assert.AreEqual(2, table.ResidentPages);
        Assert.AreEqual(new ExpandedVmPageLookup(ExpandedVmPageState.Resident, 531440), table.Lookup(532169));
        table.Unmap(0);
        Assert.AreEqual(3, table.AllocatedLeafTables);
        table.Unmap(729);
        table.Unmap(531441);
        table.Unmap(387419760);
        Assert.AreEqual(729, table.ReservedTableEntries);
        Assert.AreEqual(0, table.MappedPages);
        Assert.AreEqual(0, table.ResidentPages);
    }
    /// <summary>Verifies state transitions and offsets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StateTransitionsAndOffsets()
    {
        var table = new ExpandedVmPageTable();
        Assert.AreEqual(new ExpandedVmPageLookup(ExpandedVmPageState.Unmapped, null), table.Lookup(387420488));
        table.Map(387419760);
        Assert.AreEqual(new ExpandedVmPageLookup(ExpandedVmPageState.Nonresident, null), table.Lookup(387420488));
        table.SetFrame(387419760, 0);
        Assert.AreEqual(new ExpandedVmPageLookup(ExpandedVmPageState.Resident, 728), table.Lookup(387420488));
        table.SetFrame(387419760, 728);
        Assert.AreEqual(1, table.ResidentPages);
        Assert.AreEqual(new ExpandedVmPageLookup(ExpandedVmPageState.Resident, 531440), table.Lookup(387420488));
        table.SetFrame(387419760, null);
        Assert.AreEqual(0, table.ResidentPages);
        table.Unmap(387419760);
        Assert.AreEqual(ExpandedVmPageState.Unmapped, table.Lookup(387420488).State);
    }
    /// <summary>Verifies invalid operations preserve mappings behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidOperationsPreserveMappings()
    {
        var table = new ExpandedVmPageTable();
        table.Map(0, 7);
        Assert.ThrowsExactly<InvalidOperationException>(() => table.Map(0, 8));
        Assert.ThrowsExactly<InvalidOperationException>(() => table.Unmap(729));
        Assert.ThrowsExactly<InvalidOperationException>(() => table.SetFrame(729, 0));
        Assert.ThrowsExactly<ArgumentException>(() => table.Map(1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => table.Map(531441, 729));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => table.SetFrame(0, -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => table.Lookup(387420489));
        Assert.AreEqual(1, table.AllocatedLeafTables);
        Assert.AreEqual(1, table.MappedPages);
        Assert.AreEqual(1, table.ResidentPages);
        Assert.AreEqual(new ExpandedVmPageLookup(ExpandedVmPageState.Resident, 5103), table.Lookup(0));
    }
    /// <summary>Verifies every page matches independent flat address oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EveryPageMatchesIndependentFlatAddressOracle()
    {
        var table = new ExpandedVmPageTable();
        for (int page = 0; page < 531441; page++)
            table.Map(page * 729, page % 729);
        Assert.AreEqual(729, table.AllocatedLeafTables);
        Assert.AreEqual(531441, table.MappedPages);
        Assert.AreEqual(532170, table.ReservedTableEntries);
        for (int page = 0; page < 531441; page++)
        {
            int offset = page % 728;
            Assert.AreEqual(new ExpandedVmPageLookup(ExpandedVmPageState.Resident, (page % 729) * 729 + offset),
                table.Lookup(page * 729 + offset));
            table.Unmap(page * 729);
        }
        Assert.AreEqual(0, table.AllocatedLeafTables);
        Assert.AreEqual(0, table.ResidentPages);
        Assert.AreEqual(0, table.MappedPages);
    }
}
