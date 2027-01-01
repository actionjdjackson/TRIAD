using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm memory profile behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmMemoryProfileTests
{
    /// <summary>Verifies geometry matches contract behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void GeometryMatchesContract()
    {
        Assert.AreEqual(531441, ExpandedVmMemoryProfile.PhysicalAddress(728, 728) + 1);
        Assert.AreEqual(387420489, ExpandedVmMemoryProfile.Encode(728, 728, 728) + 1);
        Assert.AreEqual(729, (ExpandedVmMemoryProfile.Encode(728, 728, 728) + 1) /
            (ExpandedVmMemoryProfile.PhysicalAddress(728, 728) + 1));
    }
    /// <summary>Verifies array capacity matches expanded geometry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArrayCapacityMatchesExpandedGeometry()
    {
        var profile = typeof(ExpandedVmMemoryProfile);

        int headerWords = (int)profile
            .GetField(nameof(ExpandedVmMemoryProfile.ArrayHeaderWords))!
            .GetRawConstantValue()!;

        int maximumCapacity = (int)profile
            .GetField(nameof(ExpandedVmMemoryProfile.MaximumSingleWordArrayCapacity))!
            .GetRawConstantValue()!;

        int logicalWords = ExpandedVmMemoryProfile.Encode(728, 728, 728) + 1;

        Assert.AreEqual(3, headerWords);
        Assert.AreEqual(387420486, maximumCapacity);
        Assert.AreEqual(logicalWords, maximumCapacity + headerWords);
    }
    /// <summary>Verifies address boundaries round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AddressBoundariesRoundTrip()
    {
        foreach (int address in new[] { 0, 1, 728, 729, 730, 531440, 531441, 387420488 })
        {
            var (d, p, o) = ExpandedVmMemoryProfile.Decode(address);
            Assert.AreEqual(address, ExpandedVmMemoryProfile.Encode(d, p, o));
        }
        Assert.AreEqual((0, 1, 0), ExpandedVmMemoryProfile.Decode(729));
        Assert.AreEqual((1, 0, 0), ExpandedVmMemoryProfile.Decode(531441));
        Assert.AreEqual((728, 728, 728), ExpandedVmMemoryProfile.Decode(387420488));
    }
    /// <summary>Verifies every logical page boundary round trips behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EveryLogicalPageBoundaryRoundTrips()
    {
        for (int page = 0; page < ExpandedVmMemoryProfile.LogicalPages; page++)
        {
            int start = page * ExpandedVmMemoryProfile.PageWords;
            var (d, p, o) = ExpandedVmMemoryProfile.Decode(start);
            Assert.AreEqual(0, o);
            Assert.AreEqual(start, ExpandedVmMemoryProfile.Encode(d, p, o));
            Assert.AreEqual(start + 728, ExpandedVmMemoryProfile.Encode(d, p, 728));
        }
    }
    /// <summary>Verifies physical address boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PhysicalAddressBoundaries()
    {
        Assert.AreEqual(0, ExpandedVmMemoryProfile.PhysicalAddress(0, 0));
        Assert.AreEqual(531440, ExpandedVmMemoryProfile.PhysicalAddress(728, 728));
    }
    /// <summary>Verifies invalid addresses and fields are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidAddressesAndFieldsAreRejected()
    {
        foreach (long address in new[] { long.MinValue, -1L, 387420489L, long.MaxValue })
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ExpandedVmMemoryProfile.Decode(address));
        foreach (int field in new[] { -1, 729, int.MaxValue })
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ExpandedVmMemoryProfile.Encode(field, 0, 0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ExpandedVmMemoryProfile.Encode(0, field, 0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ExpandedVmMemoryProfile.Encode(0, 0, field));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ExpandedVmMemoryProfile.PhysicalAddress(field, 0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ExpandedVmMemoryProfile.PhysicalAddress(0, field));
        }
    }
}
