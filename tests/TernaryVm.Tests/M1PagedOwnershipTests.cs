using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 paged ownership behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1PagedOwnershipTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>Verifies install behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="fields">The fields the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1ReferenceWord Install(M1ContextMemory c,int start,int count,params int[] fields)
    {
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInstall(new(1,start,count,count),fields,out var r));
        return r;
    }
    /// <summary>Verifies release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="r">The r the value supplied and updated by this test or contract helper.</param>
        private static void Release(M1ContextMemory c,ref M1ReferenceWord r)
    {
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryRelease(ref r,out _));
        Assert.AreEqual(default,r);
    }
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="r">The r the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        private static void Read(M1ContextMemory c,M1ReferenceWord r,int offset,long expected)
    {
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryReadWord(r,offset,out var word));
        Assert.AreEqual(expected,word);
    }
    /// <summary>Verifies write behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="r">The r the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
        private static void Write(M1ContextMemory c,M1ReferenceWord r,int offset,long value) =>
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryWriteWord(r,offset,value));
    /// <summary>Verifies ledger behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="kernel">The kernel the scenario value supplied by this test or contract helper.</param>
    /// <param name="committed">The committed the scenario value supplied by this test or contract helper.</param>
    /// <param name="resident">The resident the scenario value supplied by this test or contract helper.</param>
        private static void Ledger(M1MemoryKernel kernel,int committed,int resident)
    {
        Assert.AreEqual(committed,kernel.CommittedPages);
        Assert.AreEqual(resident,kernel.ResidentPages);
        kernel.ValidateInvariants();
    }
    /// <summary>Verifies multiple objects share one page and reclaim only their own words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MultipleObjectsShareOnePageAndReclaimOnlyTheirOwnWords()
    {
        var k = new M1MemoryKernel(3*W);
        var c = k.Create(1);
        var a = Install(c,0,3);
        var b = Install(c,4,3);
        var span = Install(c,W-1,2);
        Assert.AreEqual(2,c.ManagedPageCount);
        Assert.AreEqual(8,c.Handles.BackingWords);
        Ledger(k,2,0);
        Write(c,a,1,-31); Write(c,b,1,99); Write(c,span,1,73);
        Ledger(k,2,2);
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryRead(1,out _));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryWrite(3,77)); // even a free gap
        Assert.AreEqual(M1MemoryStatus.ObjectBusy,c.TryReserve(0,1,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,c.Handles.TryInstall(new(1,1,3,3),out var bad));
        Assert.AreEqual(default,bad);
        Release(c,ref a);
        Read(c,b,1,99);
        var reused = Install(c,0,3);
        Read(c,reused,1,0);
        Assert.AreEqual(2,c.Handles.NonzeroWords);
        Release(c,ref span);
        Ledger(k,1,1);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryRead(W,out _));
        Release(c,ref b);
        Ledger(k,1,1);
        Release(c,ref reused);
        Ledger(k,0,0);
        Assert.AreEqual(0,c.RegionCount);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryReserve(0,1,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryWrite(0,0));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(5,out var scrubbed));
        Assert.AreEqual(0L,scrubbed);
        Ledger(k,1,1);
        k.Exit(1,c);
        Ledger(k,0,0);
    }
    /// <summary>Verifies raw and code pages compete for commitment and failed placement consumes no slot behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawAndCodePagesCompeteForCommitmentAndFailedPlacementConsumesNoSlot()
    {
        var k = new M1MemoryKernel(3*W);
        var a = k.Create(1);
        var b = k.Create(2);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryInstallCode([41]));
        Assert.AreEqual(M1MemoryStatus.Success,a.TryReserve(W,1,M1DataRights.ReadWrite,false,out var raw));
        var x = Install(b,0,1);
        Ledger(k,3,1);
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,a.Handles.TryInstall(new(1,1,2,2),out var denied));
        Assert.AreEqual(default,denied);
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,a.Handles.TryInstall(new(1,2*W,1,1),out denied));
        Assert.AreEqual(0,a.Handles.LiveCount);
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,a.Handles.TryInstall(new(1,W+1,1,1),out _));
        Assert.AreEqual(M1MemoryStatus.Success,a.TryRelease(raw));
        var y = Install(a,2*W,1);
        Assert.AreEqual(x.Word,y.Word);
        Assert.AreEqual(new M1LocalHandle(1,1).Pack(),y.Word);
        Write(a,y,0,123);
        Read(b,x,0,0);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,b.Handles.TryReadWord(y,0,out _));
        Ledger(k,3,2);
        Release(a,ref y); Release(b,ref x);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryFetch(0,out long code));
        Assert.AreEqual(41L,code);
        Ledger(k,1,1);
        k.Exit(1,a); k.Exit(2,b);
        Ledger(k,0,0);
    }
    /// <summary>Verifies relocation stages new pages and rolls back failure on last frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RelocationStagesNewPagesAndRollsBackFailureOnLastFrame()
    {
        var k = new M1MemoryKernel(5*W);
        var c = k.Create(1);
        var r = Install(c,W-2,4,1);
        var child = Install(c,4*W,1);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryStoreOwning(r,1,child));
        Write(c,r,0,101); Write(c,r,3,-202);
        Release(c,ref child);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryBorrow(r,out var alias));
        Ledger(k,3,2);
        k.Frames.FailAfter(1);
        int destination = 3*W-2;
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,c.Handles.TryRelocate(alias,destination));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInspect(alias,out var original,out _));
        Assert.AreEqual(W-2,original.Base);
        Read(c,alias,0,101); Read(c,alias,3,-202);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryObserve(2*W,out _));
        Ledger(k,3,2);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryRelocate(alias,destination));
        Read(c,alias,0,101); Read(c,alias,3,-202);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryLoadOwning(alias,1,out var edge));
        Assert.AreEqual(new M1LocalHandle(2,1).Pack(),edge.Word);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryRead(0,out _));
        Ledger(k,3,2);
        // Overlap the old range and preserve scalar and owning fields.
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryRelocate(r,destination+1));
        Read(c,alias,0,101); Read(c,alias,3,-202);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryLoadOwning(r,1,out var same));
        Assert.AreEqual(edge,same);
        Release(c,ref r);
        Ledger(k,0,0);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryInspect(edge,out _,out _));
    }
    /// <summary>Verifies pinned orphan preserves shared page and owning child until final unpin behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PinnedOrphanPreservesSharedPageAndOwningChildUntilFinalUnpin()
    {
        var k = new M1MemoryKernel(3*W);
        var c = k.Create(1);
        var parent = Install(c,0,2,0);
        var other = Install(c,2,2);
        var child = Install(c,W,2);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryStoreOwning(parent,0,child));
        Write(c,parent,1,17); Write(c,other,1,29); Write(c,child,1,-53);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryPin(parent,out var pin));
        Assert.AreEqual(M1HandleStatus.ObjectBusy,c.Handles.TryRelocate(parent,2*W));
        var stale = parent;
        Release(c,ref child); Release(c,ref parent);
        Ledger(k,2,2);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryReadWord(stale,1,out _));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryReadPin(pin,1,out long value));
        Assert.AreEqual(17L,value);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryLoadOwningPin(pin,0,out var retainedChild));
        Read(c,retainedChild,1,-53);
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryRead(1,out _));
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,c.Handles.TryInstall(new(1,0,2,2),out _));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryUnpin(pin));
        Ledger(k,1,1);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryInspect(retainedChild,out _,out _));
        Read(c,other,1,29);
        var fresh = Install(c,0,2);
        Read(c,fresh,1,0);
        Release(c,ref fresh); Release(c,ref other);
        Ledger(k,0,0);
    }
    /// <summary>Verifies zero writes and conservative relocation headroom are transactional behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ZeroWritesAndConservativeRelocationHeadroomAreTransactional()
    {
        var k = new M1MemoryKernel(W);
        var c = k.Create(1);
        var r = Install(c,0,3);
        k.Frames.FailAfter(0);
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,c.Handles.TryWriteWord(r,0,0));
        Ledger(k,1,0);
        Write(c,r,0,0);
        Ledger(k,1,1);
        Write(c,r,1,99);
        // Destination must fit the intermediate page hold.
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,c.Handles.TryRelocate(r,W));
        Read(c,r,1,99);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryRelocate(r,4));
        Read(c,r,1,99);
        Ledger(k,1,1);
        Release(c,ref r);
        Ledger(k,0,0);
    }
    /// <summary>Verifies exiting context cancels pins and invalidates both memory and handle authority behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExitingContextCancelsPinsAndInvalidatesBothMemoryAndHandleAuthority()
    {
        var k = new M1MemoryKernel(4*W);
        var a = k.Create(7);
        var b = k.Create(8);
        var x = Install(a,0,2,0);
        var y = Install(a,W,2);
        var unrelated = Install(b,0,2);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryStoreOwning(x,0,y));
        Write(a,x,1,723); Write(a,y,1,12); Write(b,unrelated,1,-723);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryPin(x,out var p));
        var stale = x;
        Release(a,ref y); Release(a,ref x);
        k.Exit(7,a);
        Assert.IsNotNull(p);
        Assert.IsFalse(p.Active);
        Assert.IsTrue(a.Handles.Closed);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,a.Handles.TryReadPin(p,1,out _));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,a.TryRead(0,out _));
        Ledger(k,1,1);
        var fresh = k.Create(7);
        var sameWord = Install(fresh,0,2,0);
        Assert.AreEqual(stale.Word,sameWord.Word);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,fresh.Handles.TryInspect(stale,out _,out _));
        Read(fresh,sameWord,1,0); Read(b,unrelated,1,-723);
        Ledger(k,2,1);
        k.Exit(7,fresh); k.Exit(8,b);
        Ledger(k,0,0);
    }
}
