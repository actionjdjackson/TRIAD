using Triad.Architecture;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1ExecutionStatus;

namespace TernaryVm.Tests;

[TestClass]
public sealed class M1QuotaTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;
    private static M1ContextMemory Start(M1MemoryKernel k, int pid, bool supervisor = false) =>
        M1ProcessorTests.Register(k, pid, supervisor ? M1ProcessorMode.Supervisor : M1ProcessorMode.User, 1, 50);
    private static void Ok(M1ExecutionStatus status) => Assert.AreEqual(Success, status);
    private static M1PageExtent Reserve(M1ContextMemory c, int pages)
    {
        Assert.AreEqual(M1MemoryStatus.Success, c.TryReserveLowest(pages, M1DataRights.ReadWrite, out var extent));
        Assert.IsNotNull(extent);
        return extent;
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ThreeAdditionalPagesRequireReleaseThenReductionBeforeReassignment(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(12*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var s = Start(k,1,true);
        var a = Start(k,2);
        var b = Start(k,3);
        Ok(k.TrySetQuota(a,1));
        Ok(k.TrySetQuota(b,1));
        Ok(k.TrySetCeiling(s,5)); // two code pages plus three distributable pages
        Ok(k.TryDelegate(s,a));
        Ok(k.TryDelegate(s,b));
        Ok(k.TryDelegate(s,b));
        Ok(k.Processor.TrySchedule(s));
        Ok(k.Processor.TryAssignQuota(a,3));
        Ok(k.Processor.TryAssignQuota(b,2));
        Assert.AreEqual(3,k.CommittedPages);
        Reserve(a,1);
        var spare = Reserve(a,1);
        Reserve(b,1);
        Assert.AreEqual(MemoryLimitExceeded,k.Processor.TryAssignQuota(b,3));
        Assert.AreEqual(MemoryLimitExceeded,k.Processor.TryAssignQuota(a,2));
        Assert.AreEqual(MemoryLimitExceeded,k.TrySetCeiling(s,4));
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,b.TryReserveLowest(1,M1DataRights.ReadWrite,out _));
        Assert.AreEqual(6,k.CommittedPages);
        Assert.AreEqual(3,k.ResidentPages);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryRelease(spare));
        Assert.AreEqual(MemoryLimitExceeded,k.Processor.TryAssignQuota(b,3));
        Ok(k.Processor.TryAssignQuota(a,2));
        Ok(k.Processor.TryAssignQuota(b,3));
        Reserve(b,1);
        Assert.AreEqual(5L,k.AssignedPages(s));
        Assert.AreEqual(6,k.CommittedPages);
        Assert.AreEqual(0L,M1ProcessorTests.Observe(k.Processor,s).Steps);
        k.ValidateInvariants();
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void RevocationExitAndPidReuseNeverTransferAuthorityOrDiscardData(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(10*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var s = Start(k,1,true);
        var a = Start(k,2);
        Ok(k.TrySetQuota(a,2));
        Ok(k.TrySetCeiling(s,3));
        Ok(k.TryDelegate(s,a));
        var raw = Reserve(a,1);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryWrite(raw.Base,91));
        Ok(k.Processor.TrySchedule(a));
        Assert.AreEqual(AccessDenied,k.Processor.TryAssignQuota(a,3));
        Assert.AreEqual(AccessDenied,k.TrySetCeiling(a,3));
        Ok(k.Processor.TrySchedule(s));
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,s.TryRead(raw.Base,out _));
        Ok(k.TryWithdraw(s,a));
        Assert.AreEqual(AccessDenied,k.Processor.TryAssignQuota(a,3));
        Assert.AreEqual(2,a.QuotaPages);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryRead(raw.Base,out var value));
        Assert.AreEqual(91L,value);
        Ok(k.TrySetQuota(a,3));
        Ok(k.TryDelegate(s,a));
        k.Exit(2,a);
        Assert.AreEqual(0L,k.AssignedPages(s));
        var replacement = Start(k,2);
        Assert.AreEqual(10,replacement.QuotaPages);
        Assert.AreEqual(AccessDenied,k.Processor.TryAssignQuota(replacement,2));
        Assert.AreEqual(InvalidHandle,k.TrySetQuota(a,2));
        Assert.AreEqual(MemoryLimitExceeded,k.TryDelegate(s,replacement));
        Ok(k.TrySetQuota(replacement,2));
        Ok(k.TryDelegate(s,replacement));
        k.Exit(1,s);
        var fresh = Start(k,1,true);
        Ok(k.Processor.TrySchedule(fresh));
        Assert.AreEqual(AccessDenied,k.Processor.TryAssignQuota(replacement,3));
        Assert.AreEqual(2,replacement.QuotaPages);
        k.ValidateInvariants();
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void StackArenaRelocationAndPinsRespectWholeOperationPreflight(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(10*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1);
        Ok(k.TrySetQuota(a,2));
        var guard = a.GuardBase;
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,a.TryResizeStack(Top-W-1));
        Assert.AreEqual(Top,a.StackPointer);
        Assert.AreEqual(guard,a.GuardBase);
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,a.Handles.TryInstall(new(27,2*W-1,2,2),out _));
        Assert.AreEqual(1,a.MappedPages);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryInstall(new(27,W,1,1),out var x));
        Assert.AreEqual(new M1LocalHandle(1,1).Pack(),x.Word);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryInstall(new(27,W+1,1,1),out var y));
        Assert.AreEqual(2,a.MappedPages);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryWriteWord(x,0,56));
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,a.Handles.TryRelocate(x,3*W));
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryReadWord(x,0,out var data));
        Assert.AreEqual(56L,data);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryPin(x,out var pin));
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryRelease(ref x,out _));
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryRelease(ref y,out _));
        Assert.AreEqual(MemoryLimitExceeded,k.TrySetQuota(a,1));
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryUnpin(pin));
        Assert.AreEqual(1,a.MappedPages);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryResizeStack(Top-W));
        Assert.AreEqual(M1MemoryStatus.Success,a.TryResizeStack(Top));
        Ok(k.TrySetQuota(a,1));
        k.ValidateInvariants();
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void GlobalExhaustionDoesNotConsumeLocalHeadroomAndFramesFreezeManagement(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(4*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var s = Start(k,1,true);
        var a = Start(k,2);
        Ok(k.TrySetQuota(a,2));
        Ok(k.TrySetCeiling(s,4));
        Ok(k.TryDelegate(s,a));
        Ok(k.Processor.TrySchedule(s));
        Ok(k.Processor.TryEnterService(new(M1HostService.Probe),out var ticket));
        Assert.AreEqual(PrivilegeViolation,k.Processor.TryAssignQuota(a,3));
        Assert.AreEqual(PrivilegeViolation,k.TryWithdraw(s,a));
        Assert.AreEqual(PrivilegeViolation,k.TrySetQuota(a,3));
        Ok(k.Processor.TryCompleteService(ticket,[new(0,0)]));
        var raw=Reserve(s,2);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,a.TryReserveLowest(1,M1DataRights.ReadWrite,out _));
        Assert.AreEqual(1,a.MappedPages);
        Assert.AreEqual(2,a.QuotaPages);
        Assert.AreEqual(M1MemoryStatus.Success,s.TryRelease(raw));
        Reserve(a,1);
        k.ValidateInvariants();
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ExhaustiveSmallAssignmentsMatchIndependentFeasibilityMatrix(bool modeled, bool profile)
    {
        // Enumerate feasible initial states. Recompute the prospective sum
        // from the two absolute limits, independently of kernel deltas.
        int checkedCases = 0;
        for (int ceiling=2; ceiling<=8; ceiling++)
        for (int x=1; x<=4; x++)
        for (int y=1; y<=4; y++)
        {
            if (x+y>ceiling) continue;
            var k = new M1MemoryKernel(12*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
            var s = Start(k,1,true);
            var a = Start(k,2);
            var b = Start(k,3);
            Ok(k.TrySetQuota(a,x));
            Ok(k.TrySetQuota(b,y));
            Ok(k.TrySetCeiling(s,ceiling));
            Ok(k.TryDelegate(s,a));
            Ok(k.TryDelegate(s,b));
            Ok(k.Processor.TrySchedule(s));
            for (int used=1; used<=x; used++)
            {
                if (used>1) Reserve(a,1);
                for (int proposed=0; proposed<=9; proposed++)
                {
                    bool fits=proposed>=used && proposed+y<=ceiling;
                    Assert.AreEqual(fits ? Success : MemoryLimitExceeded,k.Processor.TryAssignQuota(a,proposed));
                    Assert.AreEqual(fits ? proposed : x,a.QuotaPages);
                    Assert.AreEqual(y,b.QuotaPages);
                    Assert.AreEqual(used+2,k.CommittedPages);
                    Assert.AreEqual(3,k.ResidentPages);
                    Ok(k.Processor.TryAssignQuota(a,x));
                    k.ValidateInvariants();
                    checkedCases++;
                }
            }
        }
        Assert.AreEqual(1400,checkedCases);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void EncodedPageRequestRetriesOnlyAfterExplicitRecovery(bool modeled, bool profile)
    {
        static string Encode(TernaryVmOpcode op, int d, long value) =>
            TernaryVmInstructionCodec.Encode(new(op,d,0,0,value)).ToString();
        string[] code = [
            Encode(TernaryVmOpcode.LoadImmediate,0,2),
            Encode(TernaryVmOpcode.LoadImmediate,2,1),
            Encode(TernaryVmOpcode.LoadImmediate,5,4376),
            Encode(TernaryVmOpcode.SystemCall,0,13),
            Encode(TernaryVmOpcode.Halt,0,0)
        ];
        var k = new M1MemoryKernel(8*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var s = Start(k,1,true);
        var image = "TRIADVM 5\nprofile M1\nentry 0\nwords 5\n" + string.Join('\n',code) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(2,image,out var a));
        Assert.IsNotNull(a);
        var p = k.Processor;
        Ok(p.TryRegister(a,M1ProcessorMode.User,1,6));
        Ok(k.TrySetQuota(a,2));
        Ok(k.TrySetCeiling(s,3));
        Ok(k.TryDelegate(s,a));
        Ok(p.TrySchedule(a));
        Ok(p.TryStep());
        Ok(p.TryStep());
        Ok(p.TryStep());
        var before = M1ProcessorTests.Observe(p,a);
        Assert.AreEqual(MemoryLimitExceeded,p.TryStep());
        var denied = M1ProcessorTests.Observe(p,a);
        Assert.AreEqual(new M1Fault(MemoryLimitExceeded,3,4),denied.Fault);
        Assert.AreEqual(4L,denied.Steps);
        CollectionAssert.AreEqual(before.Registers.ToArray(),denied.Registers.ToArray());
        Assert.AreEqual(0,a.Handles.LiveCount);
        Assert.AreEqual(1,a.MappedPages);
        Ok(p.TrySchedule(s));
        Ok(p.TryAssignQuota(a,3));
        Assert.AreEqual(ContextStopped,p.TrySchedule(a));
        Ok(p.TryRecover(a,M1Recovery.Retry));
        Ok(p.TrySchedule(a));
        Ok(p.TryRun());
        var done = M1ProcessorTests.Observe(p,a);
        Assert.IsTrue(done.Halted);
        Assert.AreEqual(6L,done.Steps);
        Assert.AreEqual(new M1RegisterObservation(new M1LocalHandle(1,1).Pack(),true,true),done.Registers[0]);
        Assert.AreEqual(3,a.MappedPages);
        Assert.AreEqual(2,k.ResidentPages);
        k.Exit(2,a);
        k.Exit(1,s);
        Assert.AreEqual(0,k.CommittedPages);
        k.ValidateInvariants();
    }
}
