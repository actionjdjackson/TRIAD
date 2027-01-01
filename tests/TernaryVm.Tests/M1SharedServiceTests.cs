using Triad.Architecture;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1ExecutionStatus;
using static Triad.TernaryVm.TernaryVmOpcode;

namespace TernaryVm.Tests;
/// <summary>Contains m1 shared service behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1SharedServiceTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>Verifies e behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="imm">The imm the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string E(TernaryVmOpcode op,int d=0,int a=0,long imm=0) =>
        TernaryVmInstructionCodec.Encode(new(op,d,a,0,imm)).ToString();
    /// <summary>Verifies li behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Li(int d,long n) => E(LoadImmediate,d,imm:n);
    /// <summary>Gets or sets the sys value used by the surrounding test scenario.</summary>
        private static string Sys => E(SystemCall,imm:13);
    /// <summary>Gets or sets the create value used by the surrounding test scenario.</summary>
        private static string[] Create => [Li(0,1),Li(2,W),Li(5,4385),Sys];
    /// <summary>Gets or sets the grant value used by the surrounding test scenario.</summary>
        private static string[] Grant => [Li(2,1),Li(5,4386),Sys];
    /// <summary>Gets or sets the accept value used by the surrounding test scenario.</summary>
        private static string[] Accept => [Li(0,1),Li(2,3*W),Li(5,4387),Sys];
    /// <summary>Verifies ok behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
        private static void Ok(M1ExecutionStatus status) => Assert.AreEqual(Success,status);
    /// <summary>Verifies start behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="halt">The halt the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ContextMemory Start(M1MemoryKernel k,int pid,string[] program,
        bool halt=true,long budget=100)
    {
        if (halt) program = [..program,E(Halt)];
        string image = $"TRIADVM 5\nprofile M1\nentry 0\nwords {program.Length}\n" + string.Join('\n',program) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(pid,image,out var c));
        Assert.IsNotNull(c);
        Ok(k.Processor.TryRegister(c,M1ProcessorMode.User,1,budget));
        return c;
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ProcessorObservation Run(M1MemoryKernel k,M1ContextMemory c,int count,
        M1ExecutionStatus expected=Success)
    {
        Ok(k.Processor.TrySchedule(c));
        for (int i=1;i<count;i++) Ok(k.Processor.TryStep());
        var before = M1ProcessorTests.Observe(k.Processor,c);
        Assert.AreEqual(expected,k.Processor.TryStep());
        var after = M1ProcessorTests.Observe(k.Processor,c);
        if (expected != Success)
        {
            Assert.AreEqual(before.Pc,after.Pc);
            CollectionAssert.AreEqual(before.Registers.ToArray(),after.Registers.ToArray());
        }
        Assert.AreEqual(before.Steps+(expected==VmInstructionLimit ? 0 : 1),after.Steps);
        Assert.AreEqual(0,k.Processor.KernelDepth);
        k.ValidateInvariants();
        return after;
    }
    /// <summary>Verifies connect behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    
    private static void Connect(M1ContextMemory a,M1ContextMemory b)
    {
        Ok(a.TryConnectShared(b,out long send,out long receive));
        Assert.AreEqual((1L,1L),(send,receive));
    }
    /// <summary>Verifies reader chooses placement and acquires writer sequence after exit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ReaderChoosesPlacementAndAcquiresWriterSequenceAfterExit(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(3*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,11,[..Create,..Grant,Li(6,W),Li(7,42),E(Store,7,6),Li(5,4390),Sys,Sys]);
        var b = Start(k,22,[..Accept,Li(2,2),Li(5,4391),Sys,Sys,Sys,
            Li(6,3*W),E(Load,7,6),Li(5,4388),Sys]);
        Connect(a,b);
        Connect(a,b);
        var offer = Run(k,a,7);
        Assert.AreEqual(1L,offer.Registers[3].Word);
        Assert.IsTrue(offer.Registers[0].Tagged);
        Assert.AreEqual((1,0,3),(b.MappedPages,b.Handles.LiveCount,k.CommittedPages));
        var accepted = Run(k,b,4);
        Assert.IsTrue(accepted.Registers[0].Tagged);
        Assert.AreEqual(1L,accepted.Registers[3].Word);
        Assert.AreEqual((2,3),(b.MappedPages,k.CommittedPages));
        Assert.AreEqual(0L,Run(k,b,3).Registers[3].Word);
        Assert.AreEqual(1L,Run(k,a,5).Registers[2].Word);
        Assert.AreEqual(0L,Run(k,b,1).Registers[3].Word);
        Assert.AreEqual(2L,Run(k,a,1).Registers[2].Word);
        k.Exit(11,a);
        Assert.AreEqual(1L,Run(k,b,1).Registers[3].Word);
        Assert.AreEqual(42L,Run(k,b,2).Registers[7].Word);
        Assert.AreEqual(default(M1RegisterObservation),Run(k,b,2).Registers[0]);
        Assert.AreEqual((1,1,0),(k.CommittedPages,b.MappedPages,b.Handles.LiveCount));
    }
    /// <summary>Verifies failed acceptance preserves offer and revoke invalidates moved borrow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void FailedAcceptancePreservesOfferAndRevokeInvalidatesMovedBorrow(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(5*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant,Sys,E(Move,0,3),Li(5,4389),Sys,Li(0,1),Sys]);
        var b = Start(k,2,[..Accept,E(Move,7,0),E(Move,0,7)]);
        Connect(a,b);
        Ok(k.TrySetQuota(b,1));
        Run(k,a,7);
        Run(k,a,1,ObjectBusy);
        Ok(k.Processor.TryRecover(a,M1Recovery.Continue));
        var before = (a.Control?.Store.Usage.Writes, b.Control?.Store.Usage.Writes,
            k.Sequences?.Store.Usage.Writes);
        Run(k,b,4,MemoryLimitExceeded);
        Assert.AreEqual(before, (a.Control?.Store.Usage.Writes, b.Control?.Store.Usage.Writes,
            k.Sequences?.Store.Usage.Writes));
        Assert.AreEqual(0,b.Handles.LiveCount);
        Ok(k.TrySetQuota(b,2));
        Ok(k.Processor.TryRecover(b,M1Recovery.Retry));
        Run(k,b,2);
        Assert.AreEqual(default(M1RegisterObservation),Run(k,a,3).Registers[0]);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,b.TryRead(3*W,out _));
        Run(k,b,1,InvalidHandle);
        Run(k,a,2,InvalidHandle);
    }
    /// <summary>Verifies cancel and source release expire only pending offers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void CancelAndSourceReleaseExpireOnlyPendingOffers(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(5*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant,E(Move,6,0),E(Move,0,3),Li(5,4389),Sys,
            E(Move,0,6),..Grant,Li(5,4388),Sys]);
        var b = Start(k,2,Accept);
        Connect(a,b);
        Run(k,a,11);
        Run(k,b,4,InvalidHandle);
        Assert.AreEqual(2L,Run(k,a,4).Registers[3].Word);
        Run(k,a,2);
        Ok(k.Processor.TryRecover(b,M1Recovery.Retry));
        Run(k,b,1,InvalidHandle);
        Assert.AreEqual(2,k.CommittedPages);
    }
    /// <summary>Verifies source release keeps accepted mapping and revocation authority behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void SourceReleaseKeepsAcceptedMappingAndRevocationAuthority(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(5*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant,Li(5,4388),Sys,E(Move,0,3),Li(5,4389),Sys]);
        var b = Start(k,2,[..Accept,Li(5,4390),Sys,Li(6,3*W),E(Store,2,6)]);
        Connect(a,b);
        Run(k,a,7);
        Run(k,b,4);
        Run(k,a,2);
        Run(k,b,2,AccessDenied);
        Ok(k.Processor.TryRecover(b,M1Recovery.Continue));
        Run(k,b,2,AccessDenied);
        Assert.AreEqual(3,k.CommittedPages);
        Run(k,a,3);
        Assert.AreEqual(2,k.CommittedPages);
    }
    /// <summary>Verifies reused pid cannot accept old offer or inherit peer name behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ReusedPidCannotAcceptOldOfferOrInheritPeerName(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(5*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant,Sys]);
        var b = Start(k,2,Accept);
        Connect(a,b);
        Run(k,a,7);
        k.Exit(2,b);
        var c = Start(k,2,Accept);
        Run(k,c,4,AccessDenied);
        Ok(a.TryConnectShared(c,out long send,out long receive));
        Assert.AreEqual((2L,1L),(send,receive));
        Run(k,a,1,AccessDenied);
        Ok(k.Processor.TryRecover(c,M1Recovery.Retry));
        Run(k,c,1,InvalidHandle);
    }
    /// <summary>Verifies only issuer can revoke and one writer can serve two readers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void OnlyIssuerCanRevokeAndOneWriterCanServeTwoReaders(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(6*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant,Li(2,2),Sys,Li(0,1),Li(5,4389),Sys]);
        var b = Start(k,2,[..Accept,Li(0,1),Li(5,4389),Sys]);
        var c = Start(k,3,[..Accept,..Grant]);
        Connect(a,b);
        Ok(a.TryConnectShared(c,out long send,out long receive));
        Assert.AreEqual((2L,1L),(send,receive));
        Run(k,a,9);
        Run(k,b,7,InvalidHandle);
        Run(k,c,7,AccessDenied);
        Run(k,a,3);
        Assert.AreEqual((1,2,4),(b.MappedPages,c.MappedPages,k.CommittedPages));
    }
    /// <summary>Verifies shape continuation budget and forged frame cannot allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ShapeContinuationBudgetAndForgedFrameCannotAllocate(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(6*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        Run(k,Start(k,1,Create,false),4,InvalidProgramCounter);
        Run(k,Start(k,2,Create,budget:3),4,VmInstructionLimit);
        Run(k,Start(k,3,[Li(0,1),Li(2,1),Li(5,4385),Sys]),4,MemoryBounds);
        Run(k,Start(k,4,[Li(5,4391),Sys]),2,InvalidSystemCall);
        var c = Start(k,5,Create);
        Ok(k.Processor.TrySchedule(c));
        Assert.AreEqual(InvalidSystemCall,k.Processor.TryEnterService(new(M1HostService.CreateShared),out _));
        Assert.AreEqual(PrivilegeViolation,c.ApplyShared(new(),out _,out _));
        Assert.AreEqual(5,k.CommittedPages);
        k.ValidateInvariants();
    }
    /// <summary>Verifies sequence never wraps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SequenceNeverWraps()
    {
        long n = M1LocalHandle.MaximumWord-1;
        Ok(M1ContextMemory.AdvanceSequence(ref n));
        Assert.AreEqual(ArithmeticOverflow,M1ContextMemory.AdvanceSequence(ref n));
        Assert.AreEqual(M1LocalHandle.MaximumWord,n);
    }
    /// <summary>Verifies kernel can revoke after writer exit and receipt overwrite behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void KernelCanRevokeAfterWriterExitAndReceiptOverwrite(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(4*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant,..Grant]);
        var b = Start(k,2,[..Accept,Li(0,0),..Accept]);
        Connect(a,b);
        Run(k,a,7);
        Run(k,b,5);
        Run(k,a,3);
        k.Exit(1,a);
        Run(k,b,4,AccessDenied);
        var token = b.ActiveGrants.Single();
        Assert.AreEqual(M1MemoryStatus.Success,b.TryRevokeShared(token,null));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,b.TryRevokeShared(token,null));
        Assert.AreEqual((1,0),(k.CommittedPages,b.Handles.LiveCount));
        k.ValidateInvariants();
    }
    /// <summary>Verifies occupied output does not consume offer id or overwrite owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void OccupiedOutputDoesNotConsumeOfferIdOrOverwriteOwner(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(6*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant]);
        var b = Start(k,2,Accept);
        Connect(a,b);
        Run(k,a,6);
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryInstall(new(27,2*W,1,1),out var owner));
        Ok(k.Processor.TryMoveOwnerIn(3,ref owner));
        Run(k,a,1,OwnershipViolation);
        Ok(k.Processor.TryRecover(a,M1Recovery.Retry));
        Ok(k.Processor.TryTakeOwnerOut(3,out var returned));
        Assert.AreEqual(M1HandleStatus.Success,a.Handles.TryRelease(ref returned,out _));
        Assert.AreEqual(1L,Run(k,a,1).Registers[3].Word);
        Run(k,b,4);
    }
    /// <summary>Verifies recipient release retires only its own revocation id behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void RecipientReleaseRetiresOnlyItsOwnRevocationId(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(4*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var a = Start(k,1,[..Create,..Grant,..Grant,Li(0,1),Li(5,4389),Sys,Li(0,2),Sys]);
        var b = Start(k,2,[..Accept,Li(5,4388),Sys,..Accept]);
        Connect(a,b);
        Run(k,a,7);
        Run(k,b,6);
        Run(k,a,3);
        Run(k,b,4);
        Run(k,a,3,InvalidHandle);
        Assert.AreEqual(2,b.MappedPages);
        Ok(k.Processor.TryRecover(a,M1Recovery.Continue));
        Run(k,a,2);
        Assert.AreEqual(1,b.MappedPages);
    }
    /// <summary>Verifies modeled publication at maximum survives issuer exit and final unmap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ModeledPublicationAtMaximumSurvivesIssuerExitAndFinalUnmap()
    {
        var k = new M1MemoryKernel(4*W, M1PageMode.Modeled, true);
        var a = Start(k,1,[..Create,..Grant,Li(5,4390),Sys]);
        var b = Start(k,2,[..Accept,Li(2,1),Li(5,4391),Sys,Li(5,4388),Sys]);
        Connect(a,b);
        Run(k,a,7);
        Run(k,b,4);
        var sequences = k.Sequences!;
        int id = (int)a.Map!.Lookup(1)!.Value.BackingId;
        Assert.AreEqual(1L,sequences.Store.Usage.ActiveWords);
        sequences.Write(id,M1LocalHandle.MaximumWord);
        long? before = sequences.Store.Usage.Writes;
        Run(k,a,2,ArithmeticOverflow);
        Assert.AreEqual(before,sequences.Store.Usage.Writes);
        k.Exit(1,a);
        Assert.AreEqual(0L,a.Control!.Store.Usage.ActiveWords);
        Assert.AreEqual(M1LocalHandle.MaximumWord,sequences.Read(id));
        Assert.AreEqual(1L,Run(k,b,3).Registers[3].Word);
        Run(k,b,2);
        Assert.AreEqual(0L,sequences.Store.Usage.AllocatedBlockWords);
        k.Exit(2,b);
        Assert.AreEqual(0L,b.Control!.Store.Usage.ActiveWords);
    }
    /// <summary>Verifies last generation receipt is signed and can still be granted behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LastGenerationReceiptIsSignedAndCanStillBeGranted()
    {
        var k = new M1MemoryKernel(4*W, M1PageMode.Modeled);
        var a = Start(k,1,[..Create,..Grant]);
        var b = Start(k,2,Accept);
        Connect(a,b);
        Assert.IsTrue(a.HandleMap!.Store.TryWrite(0,[M1LocalHandle.MaximumGeneration-1]));
        var offered = Run(k,a,7);
        Assert.IsLessThan(0L,offered.Registers[0].Word);
        Assert.IsTrue(Run(k,b,4).Registers[0].Tagged);
        k.Exit(2,b);
        k.Exit(1,a);
        k.ValidateInvariants();
    }
}
