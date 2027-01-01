using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 processor behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ProcessorTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;
    /// <summary>Verifies register behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <param name="account">The account the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static M1ContextMemory Register(M1MemoryKernel k,int pid,M1ProcessorMode mode,int account,long budget,int words=32)
    {
        var c = M1StackLoaderTests.Load(k,words,pid);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRegister(c,mode,account,budget));
        return c;
    }
    /// <summary>Verifies observe behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static M1ProcessorObservation Observe(M1Processor p,M1ContextMemory c)
    {
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryObserve(c,out var o));
        Assert.IsNotNull(o);
        return o;
    }
    /// <summary>Verifies same bank behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    
    private static void SameBank(M1ProcessorObservation a,M1ProcessorObservation b)
    {
        Assert.AreEqual(a.Mode,b.Mode);
        Assert.AreEqual(a.Account,b.Account);
        Assert.AreEqual(a.Sp,b.Sp);
        Assert.AreEqual(a.Budget,b.Budget);
        CollectionAssert.AreEqual(a.Registers.ToArray(),b.Registers.ToArray());
    }
    /// <summary>Verifies schedule behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    
    private static void Schedule(M1Processor p,M1ContextMemory c) =>
        Assert.AreEqual(M1ExecutionStatus.Success,p.TrySchedule(c));
    /// <summary>Verifies map behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="first">The first the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="rights">The rights the scenario value supplied by this test or contract helper.</param>
        private static void Map(M1ContextMemory c,int first,int pages,M1DataRights rights=M1DataRights.ReadWrite) =>
        Assert.AreEqual(M1MemoryStatus.Success,c.TryReserve(first*W,pages,rights,false,out _));
    /// <summary>Verifies write behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
        private static void Write(M1ContextMemory c,int address,long word) =>
        Assert.AreEqual(M1MemoryStatus.Success,c.TryWrite(address,word));
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        private static void Read(M1ContextMemory c,int address,long expected)
    {
        Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(address,out long word));
        Assert.AreEqual(expected,word);
    }
    /// <summary>Verifies separate modes and credentials and denied protected edits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void SeparateModesAndCredentialsAndDeniedProtectedEdits(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(8*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var p = k.Processor;
        var u = M1StackLoaderTests.Load(k,32,1);
        var s = M1StackLoaderTests.Load(k,32,2);
        var f = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var alien = M1StackLoaderTests.Load(f,32,3);
        Assert.AreEqual(M1ExecutionStatus.InvalidHandle,p.TryRegister(alien,M1ProcessorMode.User,1,10));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryRegister(u,M1ProcessorMode.Kernel,1,10));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryRegister(u,(M1ProcessorMode)2,1,10));
        Assert.AreEqual(M1ExecutionStatus.InvalidSystemCall,p.TryRegister(u,M1ProcessorMode.User,0,10));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRegister(u,M1ProcessorMode.User,1,10));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRegister(s,M1ProcessorMode.Supervisor,1,10));
        Assert.AreEqual(M1ExecutionStatus.ObjectBusy,p.TryRegister(u,M1ProcessorMode.Supervisor,1,10));
        Assert.AreEqual(M1ExecutionStatus.NoContext,p.TryProtectedEdit());
        Schedule(p,u);
        Assert.AreEqual(M1ProcessorMode.User,p.Mode);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryNumericWrite(3,11));
        var a = Observe(p,u);
        Schedule(p,s);
        Assert.AreEqual(M1ProcessorMode.Supervisor,p.Mode);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryNumericWrite(3,22));
        var b = Observe(p,s);
        Assert.AreEqual(a.Account,b.Account);
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryProtectedEdit());
        var denied = Observe(p,s);
        SameBank(b,denied);
        Assert.AreEqual(b.Pc,denied.Pc);
        Assert.AreEqual(b.Steps+1,denied.Steps);
        Assert.AreEqual(M1ExecutionStatus.ContextStopped,p.TrySchedule(s));
        Schedule(p,u);
        SameBank(a,Observe(p,u));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryProtectedEdit());
        Assert.AreEqual(M1ProcessorMode.User,p.Mode);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(s,M1Recovery.Continue));
        Schedule(p,s);
        Assert.AreEqual(b.Pc+1,Observe(p,s).Pc);
        Assert.AreEqual(22L,Observe(p,s).Registers[3].Word);
        k.ValidateInvariants();
    }
    /// <summary>Verifies budget precedes fetch and faults charge exactly one attempt behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void BudgetPrecedesFetchAndFaultsChargeExactlyOneAttempt(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var p = k.Processor;
        var emptyBudget = Register(k,1,M1ProcessorMode.User,1,0,1);
        Schedule(p,emptyBudget);
        Assert.AreEqual(M1ExecutionStatus.VmInstructionLimit,p.TryInvalidOpcode());
        Assert.AreEqual(0L,Observe(p,emptyBudget).Steps);
        Assert.AreEqual(M1ExecutionStatus.InvalidProgramCounter,p.TryRecover(emptyBudget,M1Recovery.Continue));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryExtendBudget(emptyBudget,1));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(emptyBudget,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryAdvance());
        Assert.AreEqual(M1ExecutionStatus.VmInstructionLimit,p.TryEnterService(new(M1HostService.Probe),out _));
        Assert.AreEqual(1L,Observe(p,emptyBudget).Steps);
        Assert.AreEqual(M1ExecutionStatus.InvalidProgramCounter,p.TryRecover(emptyBudget,M1Recovery.Retry));
        var fetch = Register(k,2,M1ProcessorMode.User,1,2,1);
        Schedule(p,fetch);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryAdvance());
        Assert.AreEqual(M1ExecutionStatus.InvalidProgramCounter,p.TryInvalidOpcode());
        Assert.AreEqual(2L,Observe(p,fetch).Steps);
        Assert.AreEqual(new M1Fault(M1ExecutionStatus.InvalidProgramCounter,1,null),Observe(p,fetch).Fault);
        Assert.AreEqual(M1ExecutionStatus.ContextStopped,p.TryAdvance());
        var decode = Register(k,3,M1ProcessorMode.User,1,2,2);
        Schedule(p,decode);
        Assert.AreEqual(M1ExecutionStatus.InvalidOpcode,p.TryInvalidOpcode());
        Assert.AreEqual(new M1Fault(M1ExecutionStatus.InvalidOpcode,0,1),Observe(p,decode).Fault);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(decode,M1Recovery.Continue));
        Assert.AreEqual(M1ExecutionStatus.InvalidSystemCall,p.TryEnterService(new((M1HostService)17),out _));
        Assert.AreEqual(2L,Observe(p,decode).Steps);
        k.ValidateInvariants();
    }
    /// <summary>Verifies service return preserves caller state and cannot be forged nested or reused behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ServiceReturnPreservesCallerStateAndCannotBeForgedNestedOrReused(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(8*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var p = k.Processor;
        var a = Register(k,1,M1ProcessorMode.Supervisor,5,20);
        var b = Register(k,2,M1ProcessorMode.User,5,20);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryResizeStack(Top-W-2));
        Schedule(p,a);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryNumericWrite(3,41));
        var before = Observe(p,a);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out var ticket));
        Assert.IsNotNull(ticket);
        Assert.AreEqual(M1ProcessorMode.Kernel,p.Mode);
        Assert.AreEqual(1,p.KernelDepth);
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryEnterService(new(M1HostService.Probe),out _));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TrySchedule(b));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryNumericWrite(3,99));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryExtendBudget(a,1));
        k.ValidateInvariants();
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryCompleteService(ticket,[new(0,17)]));
        var after = Observe(p,a);
        Assert.AreEqual(M1ProcessorMode.Supervisor,p.Mode);
        Assert.AreEqual(0,p.KernelDepth);
        Assert.AreEqual(before.Pc+1,after.Pc);
        Assert.AreEqual(before.Steps+1,after.Steps);
        Assert.AreEqual(before.Sp,after.Sp);
        Assert.AreEqual(before.Account,after.Account);
        Assert.AreEqual(before.Budget,after.Budget);
        Assert.AreEqual(17L,after.Registers[0].Word);
        CollectionAssert.AreEqual(before.Registers.Skip(1).ToArray(),after.Registers.Skip(1).ToArray());
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryCompleteService(ticket,[new(0,99)]));
        SameBank(after,Observe(p,a));
        Schedule(p,b);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out var other));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryCompleteService(ticket,[new(0,99)]));
        Assert.AreEqual(0,p.KernelDepth);
        Assert.AreEqual(M1ProcessorMode.User,p.Mode);
        Assert.AreEqual(0L,Observe(p,b).Registers[0].Word);
        Assert.AreEqual(17L,Observe(p,a).Registers[0].Word);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(b,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out other));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryCompleteService(new M1ServiceTicket(),[new(0,88)]));
        Assert.AreEqual(0L,Observe(p,b).Registers[0].Word);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(b,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out other));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryCompleteService(other,[new(3,44)]));
        Assert.AreEqual(0L,Observe(p,b).Registers[3].Word);
        k.ValidateInvariants();
    }
    /// <summary>Verifies invalid continuation and invalid return outputs precede copy side effects behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void InvalidContinuationAndInvalidReturnOutputsPrecedeCopySideEffects(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var p = k.Processor;
        var last = Register(k,1,M1ProcessorMode.User,1,10,1);
        Map(last,1,2); Write(last,W,71); Write(last,2*W,99);
        Schedule(p,last);
        Assert.AreEqual(M1ExecutionStatus.InvalidProgramCounter,p.TryEnterService(new(M1HostService.Copy,W,2*W,1),out var invalid));
        Assert.IsNull(invalid);
        Assert.AreEqual(0,p.KernelDepth);
        Read(last,2*W,99);
        Assert.AreEqual(1L,Observe(p,last).Steps);
        var c = Register(k,2,M1ProcessorMode.User,1,10);
        Map(c,1,2); Write(c,W,22); Write(c,2*W,33);
        Schedule(p,c);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Copy,W,2*W,1),out var ticket));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryCompleteService(ticket,[new(0,42)]));
        Read(c,2*W,33);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(c,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Copy,W,2*W,1),out ticket));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryCompleteService(ticket,[]));
        Read(c,2*W,22);
        Read(last,2*W,99);
        k.ValidateInvariants();
    }
    /// <summary>Verifies denied final copy word and last frame failure preserve state then recover behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void DeniedFinalCopyWordAndLastFrameFailurePreserveStateThenRecover(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(12*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var p = k.Processor;
        var a = Register(k,1,M1ProcessorMode.Supervisor,7,20);
        var b = Register(k,2,M1ProcessorMode.User,7,20);
        Map(a,1,2); Map(a,3,1); Map(a,4,1,M1DataRights.ReadOnly);
        Map(b,3,1); Write(b,4*W-1,999);
        Write(a,2*W-1,11); Write(a,2*W,22); Write(a,4*W-1,99);
        Schedule(p,a);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryNumericWrite(2,12));
        var before = Observe(p,a);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Copy,2*W-1,4*W-1,2),out var ticket));
        int resident = k.ResidentPages, committed = k.CommittedPages;
        Assert.AreEqual(M1ExecutionStatus.AccessDenied,p.TryCompleteService(ticket,[]));
        var after = Observe(p,a);
        SameBank(before,after);
        Assert.AreEqual(before.Pc,after.Pc);
        Assert.AreEqual(before.Steps+1,after.Steps);
        Assert.AreEqual(resident,k.ResidentPages);
        Assert.AreEqual(committed,k.CommittedPages);
        Read(a,4*W-1,99); Read(b,4*W-1,999);
        Assert.AreEqual(M1ExecutionStatus.ContextStopped,p.TryAdvance());
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(a,M1Recovery.Retry));
        Map(a,5,2);
        k.Frames.FailAfter(1);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Copy,2*W-1,6*W-1,2),out ticket));
        Assert.AreEqual(M1ExecutionStatus.MemoryLimitExceeded,p.TryCompleteService(ticket,[]));
        Read(a,6*W-1,0); Read(a,6*W,0);
        Assert.AreEqual(resident,k.ResidentPages);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(a,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Copy,2*W-1,6*W-1,2),out ticket));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryCompleteService(ticket,[]));
        Read(a,6*W-1,11); Read(a,6*W,22);
        Read(b,4*W-1,999);
        k.ValidateInvariants();
    }
    /// <summary>Verifies register tags and owners survive switch and service and cannot be overwritten behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void RegisterTagsAndOwnersSurviveSwitchAndServiceAndCannotBeOverwritten(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var p = k.Processor;
        var a = Register(k,1,M1ProcessorMode.User,7,30);
        var b = Register(k,2,M1ProcessorMode.Supervisor,7,30);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryInstall(new(25,W,1,1),out var owner));
        Assert.AreEqual(M1HandleStatus.Success,b.Handles.TryInstall(new(25,W,1,1),out var foreign));
        Assert.AreEqual(owner.Word,foreign.Word);
        Schedule(p,a);
        Assert.AreEqual(M1ExecutionStatus.InvalidHandle,p.TryMoveOwnerIn(0,ref foreign));
        var old = owner;
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryMoveOwnerIn(0,ref owner));
        Assert.AreEqual(default,owner);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,a.Handles.TryInspect(old,out _,out _));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRegisterMove(0,2));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryBorrowRegister(2,out var borrow));
        Assert.IsNull(borrow.Owner);
        var before = Observe(p,a);
        Schedule(p,b);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryNumericWrite(2,old.Word));
        Assert.AreEqual(M1ExecutionStatus.InvalidHandle,p.TryBorrowRegister(2,out _));
        Schedule(p,a);
        SameBank(before,Observe(p,a));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out var ticket));
        Assert.AreEqual(M1ExecutionStatus.OwnershipViolation,p.TryCompleteService(ticket,[new(0,19)]));
        SameBank(before,Observe(p,a));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(a,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.OwnershipViolation,p.TryNumericWrite(0,0));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(a,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryTakeOwnerOut(0,out owner));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out ticket));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryCompleteService(ticket,[new(0,old.Word)]));
        Assert.IsFalse(Observe(p,a).Registers[0].Tagged);
        Assert.IsTrue(Observe(p,a).Registers[2].Tagged);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryBorrowRegister(2,out var after));
        Assert.AreEqual(borrow,after);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryRelease(ref owner,out _));
        Assert.AreEqual(M1ExecutionStatus.InvalidHandle,p.TryRegisterMove(2,3));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(a,M1Recovery.Continue));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryNumericWrite(2,old.Word));
        Assert.AreEqual(M1ExecutionStatus.InvalidHandle,p.TryBorrowRegister(2,out _));
        k.ValidateInvariants();
    }
    /// <summary>Verifies exit cancels frame and pid reuse cannot restore old authority behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ExitCancelsFrameAndPidReuseCannotRestoreOldAuthority(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var p = k.Processor;
        var c = Register(k,7,M1ProcessorMode.User,1,10);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInstall(new(25,W,1,1),out var owner));
        Schedule(p,c);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryMoveOwnerIn(2,ref owner));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryBorrowRegister(2,out var borrow));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out var ticket));
        k.Exit(7,c);
        Assert.AreEqual(0,p.KernelDepth);
        Assert.IsNull(p.Mode);
        Assert.AreEqual(M1ExecutionStatus.InvalidHandle,p.TryObserve(c,out _));
        Assert.AreEqual(M1ExecutionStatus.InvalidHandle,p.TrySchedule(c));
        Assert.AreEqual(M1ExecutionStatus.NoContext,p.TryCompleteService(ticket,[new(0,99)]));
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryInspect(borrow,out _,out _));
        var fresh = Register(k,7,M1ProcessorMode.Supervisor,1,10);
        Schedule(p,fresh);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out var newTicket));
        Assert.AreEqual(M1ExecutionStatus.PrivilegeViolation,p.TryCompleteService(ticket,[new(0,99)]));
        Assert.AreEqual(M1ProcessorMode.Supervisor,p.Mode);
        Assert.AreEqual(0L,Observe(p,fresh).Registers[0].Word);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(fresh,M1Recovery.Retry));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryEnterService(new(M1HostService.Probe),out newTicket));
        Assert.AreEqual(M1ExecutionStatus.AccessDenied,p.TryDenyService(newTicket));
        Assert.AreEqual(0L,Observe(p,fresh).Pc);
        Assert.AreEqual(0,p.KernelDepth);
        k.Exit(7,fresh);
        Assert.AreEqual(0,k.CommittedPages);
        Assert.AreEqual(0,k.ResidentPages);
        k.ValidateInvariants();
    }
}
