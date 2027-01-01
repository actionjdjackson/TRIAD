using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1ExecutionStatus;

namespace TernaryVm.Tests;
/// <summary>Contains m1 control map behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ControlMapTests
{
    /// <summary>Verifies full width ceiling and last pid do not alias link or mapping behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FullWidthCeilingAndLastPidDoNotAliasLinkOrMapping()
    {
        var k = new M1MemoryKernel(6*729, M1PageMode.Modeled, true);
        var s = M1ProcessorTests.Register(k,1,M1ProcessorMode.Supervisor,1,100);
        var c = k.Create(int.MaxValue);
        var map = s.Control!;
        Assert.AreEqual(Success,k.TrySetCeiling(s,long.MaxValue));
        Assert.AreEqual(long.MaxValue,map.Ceiling);
        Assert.AreEqual(Success,k.TryDelegate(s,c,out long id));
        Assert.AreEqual(Success,s.TryConnectShared(c,out _,out _));
        Assert.AreEqual(Success,c.TryConnectShared(s,out _,out _));
        Assert.AreEqual(12L,map.Store.Usage.ActiveWords);
        Assert.AreEqual(id,map.Read(M1ControlMap.DelegateAt(int.MaxValue)));
        Assert.AreEqual(Success,k.TrySetCeiling(s,6));
        var before = map.Store.Usage.Writes;
        Assert.AreEqual(MemoryLimitExceeded,k.TrySetCeiling(s,5));
        Assert.AreEqual(before,map.Store.Usage.Writes);
        k.Exit(int.MaxValue,c);
        Assert.AreEqual(7L,map.Store.Usage.ActiveWords);
        Assert.AreEqual(0L,c.Control!.Store.Usage.AllocatedBlockWords);
        var replacement = k.Create(int.MaxValue);
        Assert.AreEqual(AccessDenied,k.TryAssignDelegated(s,replacement,0));
        Assert.AreEqual(Success,k.TryDelegate(s,replacement,out long next));
        Assert.AreEqual(id+1,next);
        k.Exit(1,s);
        Assert.AreEqual(0L,map.Store.Usage.AllocatedBlockWords);
        k.ValidateInvariants();
    }
    /// <summary>Verifies protected limit controls admission and bad grant prevents payload access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProtectedLimitControlsAdmissionAndBadGrantPreventsPayloadAccess()
    {
        var k = new M1MemoryKernel(2*729,M1PageMode.Modeled,true);
        var a = k.Create(1);
        var b = k.Create(2);
        var control = b.Control!;
        control.Limit = 0;
        Assert.AreEqual(M1MemoryStatus.Success,a.TryCreateShared(0,1,M1DataRights.ReadWrite,out var owner));
        long? writes = control.Store.Usage.Writes;
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,
            a.TryGrantShared(owner,b,0,M1DataRights.ReadOnly,out _,out _));
        Assert.AreEqual(writes,control.Store.Usage.Writes);
        Assert.AreEqual(Success,k.TrySetQuota(b,1));
        Assert.AreEqual(M1MemoryStatus.Success,
            a.TryGrantShared(owner,b,0,M1DataRights.ReadOnly,out var receipt,out _));
        Assert.AreEqual(14L,control.Store.Usage.ActiveWords);
        long at = M1ControlMap.GrantAt(0);
        control.Write(at,[0]);
        Assert.ThrowsExactly<InvalidOperationException>(() => b.TryRead(0,out _));
        control.Write(at,[receipt.Word]);
        Assert.AreEqual(M1MemoryStatus.Success,b.TryRead(0,out _));
        Assert.AreEqual(0,k.ResidentPages);
        k.Exit(2,b);
        k.Exit(1,a);
        Assert.AreEqual(0L,k.Sequences!.Store.Usage.ActiveWords);
        k.ValidateInvariants();
    }
}
