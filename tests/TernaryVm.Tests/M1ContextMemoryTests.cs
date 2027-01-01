using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 context memory behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ContextMemoryTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;
    /// <summary>Verifies kernel behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1MemoryKernel Kernel(int pages = 8) => new(pages*W);
    /// <summary>Verifies map behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="rights">The rights the scenario value supplied by this test or contract helper.</param>
    /// <param name="managed">The managed the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1PageExtent Map(M1ContextMemory c, long start, long pages = 1,
        M1DataRights rights = M1DataRights.ReadWrite, bool managed = false)
    {
        Assert.AreEqual(M1MemoryStatus.Success, c.TryReserve(start,pages,rights,managed,out var extent));
        Assert.IsNotNull(extent);
        return extent;
    }
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        private static void Read(M1ContextMemory c,long address,long expected)
    {
        Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(address,out var value));
        Assert.AreEqual(expected,value);
    }
    /// <summary>Verifies write behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
        private static void Write(M1ContextMemory c,long address,long value) =>
        Assert.AreEqual(M1MemoryStatus.Success,c.TryWrite(address,value));
    /// <summary>Verifies ledger behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="committed">The committed the scenario value supplied by this test or contract helper.</param>
    /// <param name="resident">The resident the scenario value supplied by this test or contract helper.</param>
        private static void Ledger(M1MemoryKernel k,int committed,int resident)
    {
        Assert.AreEqual(committed,k.CommittedPages);
        Assert.AreEqual(resident,k.ResidentPages);
        k.ValidateInvariants();
    }
    /// <summary>Verifies full logical geometry and checked displacements behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullLogicalGeometryAndCheckedDisplacements()
    {
        foreach (var (address,region,page,offset) in new[] {
            (0,0,0,0),(728,0,0,728),(729,0,1,0),(4095,0,5,450),
            (4096,0,5,451),(531440,0,728,728),(531441,1,0,0),(Top-1,728,728,728) })
        {
            Assert.IsTrue(M1ContextMemory.TryFields(address,out int r,out int p,out int o));
            Assert.AreEqual((region,page,offset),(r,p,o));
        }
        Assert.IsFalse(M1ContextMemory.TryFields(-1,out _,out _,out _));
        Assert.IsFalse(M1ContextMemory.TryFields(Top,out _,out _,out _));
        Assert.IsFalse(M1ContextMemory.TryAddress(long.MaxValue,1,out _));
        Assert.IsFalse(M1ContextMemory.TryAddress(long.MinValue,-1,out _));
        Assert.IsFalse(M1ContextMemory.TryAddress(0,-1,out _));
        Assert.IsFalse(M1ContextMemory.TryAddress(Top-1,1,out _));
        Assert.IsTrue(M1ContextMemory.TryAddress(Top,-1,out int addressAtTop));
        Assert.AreEqual(Top-1,addressAtTop);
        var k = Kernel();
        var c = k.Create(1);
        Map(c,531441-W,2);
        Map(c,Top-W);
        Assert.AreEqual(3,c.RegionCount);
        Read(c,531440,0); Read(c,531441,0); Read(c,Top-1,0);
        Ledger(k,3,0);
        Write(c,531440,-M1LocalHandle.MaximumWord);
        Write(c,531441,M1LocalHandle.MaximumWord);
        Write(c,Top-1,0); // even a zero write materializes
        Read(c,531440,-M1LocalHandle.MaximumWord);
        Read(c,531441,M1LocalHandle.MaximumWord);
        Ledger(k,3,3);
        Assert.AreEqual(M1MemoryStatus.MemoryBounds,c.TryRead(Top,out _));
        Assert.AreEqual(M1MemoryStatus.MemoryBounds,c.TryWrite(-1,0));
        k.Exit(1,c);
        Assert.AreEqual(0,c.RegionCount);
        Ledger(k,0,0);
    }
    /// <summary>Verifies configurable commitment counts distinct private pages and does not charge reads behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConfigurableCommitmentCountsDistinctPrivatePagesAndDoesNotChargeReads()
    {
        foreach (long invalid in new long[] {0,-W,1,W+1,Top+W,long.MaxValue})
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new M1MemoryKernel(invalid));
        Assert.AreEqual(531441,new M1MemoryKernel().InstalledWords);
        Assert.AreEqual(Top,new M1MemoryKernel(Top).InstalledWords);
        var k = Kernel(2);
        var a = k.Create(1);
        var b = k.Create(2);
        var x = Map(a,0);
        var y = Map(b,0);
        Ledger(k,2,0);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,a.TryReserve(W,1,M1DataRights.ReadWrite,false,out var denied));
        Assert.IsNull(denied);
        Assert.AreEqual(M1MemoryStatus.ObjectBusy,a.TryReserve(0,1,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,a.TryRead(W,out _));
        Assert.AreEqual(M1MemoryStatus.InvalidSystemCall,a.TryReserve(W,0,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1MemoryStatus.InvalidSystemCall,a.TryReserve(W,1,(M1DataRights)2,false,out _));
        Assert.AreEqual(M1MemoryStatus.MemoryBounds,a.TryReserve(1,1,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1MemoryStatus.MemoryBounds,a.TryReserve(0,long.MaxValue,M1DataRights.ReadWrite,false,out _));
        Write(a,5,77); Read(b,5,0);
        Ledger(k,2,1);
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,b.TryRelease(x));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,a.TryRelease(new M1PageExtent(0,1,M1DataRights.ReadWrite,M1PageKind.Raw)));
        Assert.AreEqual(M1MemoryStatus.Success,a.TryRelease(x));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,a.TryRelease(x));
        Assert.AreEqual(0,a.RegionCount);
        Ledger(k,1,0);
        Map(b,W);
        Write(b,W,0);
        Read(b,W+5,0);
        Assert.AreEqual(M1MemoryStatus.Success,b.TryRelease(y));
        Ledger(k,1,1);
        k.Exit(2,b); k.Exit(1,a);
        Ledger(k,0,0);
    }
    /// <summary>Verifies copy denies final destination word and source first without materialization behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CopyDeniesFinalDestinationWordAndSourceFirstWithoutMaterialization()
    {
        var k = Kernel();
        var c = k.Create(1);
        Map(c,0,2);
        Map(c,3*W);
        Map(c,4*W,rights:M1DataRights.ReadOnly);
        Write(c,W-1,41); Write(c,W,42);
        // The first destination word is nonresident: the later denied page
        // cannot allocate a frame or modify the first one.
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryCopy(W-1,4*W-1,2));
        Read(c,4*W-1,0);
        Ledger(k,4,2);
        Write(c,4*W-1,99);
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryCopy(W-1,4*W-1,2));
        Read(c,4*W-1,99);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryCopy(2*W-1,4*W,2));
        Assert.AreEqual(M1MemoryStatus.MemoryBounds,c.TryCopy(Top-1,0,2));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopy(W-1,3*W,2));
        Read(c,3*W,41); Read(c,3*W+1,42);
        Ledger(k,4,3);
    }
    /// <summary>Verifies last frame failure leaves existing and staged destination pages unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LastFrameFailureLeavesExistingAndStagedDestinationPagesUnchanged()
    {
        var k = Kernel(6);
        var c = k.Create(1);
        Map(c,0,3);
        var dst = Map(c,3*W,3);
        Write(c,0,11); Write(c,W,22); Write(c,2*W,33);
        Write(c,3*W,99);
        Ledger(k,6,4);
        k.Frames.FailAfter(1);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,c.TryCopy(0,3*W,3*W));
        Read(c,3*W,99); Read(c,4*W,0); Read(c,5*W,0);
        Ledger(k,6,4);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryObserve(4*W,out var untouched));
        Assert.IsFalse(untouched.Resident);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopy(0,3*W,3*W));
        Read(c,3*W,11); Read(c,4*W,22); Read(c,5*W,33);
        Ledger(k,6,6);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryRelease(dst));
        Map(c,3*W,3);
        Write(c,3*W+1,0); Read(c,3*W,0);
        Ledger(k,6,4);
    }
    /// <summary>Verifies overlap both directions and zero length requires explicit authority behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OverlapBothDirectionsAndZeroLengthRequiresExplicitAuthority()
    {
        var k = Kernel();
        var c = k.Create(1);
        var data = Map(c,W,2);
        long start = 2*W-3;
        for (int i = 0; i < 6; i++) Write(c,start+i,i+1);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopy(start,start+1,6));
        for (int i = 0; i < 6; i++) Read(c,start+1+i,i+1);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopy(start+1,start,6));
        for (int i = 0; i < 6; i++) Read(c,start+i,i+1);
        var high = Map(c,Top-W);
        var ro = Map(c,5*W,rights:M1DataRights.ReadOnly);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopy(3*W,Top,0,data,high));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,c.TryCopy(3*W,Top,0));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryCopy(W,6*W,0,data,ro));
        Assert.AreEqual(M1MemoryStatus.MemoryBounds,c.TryCopy(3*W+1,Top,0,data,high));
        Assert.AreEqual(M1MemoryStatus.MemoryBounds,c.TryCopy(0,0,-1));
        Ledger(k,4,2);
    }
    /// <summary>Verifies managed pages and code rights cannot be bypassed by raw access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ManagedPagesAndCodeRightsCannotBeBypassedByRawAccess()
    {
        var k = Kernel();
        var c = k.Create(1);
        var managed = Map(c,3*W,managed:true);
        Map(c,4*W,rights:M1DataRights.None);
        var code = new long[W+1]; code[0]=1; code[W]=-7;
        k.Frames.FailAfter(1);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,c.TryInstallCode(code));
        Assert.AreEqual(M1MemoryStatus.InvalidProgramCounter,c.TryFetch(0,out _));
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryRead(0,out _));
        Ledger(k,2,0);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryInstallCode(code));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryFetch(W,out long instruction));
        Assert.AreEqual(-7L,instruction);
        Read(c,W+1,0); // padded code read is legal, fetch is not
        Assert.AreEqual(M1MemoryStatus.InvalidProgramCounter,c.TryFetch(W+1,out _));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryWrite(0,9));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryRead(3*W,out _));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryWrite(3*W,9));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryCopy(0,3*W,1));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryRelease(managed));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryRead(4*W,out _));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryWrite(4*W,0));
        Assert.AreEqual(M1MemoryStatus.ObjectBusy,c.TryInstallCode(code));
        Ledger(k,4,2);
        k.Exit(1,c);
        Ledger(k,0,0);
    }
    /// <summary>Verifies context exit and numeric pid reuse never recover old receipts or payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ContextExitAndNumericPidReuseNeverRecoverOldReceiptsOrPayload()
    {
        var k = Kernel();
        var a = k.Create(7);
        var b = k.Create(8);
        var old = Map(a,0);
        Map(b,0);
        Write(a,0,331); Write(b,0,-331);
        k.Exit(7,a);
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,a.TryRead(0,out _));
        var fresh = k.Create(7);
        Assert.AreNotSame(a.Incarnation,fresh.Incarnation);
        Map(fresh,0); Read(fresh,0,0);
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,fresh.TryRelease(old));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,fresh.TryCopy(0,0,0,old,old));
        Assert.ThrowsExactly<InvalidOperationException>(() => k.Exit(7,a));
        Read(b,0,-331);
        Ledger(k,2,1);
        k.Exit(7,fresh); k.Exit(8,b);
        Ledger(k,0,0);
    }
}
