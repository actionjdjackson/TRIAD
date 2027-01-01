using System.Globalization;
using Triad.Architecture;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.TernaryVmOpcode;

namespace TernaryVm.Tests;
/// <summary>Contains m1 instruction execution behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1InstructionExecutionTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;
    /// <summary>Verifies encode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="imm">The imm the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string Encode(TernaryVmOpcode op, int d=0,int a=0,int b=0,long imm=0) =>
        TernaryVmInstructionCodec.Encode(new(op,d,a,b,imm)).ToString();
    /// <summary>Verifies load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ContextMemory Load(M1MemoryKernel k, string[] code, long budget=10000, int pid=1,
        M1ProcessorMode mode=M1ProcessorMode.User)
    {
        string image = $"TRIADVM 5\nprofile M1\nentry 0\nwords {code.Length}\n" + string.Join('\n', code) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(pid,image,out var c));
        Assert.IsNotNull(c);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRegister(c,mode,1,budget));
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TrySchedule(c));
        return c;
    }
    /// <summary>Verifies observe behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ProcessorObservation Observe(M1MemoryKernel k,M1ContextMemory c) =>
        M1ProcessorTests.Observe(k.Processor,c);
    /// <summary>Verifies step behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
    
    private static void Step(M1MemoryKernel k, M1ExecutionStatus status=M1ExecutionStatus.Success) =>
        Assert.AreEqual(status,k.Processor.TryStep());
    /// <summary>Verifies reserve behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="rights">The rights the scenario value supplied by this test or contract helper.</param>
    
    private static void Reserve(M1ContextMemory c, int address, int pages=1, M1DataRights rights=M1DataRights.ReadWrite) =>
        Assert.AreEqual(M1MemoryStatus.Success,c.TryReserve(address,pages,rights,false,out _));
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
        Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(address,out var word));
        Assert.AreEqual(expected,word);
    }
    /// <summary>Verifies shared buffer revocation takes effect at next encoded load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void SharedBufferRevocationTakesEffectAtNextEncodedLoad(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(3*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = k.Create(1);
        var b = Load(k,[
            Encode(LoadImmediate,0,imm:W), Encode(LoadImmediate,1,imm:41),
            Encode(Store,1,0), Encode(TernaryVmOpcode.Load,2,0),
            Encode(TernaryVmOpcode.Load,3,0), Encode(Halt)
        ],pid:2);
        Assert.AreEqual(M1MemoryStatus.Success,a.TryCreateShared(0,1,M1DataRights.ReadWrite,out var root));
        Assert.AreEqual(M1MemoryStatus.Success,a.TryGrantShared(root,b,W,M1DataRights.ReadWrite,out _,out var token));
        for (int i=0;i<4;i++) Step(k);
        Read(a,0,41);
        Assert.AreEqual(M1MemoryStatus.Success,b.TryRevokeShared(token,a));
        Step(k,M1ExecutionStatus.UnmappedAddress);
        var o = Observe(k,b);
        Assert.AreEqual(4L,o.Pc);
        Assert.AreEqual(5L,o.Steps);
        Assert.AreEqual(41L,o.Registers[2].Word);
        Assert.AreEqual(0L,o.Registers[3].Word);
        k.ValidateInvariants();
    }
    /// <summary>Verifies actual word program loops and accesses high raw pages and stack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ActualWordProgramLoopsAndAccessesHighRawPagesAndStack(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(10*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        int high = Top - 20*W;
        var c = Load(k,[
            Encode(LoadImmediate,0,imm:3), Encode(LoadImmediate,1,imm:0),
            Encode(Add,1,1,0), Encode(AddImmediate,0,0,imm:-1), Encode(BranchPositive,a:0,imm:-3),
            Encode(LoadImmediate,2,imm:high), Encode(Store,1,2,imm:17), Encode(TernaryVmOpcode.Load,3,2,imm:17),
            Encode(AdjustStack,imm:-2), Encode(StoreStack,3,imm:1), Encode(LoadStack,4,imm:1),
            Encode(AdjustStack,imm:2), Encode(CheckWidth,4,imm:3), Encode(Halt)
        ]);
        Reserve(c,high);
        for (int i=0;i<20;i++) Step(k);
        var o = Observe(k,c);
        Assert.IsTrue(o.Halted);
        Assert.AreEqual(13L,o.Pc);
        Assert.AreEqual(20L,o.Steps);
        Assert.AreEqual(Top,o.Sp);
        Assert.AreEqual(6L,o.Registers[4].Word);
        Read(c,high+17,6);
        Step(k,M1ExecutionStatus.ContextStopped);
        Assert.AreEqual(M1ExecutionStatus.ContextStopped,k.Processor.TrySchedule(c));
        Assert.AreEqual(M1ExecutionStatus.InvalidSystemCall,k.Processor.TryRecover(c,M1Recovery.Retry));
        Assert.AreEqual(20L,Observe(k,c).Steps);
        k.ValidateInvariants();
    }
    /// <summary>Verifies decode budget trap and branch faults preserve state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void DecodeBudgetTrapAndBranchFaultsPreserveState(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k,[
            Encode(LoadImmediate,0,imm:1), Encode(BranchZero,a:0,imm:100),
            Encode(BranchNegative,a:0,imm:100), Encode(Branch,imm:100),
            Encode(Halt)[..26]+"+", new string('-',3)+new string('0',24),
            Encode(Trap,imm:1), Encode(Trap,imm:2), Encode(Trap,imm:10), Encode(Trap,imm:11),
            Encode(Trap,imm:12), Encode(Trap,imm:13), Encode(Trap,imm:99),
            Encode(LoadImmediate,8,imm:123)
        ],budget:14);
        for (int i=0;i<3;i++) Step(k);
        foreach (var expected in new[] { M1ExecutionStatus.InvalidProgramCounter,
            M1ExecutionStatus.InvalidEncoding,M1ExecutionStatus.InvalidOpcode,M1ExecutionStatus.ExplicitTrap,
            M1ExecutionStatus.TirInstructionLimit,M1ExecutionStatus.InvalidAllocationSize,M1ExecutionStatus.MemoryLimitExceeded,
            M1ExecutionStatus.IndexOutOfBounds,M1ExecutionStatus.BufferTypeMismatch,M1ExecutionStatus.InvalidEncoding })
        {
            var before = Observe(k,c);
            Step(k,expected);
            var after = Observe(k,c);
            Assert.AreEqual(new M1Fault(expected,before.Pc,before.Pc+1),after.Fault);
            Assert.AreEqual(before.Steps+1,after.Steps);
            CollectionAssert.AreEqual(before.Registers.ToArray(),after.Registers.ToArray());
            Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        }
        Step(k);
        Step(k,M1ExecutionStatus.VmInstructionLimit);
        Assert.AreEqual(14L,Observe(k,c).Steps);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryExtendBudget(c,1));
        // Budget trap at end has no executable retry or continuation.
        Assert.AreEqual(M1ExecutionStatus.InvalidProgramCounter,k.Processor.TryRecover(c,M1Recovery.Retry));
        var other = Load(k,[Encode(LoadImmediate,0,imm:0)],pid:2);
        Step(k); Step(k,M1ExecutionStatus.InvalidProgramCounter);
        Assert.AreEqual(2L,Observe(k,other).Steps);
        k.ValidateInvariants();
    }
    /// <summary>Verifies guest scalar operations cannot turn owners into raw data or overwrite owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void GuestScalarOperationsCannotTurnOwnersIntoRawDataOrOverwriteOwners(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k,[Encode(Move,1,0),Encode(Move,0,0),Encode(Negate,2,0),Encode(LoadImmediate,0,imm:0),
            Encode(LoadImmediate,1,imm:0),Encode(AdjustStack,imm:-1),Encode(LoadStack,3,imm:0),
            Encode(StoreStack,2,imm:0),Encode(AdjustStack,imm:1),Encode(Halt)]);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInstall(new(25,W,1,1),out var owner));
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryMoveOwnerIn(0,ref owner));
        long original = Observe(k,c).Registers[0].Word;
        Step(k); Step(k);
        Assert.AreEqual(new M1RegisterObservation(original,true,false),Observe(k,c).Registers[1]);
        foreach (var denial in new[] {M1ExecutionStatus.AccessDenied,M1ExecutionStatus.OwnershipViolation})
        {
            Step(k,denial);
            Assert.AreEqual(new M1RegisterObservation(original,true,true),Observe(k,c).Registers[0]);
            Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        }
        Step(k); Step(k);
        Assert.IsFalse(Observe(k,c).Registers[1].Tagged);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryTakeOwnerOut(0,out owner));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryMoveToStack(0,ref owner));
        foreach(var denial in new[] {M1ExecutionStatus.AccessDenied,M1ExecutionStatus.AccessDenied,M1ExecutionStatus.OwnershipViolation})
        {
            Step(k,denial);
            Assert.AreEqual(Top-1,Observe(k,c).Sp);
            Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        }
        Step(k);
        Assert.IsTrue(Observe(k,c).Halted);
        k.Exit(1,c);
        k.ValidateInvariants();
        Assert.AreEqual(0,k.CommittedPages);
    }
    /// <summary>Verifies copy words guest service denies last word then recovers and preserves all registers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void CopyWordsGuestServiceDeniesLastWordThenRecoversAndPreservesAllRegisters(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(10*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k,[Encode(LoadImmediate,0,imm:W),Encode(LoadImmediate,2,imm:4*W-1),
            Encode(LoadImmediate,3,imm:2),Encode(LoadImmediate,5,imm:4375),Encode(SystemCall,imm:13),
            Encode(LoadImmediate,2,imm:3*W-1),Encode(SystemCall,imm:13),Encode(Halt)]);
        Reserve(c,W,3);
        Reserve(c,4*W,1,M1DataRights.ReadOnly);
        Write(c,W,41); Write(c,W+1,-51); Write(c,4*W-1,7);
        for(int i=0;i<4;i++) Step(k);
        var before=Observe(k,c);
        Step(k,M1ExecutionStatus.AccessDenied);
        var after=Observe(k,c);
        Assert.AreEqual(new M1Fault(M1ExecutionStatus.AccessDenied,4,5),after.Fault);
        CollectionAssert.AreEqual(before.Registers.ToArray(),after.Registers.ToArray());
        Assert.AreEqual(0,k.Processor.KernelDepth);
        Read(c,4*W-1,7); Read(c,4*W,0);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        Step(k);
        before=Observe(k,c);
        Step(k);
        after=Observe(k,c);
        CollectionAssert.AreEqual(before.Registers.ToArray(),after.Registers.ToArray());
        Assert.AreEqual(before.Steps+1,after.Steps);
        Assert.AreEqual(before.Mode,after.Mode);
        Assert.AreEqual(0,k.Processor.KernelDepth);
        Read(c,3*W-1,41); Read(c,3*W,-51);
        Step(k);
        k.ValidateInvariants();
    }
    /// <summary>Verifies service binding rejects unknown selectors zero count and invalid continuation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ServiceBindingRejectsUnknownSelectorsZeroCountAndInvalidContinuation(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k,[Encode(LoadImmediate,5,imm:2203),Encode(SystemCall,imm:13),
            Encode(LoadImmediate,5,imm:4397),Encode(SystemCall,imm:13),
            Encode(LoadImmediate,5,imm:4375),Encode(SystemCall,imm:13),
            Encode(LoadImmediate,0,imm:W),Encode(LoadImmediate,2,imm:2*W),Encode(LoadImmediate,3,imm:1),
            Encode(SystemCall,imm:13)],mode:M1ProcessorMode.Supervisor);
        Reserve(c,W,2); Write(c,W,13); Write(c,2*W,21);
        foreach (var status in new[] {M1ExecutionStatus.PrivilegeViolation,M1ExecutionStatus.InvalidSystemCall,M1ExecutionStatus.InvalidSystemCall})
        {
            Step(k); Step(k,status);
            Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        }
        Step(k); Step(k); Step(k);
        Step(k,M1ExecutionStatus.InvalidProgramCounter);
        Read(c,2*W,21);
        Assert.AreEqual(0,k.Processor.KernelDepth);
        Assert.AreEqual(M1ProcessorMode.Supervisor,k.Processor.Mode);
        k.ValidateInvariants();
    }
    /// <summary>Verifies copy words overlap uses saved private root and rejects foreign mapping behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void CopyWordsOverlapUsesSavedPrivateRootAndRejectsForeignMapping(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(10*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        string[] code = [Encode(LoadImmediate,0,imm:W),Encode(LoadImmediate,2,imm:W+1),
            Encode(LoadImmediate,3,imm:3),Encode(LoadImmediate,5,imm:4375),Encode(SystemCall,imm:13),
            Encode(LoadImmediate,2,imm:2*W),Encode(SystemCall,imm:13),Encode(Halt)];
        var a = Load(k,code);
        Reserve(a,W);
        Write(a,W,11); Write(a,W+1,22); Write(a,W+2,33);
        var b = Load(k,code,pid:2);
        Reserve(b,W,2);
        Write(b,W,99); Write(b,2*W,88);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TrySchedule(a));
        for (int i=0;i<5;i++) Step(k);
        Read(a,W,11); Read(a,W+1,11); Read(a,W+2,22); Read(a,W+3,33);
        Read(b,W,99); Read(b,2*W,88);
        Step(k); Step(k,M1ExecutionStatus.UnmappedAddress);
        Read(b,2*W,88);
        Assert.AreEqual(0,k.Processor.KernelDepth);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(a,M1Recovery.Continue));
        Step(k);
        k.ValidateInvariants();
    }
    /// <summary>Verifies guest copy frame rental failure rolls back and retries exact instruction behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void GuestCopyFrameRentalFailureRollsBackAndRetriesExactInstruction(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(8*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k,[Encode(LoadImmediate,0,imm:W),Encode(LoadImmediate,2,imm:4*W),
            Encode(LoadImmediate,3,imm:3*W),Encode(LoadImmediate,5,imm:4375),Encode(SystemCall,imm:13),Encode(Halt)]);
        Reserve(c,W,6);
        Write(c,W,11); Write(c,2*W,22); Write(c,3*W,33); Write(c,4*W,99);
        for(int i=0;i<4;i++) Step(k);
        var before=Observe(k,c);
        int resident=k.ResidentPages;
        k.Frames.FailAfter(1);
        Step(k,M1ExecutionStatus.MemoryLimitExceeded);
        Assert.AreEqual(resident,k.ResidentPages);
        Read(c,4*W,99); Read(c,5*W,0); Read(c,6*W,0);
        CollectionAssert.AreEqual(before.Registers.ToArray(),Observe(k,c).Registers.ToArray());
        Assert.AreEqual(0,k.Processor.KernelDepth);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Retry));
        Step(k);
        Read(c,4*W,11); Read(c,5*W,22); Read(c,6*W,33);
        Assert.AreEqual(resident+2,k.ResidentPages);
        Step(k);
        k.ValidateInvariants();
    }
    /// <summary>Verifies invalid sys encoding and reserved float function reject without legacy fallback behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void InvalidSysEncodingAndReservedFloatFunctionRejectWithoutLegacyFallback(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k,[Encode(SystemCall,imm:13)[..26]+"+", Encode(SystemCall,imm:1),
            new string('+',3)+new string('0',24), Encode(LoadImmediate,5,imm:4375),
            Encode(LoadImmediate,3,imm:-1),Encode(SystemCall,imm:13),Encode(Halt)]);
        foreach(var denial in new[] {M1ExecutionStatus.InvalidEncoding,M1ExecutionStatus.InvalidSystemCall,M1ExecutionStatus.InvalidOpcode})
        {
            Step(k,denial);
            Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        }
        Step(k); Step(k); Step(k,M1ExecutionStatus.InvalidSystemCall);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        Step(k);
        Assert.AreEqual(0,k.Processor.KernelDepth);
        k.ValidateInvariants();
    }
    /// <summary>Verifies independent encoded integer replay matches every attempt and recovery behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void IndependentEncodedIntegerReplayMatchesEveryAttemptAndRecovery(bool modeled, bool profile)
    {
        var rows = File.ReadLines(Path.Combine(AppContext.BaseDirectory,"m1g-b1-vectors.tsv"))
            .Select(l=>l.Split('\t')).GroupBy(r=>r[0]).ToArray();
        Assert.HasCount(8,rows);
        foreach (var group in rows)
        {
            var cases = group.ToArray();
            var k = new M1MemoryKernel(ExpandedMemoryGeometry.InstalledWords, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
            var c = Load(k,cases.Select(r=>r[2]).ToArray(),budget:cases.Length);
            for(int i=0;i<cases.Length;i++)
            {
                var row=cases[i];
                var expected=Enum.Parse<M1ExecutionStatus>(row[3]);
                Step(k,expected);
                var o=Observe(k,c);
                string message=$"epoch={group.Key} row={i}";
                Assert.AreEqual(i+1L,o.Steps,message);
                Assert.AreEqual(i==cases.Length-1 || expected!=M1ExecutionStatus.Success ? i : i+1L,o.Pc,message);
                CollectionAssert.AreEqual(row[4].Split(',').Select(x=>long.Parse(x,CultureInfo.InvariantCulture)).ToArray(),
                    o.Registers.Select(r=>r.Word).ToArray(),message);
                Assert.IsTrue(o.Registers.All(r=>!r.Tagged&&!r.Owned),message);
                Assert.AreEqual(i==cases.Length-1,o.Halted,message);
                if (expected!=M1ExecutionStatus.Success)
                {
                    Assert.AreEqual(new M1Fault(expected,i,i+1),o.Fault,message);
                    Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
                }
                else Assert.IsNull(o.Fault,message);
            }
            k.ValidateInvariants();
            k.Exit(1,c);
            Assert.AreEqual(0,k.CommittedPages);
        }
    }
}
