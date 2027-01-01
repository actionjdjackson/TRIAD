using Triad.Architecture;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1MemoryStatus;
using static Triad.TernaryVm.M1.M1DataRights;

namespace TernaryVm.Tests;
/// <summary>Contains m1 shared buffer behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1SharedBufferTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>Verifies ok behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
        private static void Ok(M1MemoryStatus status) => Assert.AreEqual(Success, status);
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Read(M1ContextMemory c, int address, long expected)
    {
        Ok(c.TryRead(address, out long word));
        Assert.AreEqual(expected, word);
    }
    /// <summary>Verifies contract ledger at full capacity survives grantor exit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ContractLedgerAtFullCapacitySurvivesGrantorExit(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(2*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = k.Create(1);
        var b = k.Create(2);
        // Executes a local helper step used by the surrounding test scenario.
                void Check(int committed, int first, int second, int frames)
        {
            k.ValidateInvariants();
            Assert.AreEqual((committed, first, second, frames),
                (k.CommittedPages, a.MappedPages, b.MappedPages, k.ResidentPages));
        }
        Ok(a.TryCreateShared(0, 2, ReadWrite, out var root));
        Check(2,2,0,0);
        Ok(a.TryWrite(0, -7));
        Check(2,2,0,1);
        Ok(a.TryGrantShared(root,b,W,ReadOnly,out var local,out _));
        Check(2,2,2,1);
        Read(b,W,-7);
        Read(b,2*W,0);
        Assert.AreEqual(AccessDenied,b.TryWrite(W,0));
        Assert.AreEqual(AccessDenied,b.TryCopy(W,2*W,1));
        Assert.AreEqual(InvalidProgramCounter,b.TryFetch(W,out _));
        Check(2,2,2,1);
        k.Exit(1,a);
        Check(2,0,2,1);
        Read(b,W,-7);
        Ok(b.TryReleaseShared(local));
        Check(0,0,0,0);
        Ok(b.TryCreateShared(W,1,ReadWrite,out _));
        Ok(b.TryWrite(W+1,9));
        Read(b,W,0);
        k.ValidateInvariants();
    }
    /// <summary>Verifies revocation invalidates only named grant and never revives old tags behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void RevocationInvalidatesOnlyNamedGrantAndNeverRevivesOldTags(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(4*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = k.Create(1);
        var b = k.Create(2);
        var c = k.Create(3);
        Ok(a.TryCreateShared(0,1,ReadWrite,out var root));
        Ok(a.TryGrantShared(root,b,W,ReadWrite,out var local,out var token));
        Assert.IsNotNull(token);
        Ok(a.TryGrantShared(root,c,0,ReadOnly,out _,out var sibling));
        Assert.AreEqual(M1HandleStatus.Success,b.Handles.TryBorrow(local,out var borrow));
        Assert.AreEqual(InvalidHandle,b.TryReleaseShared(root));
        Assert.AreEqual(InvalidHandle,b.TryReleaseShared(M1ReferenceWord.Numeric(local.Word)));
        Assert.AreEqual(AccessDenied,b.TryGrantShared(local,c,W,ReadOnly,out _,out _));
        Assert.AreEqual(AccessDenied,b.TryRevokeShared(token,c));
        Assert.AreEqual(InvalidHandle,b.TryRevokeShared(new(a.Incarnation,token.Extent),a));
        Ok(b.TryWrite(W,17));
        Read(a,0,17);
        Read(c,0,17);
        Ok(b.TryRevokeShared(token,a));
        Assert.AreEqual(UnmappedAddress,b.TryRead(W,out _));
        Assert.AreEqual(M1HandleStatus.InvalidHandle,b.Handles.TryBorrow(borrow,out _));
        Ok(a.TryGrantShared(root,b,W,ReadOnly,out var fresh,out var renewed));
        Assert.AreNotEqual(local.Word,fresh.Word);
        Assert.AreEqual(InvalidHandle,b.TryRevokeShared(token,a));
        Assert.AreEqual(InvalidHandle,b.TryReleaseShared(borrow));
        k.Exit(1,a);
        var replacement = k.Create(1);
        Assert.AreEqual(AccessDenied,b.TryRevokeShared(renewed,replacement));
        Ok(b.TryRevokeShared(renewed,null));
        Read(c,0,17);
        k.Exit(3,c);
        Assert.AreEqual(InvalidHandle,k.Create(3).TryRevokeShared(sibling,null));
        Assert.AreEqual(0,k.CommittedPages);
        k.ValidateInvariants();
    }
    /// <summary>Verifies bounds rights and quota denials do not publish behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void BoundsRightsAndQuotaDenialsDoNotPublish(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(3*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = k.Create(1);
        var b = k.Create(2);
        Ok(a.TryCreateShared(0,2,ReadOnly,out var root));
        Ok(a.TryReserveLowest(1,ReadWrite,out var raw));
        var receipt = a.Handles.PublishExtent(raw!);
        Assert.AreEqual(AccessDenied,a.TryGrantShared(receipt,b,0,ReadOnly,out _,out _));
        Assert.AreEqual(AccessDenied,a.TryGrantShared(root,b,0,ReadWrite,out _,out _));
        Assert.AreEqual(InvalidHandle,a.TryGrantShared(root,new M1MemoryKernel().Create(2),0,ReadOnly,out _,out _));
        Assert.AreEqual(MemoryBounds,a.TryGrantShared(root,b,1,ReadOnly,out _,out _));
        Assert.AreEqual(InvalidSystemCall,a.TryGrantShared(root,b,0,None,out _,out _));
        Assert.AreEqual(M1ExecutionStatus.Success,k.TrySetQuota(b,1));
        Assert.AreEqual(MemoryLimitExceeded,a.TryGrantShared(root,b,0,ReadOnly,out var result,out var token));
        Assert.IsNull(token);
        Assert.AreEqual(default(M1ReferenceWord),result);
        Assert.AreEqual((0,0,0),(b.MappedPages,b.RegionCount,b.Handles.LiveCount));
        Assert.AreEqual(M1ExecutionStatus.Success,k.TrySetQuota(b,2));
        Ok(a.TryGrantShared(root,b,0,ReadOnly,out _,out _));
        Assert.AreEqual(ObjectBusy,a.TryGrantShared(root,b,W,ReadOnly,out _,out _));
        Assert.AreEqual(M1ExecutionStatus.MemoryLimitExceeded,k.TrySetQuota(b,1));
        Assert.AreEqual(1,b.Handles.LiveCount);
        k.ValidateInvariants();
    }
    /// <summary>Verifies failed cross page copy rolls back all aliases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void FailedCrossPageCopyRollsBackAllAliases(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(4*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = k.Create(1);
        var b = k.Create(2);
        Ok(a.TryCreateShared(0,2,ReadWrite,out var root));
        Ok(a.TryGrantShared(root,b,0,ReadWrite,out _,out _));
        Ok(b.TryReserveLowest(1,ReadWrite,out var raw));
        Ok(b.TryWrite(raw!.Base,5));
        Ok(b.TryWrite(raw.Base+1,6));
        k.Frames.FailAfter(1);
        Assert.AreEqual(MemoryLimitExceeded,b.TryCopy(raw.Base,W-1,2));
        Read(a,W-1,0);
        Read(a,W,0);
        Assert.AreEqual(1,k.ResidentPages);
        k.ValidateInvariants();
        Ok(b.TryCopy(raw.Base,W-1,2));
        Read(a,W-1,5);
        Read(a,W,6);
        Assert.AreEqual(3,k.ResidentPages);
        k.ValidateInvariants();
    }
    /// <summary>Verifies repeated destination uses one frame and ordered writes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void RepeatedDestinationUsesOneFrameAndOrderedWrites(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(4*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = k.Create(1);
        var b = k.Create(2);
        Ok(a.TryCreateShared(0,1,ReadWrite,out var root));
        Ok(a.TryGrantShared(root,b,0,ReadWrite,out _,out _));
        Ok(a.TryGrantShared(root,b,W,ReadWrite,out _,out _));
        Ok(b.TryReserveLowest(2,ReadWrite,out var source));
        Ok(b.TryWrite(source!.Base,1));
        Ok(b.TryWrite(source.Base+W,2));
        Ok(b.TryCopy(source.Base,0,2*W));
        Read(a,0,2);
        Read(b,W,2);
        Assert.AreEqual((3,4,3),(k.CommittedPages,b.ResidentPages,k.ResidentPages));
        Ok(a.TryReleaseShared(root));
        k.ValidateInvariants();
        k.Exit(2,b);
        k.ValidateInvariants();
        Assert.AreEqual(0,k.ResidentPages);
    }
    /// <summary>Verifies guard and active service protect grant boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void GuardAndActiveServiceProtectGrantBoundaries(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(5*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = M1ProcessorTests.Register(k,1,M1ProcessorMode.User,1,50);
        var b = M1ProcessorTests.Register(k,2,M1ProcessorMode.User,1,50);
        Ok(a.TryCreateShared(W,1,ReadWrite,out var root));
        Assert.AreEqual(StackBounds,a.TryGrantShared(root,b,b.GuardBase!.Value,ReadOnly,out _,out _));
        Ok(a.TryGrantShared(root,b,W,ReadOnly,out var receipt,out var token));
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TrySchedule(a));
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryEnterService(new(M1HostService.Probe),out var ticket));
        Assert.AreEqual(ObjectBusy,b.TryRevokeShared(token,a));
        Assert.AreEqual(ObjectBusy,b.TryReleaseShared(receipt));
        Assert.AreEqual(ObjectBusy,a.TryGrantShared(root,b,2*W,ReadOnly,out _,out _));
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryCompleteService(ticket,[new(0,0)]));
        Ok(b.TryRevokeShared(token,a));
        k.ValidateInvariants();
    }
    /// <summary>Verifies randomized mappings agree with flat buffer model behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void RandomizedMappingsAgreeWithFlatBufferModel(bool modeled, bool profile)
    {
        var rng = new Random(20261228);
        var k = new M1MemoryKernel(12*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = k.Create(1);
        var b = k.Create(2);
        var words = new long[3*W];
        var touched = new HashSet<int>();
        var grants = new M1GrantToken?[4];
        var writable = new bool[4];
        Ok(a.TryCreateShared(0,3,ReadWrite,out var root));
        for (int i=0; i<1000; i++)
        {
            int slot = rng.Next(4), offset = rng.Next(words.Length);
            int address = slot*words.Length+offset;
            if (grants[slot] is null)
            {
                writable[slot] = rng.Next(2) == 0;
                Ok(a.TryGrantShared(root,b,slot*words.Length,writable[slot] ? ReadWrite : ReadOnly,
                    out _,out grants[slot]));
            }
            else if (rng.Next(4) == 0)
            {
                Ok(b.TryRevokeShared(grants[slot],a));
                grants[slot] = null;
                Assert.AreEqual(UnmappedAddress,b.TryRead(address,out _));
            }
            else
            {
                long value = rng.Next(-100,101);
                if (rng.Next(2) == 0) Ok(a.TryWrite(offset,value));
                else if (writable[slot]) Ok(b.TryWrite(address,value));
                else
                {
                    Assert.AreEqual(AccessDenied,b.TryWrite(address,value));
                    value = words[offset];
                    Read(a,offset,value);
                    Read(b,address,value);
                    k.ValidateInvariants();
                    continue;
                }
                touched.Add(offset/W);
                words[offset] = value;
            }
            int live = grants.Count(g => g is not null);
            Assert.AreEqual((3,live*3,touched.Count,live*touched.Count),
                (k.CommittedPages,b.MappedPages,k.ResidentPages,b.ResidentPages));
            Read(a,offset,words[offset]);
            for (int j=0; j<grants.Length; j++)
                if (grants[j] is not null) Read(b,j*words.Length+offset,words[offset]);
            k.ValidateInvariants();
        }
    }
}
