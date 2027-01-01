using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1ExecutionStatus;

namespace TernaryVm.Tests;
/// <summary>Contains m1 assign quota behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1AssignQuotaTests
{
    /// <summary>Verifies ok behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
        private static void Ok(M1ExecutionStatus s) => Assert.AreEqual(Success,s);
    /// <summary>Verifies start behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="calls">The calls the scenario value supplied by this test or contract helper.</param>
    /// <param name="user">The user the scenario value supplied by this test or contract helper.</param>
    /// <param name="halt">The halt the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ContextMemory Start(M1MemoryKernel k, int pid, long id, long pages,
        int calls = 1, bool user = false, bool halt = true, int budget = 50)
    {
        // Executes a local helper step used by the surrounding test scenario.
                static string Encode(TernaryVmOpcode op,int d,long value) =>
            TernaryVmInstructionCodec.Encode(new(op,d,0,0,value)).ToString();
        List<string> words = [
            Encode(TernaryVmOpcode.LoadImmediate,0,id),
            Encode(TernaryVmOpcode.LoadImmediate,2,pages),
            Encode(TernaryVmOpcode.LoadImmediate,5,4384)
        ];
        words.AddRange(Enumerable.Repeat(Encode(TernaryVmOpcode.SystemCall,0,13),calls));
        if (halt) words.Add(Encode(TernaryVmOpcode.Halt,0,0));
        string image = $"TRIADVM 5\nprofile M1\nentry 0\nwords {words.Count}\n" + string.Join('\n',words) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(pid,image,out var s));
        Assert.IsNotNull(s);
        Ok(k.Processor.TryRegister(s,user ? M1ProcessorMode.User : M1ProcessorMode.Supervisor,1,budget));
        Ok(k.Processor.TrySchedule(s));
        for (int i=0;i<3;i++) Ok(k.Processor.TryStep());
        return s;
    }
    /// <summary>Verifies attempt behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Attempt(M1MemoryKernel k,M1ContextMemory s,M1ExecutionStatus expected)
    {
        var p=k.Processor;
        var before=M1ProcessorTests.Observe(p,s);
        var ledger=(k.CommittedPages,k.ResidentPages);
        Assert.AreEqual(expected,p.TryStep());
        var after=M1ProcessorTests.Observe(p,s);
        Assert.AreEqual(before.Pc+(expected==Success ? 1 : 0),after.Pc);
        Assert.AreEqual(before.Steps+1,after.Steps);
        Assert.AreEqual(before.Sp,after.Sp);
        Assert.AreEqual(before.Mode,p.Mode);
        Assert.AreEqual(0,p.KernelDepth);
        Assert.AreEqual(ledger,(k.CommittedPages,k.ResidentPages));
        CollectionAssert.AreEqual(before.Registers.ToArray(),after.Registers.ToArray());
        if (expected==Success) Assert.IsNull(after.Fault);
        else Assert.AreEqual(new M1Fault(expected,before.Pc,before.Pc+1),after.Fault);
        k.ValidateInvariants();
    }
    /// <summary>Verifies recycled pid and redelegation never revive old identifier behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void RecycledPidAndRedelegationNeverReviveOldIdentifier(bool modeled, bool profile)
    {
        var k=new M1MemoryKernel(10*729, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var s=Start(k,1,1,3,2);
        var a=k.Create(8);
        Ok(k.TrySetQuota(a,1));
        Ok(k.TrySetCeiling(s,4));
        Ok(k.TryDelegate(s,a,out long first));
        Assert.AreEqual(1L,first);
        Ok(k.TryDelegate(s,a,out long same));
        Assert.AreEqual(first,same);
        Ok(k.TryWithdraw(s,a));
        Ok(k.TryDelegate(s,a,out long next));
        Assert.AreEqual(2L,next);
        Attempt(k,s,AccessDenied);
        Assert.AreEqual(1,a.QuotaPages);
        Ok(k.Processor.TryRecover(s,M1Recovery.Continue));
        k.Exit(8,a);
        var b=k.Create(8);
        Ok(k.TrySetQuota(b,2));
        Ok(k.TryDelegate(s,b,out long third));
        Assert.AreEqual(3L,third);
        Attempt(k,s,AccessDenied);
        Assert.AreEqual(2,b.QuotaPages);
        Ok(k.Processor.TryRecover(s,M1Recovery.Continue));
        Ok(k.Processor.TryStep());
        k.ValidateInvariants();
    }
    /// <summary>Verifies equal local ids select only their own targets and preserve owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void EqualLocalIdsSelectOnlyTheirOwnTargetsAndPreserveOwners(bool modeled, bool profile)
    {
        var k=new M1MemoryKernel(12*729, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a=k.Create(7);
        var b=k.Create(8);
        Ok(k.TrySetQuota(a,1));
        Ok(k.TrySetQuota(b,1));
        var s=Start(k,1,1,3);
        var t=Start(k,2,1,4);
        Ok(k.TrySetCeiling(s,5));
        Ok(k.TrySetCeiling(t,5));
        Ok(k.TryDelegate(s,a,out long x));
        Ok(k.TryDelegate(t,b,out long y));
        Assert.AreEqual(x,y);
        Assert.AreEqual(M1HandleStatus.Success,t.Handles.TryInstall(new(27,729,1,1),out var owner));
        Ok(k.Processor.TryMoveOwnerIn(7,ref owner));
        Attempt(k,t,Success);
        Assert.AreEqual((1,4),(a.QuotaPages,b.QuotaPages));
        Ok(k.Processor.TrySchedule(s));
        Attempt(k,s,Success);
        Assert.AreEqual((3,4),(a.QuotaPages,b.QuotaPages));
        Assert.AreEqual(0,a.MappedPages);
        Assert.AreEqual(0,b.MappedPages);
    }
    /// <summary>Verifies ceiling denial and explicit retry check all supervisors behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void CeilingDenialAndExplicitRetryCheckAllSupervisors(bool modeled, bool profile)
    {
        var k=new M1MemoryKernel(10*729, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a=k.Create(7);
        Ok(k.TrySetQuota(a,1));
        var t=Start(k,2,1,2);
        var s=Start(k,1,1,4);
        Ok(k.TrySetCeiling(s,5));
        Ok(k.TrySetCeiling(t,3));
        Ok(k.TryDelegate(t,a));
        Ok(k.TryDelegate(s,a));
        Attempt(k,s,MemoryLimitExceeded);
        Assert.AreEqual(1,a.QuotaPages);
        Ok(k.TrySetCeiling(t,4));
        Assert.AreEqual(ContextStopped,k.Processor.TryStep());
        Ok(k.Processor.TryRecover(s,M1Recovery.Retry));
        Attempt(k,s,Success);
        Assert.AreEqual(4L,k.AssignedPages(t));
        Assert.AreEqual(4L,k.AssignedPages(s));
    }
    /// <summary>Verifies invalid inputs and continuation cannot edit limits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void InvalidInputsAndContinuationCannotEditLimits(bool modeled, bool profile)
    {
        foreach (var (id,pages,user,halt,expected) in new[] {
            (1,2,true,true,AccessDenied),(0,2,false,true,InvalidSystemCall),
            (-1,2,false,true,InvalidSystemCall),(1,-1,false,true,InvalidSystemCall),
            (1,9,false,true,InvalidSystemCall),(7,2,false,true,AccessDenied),
            (1,2,false,false,InvalidProgramCounter),(1,0,false,true,MemoryLimitExceeded)})
        {
            var k=new M1MemoryKernel(8*729, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
            var a=M1StackLoaderTests.Load(k,1,7);
            Ok(k.TrySetQuota(a,1));
            var s=Start(k,1,id,pages,user:user,halt:halt);
            if (!user)
            {
                Ok(k.TrySetCeiling(s,4));
                Ok(k.TryDelegate(s,a));
            }
            Attempt(k,s,expected);
            Assert.AreEqual(1,a.QuotaPages);
        }
    }
    /// <summary>Verifies budget and forged host entry cannot bypass frame checks behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void BudgetAndForgedHostEntryCannotBypassFrameChecks(bool modeled, bool profile)
    {
        var k=new M1MemoryKernel(8*729, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a=k.Create(7);
        Ok(k.TrySetQuota(a,1));
        var s=Start(k,1,1,2,budget:3);
        Ok(k.TrySetCeiling(s,4));
        Ok(k.TryDelegate(s,a));
        Assert.AreEqual(VmInstructionLimit,k.Processor.TryStep());
        Assert.AreEqual(3L,M1ProcessorTests.Observe(k.Processor,s).Steps);
        Assert.AreEqual(PrivilegeViolation,k.AssignFromFrame(new M1ServiceTicket()));
        Ok(k.Processor.TryExtendBudget(s,2));
        Ok(k.Processor.TryRecover(s,M1Recovery.Retry));
        Assert.AreEqual(InvalidSystemCall,k.Processor.TryEnterService(new(M1HostService.AssignQuota,1,2),out var ticket));
        Assert.IsNull(ticket);
        Assert.AreEqual(1,a.QuotaPages);
        Ok(k.Processor.TryRecover(s,M1Recovery.Retry));
        Attempt(k,s,Success);
        Assert.AreEqual(2,a.QuotaPages);
    }
}
