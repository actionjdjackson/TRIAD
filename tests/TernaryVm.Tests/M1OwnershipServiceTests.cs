using System.Globalization;
using Triad.Architecture;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.TernaryVmOpcode;

namespace TernaryVm.Tests;
/// <summary>Contains m1 ownership service behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1OwnershipServiceTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>Verifies enc behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="imm">The imm the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Enc(TernaryVmOpcode op, int d = 0, int a = 0, long imm = 0) =>
        TernaryVmInstructionCodec.Encode(new(op, d, a, 0, imm)).ToString();
    /// <summary>Verifies li behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="imm">The imm the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Li(int d, long imm) => Enc(LoadImmediate, d, imm: imm);
    /// <summary>Gets or sets the sys value used by the surrounding test scenario.</summary>
        private static string Sys => Enc(SystemCall, imm: 13);
    /// <summary>Verifies load image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ContextMemory LoadImage(M1MemoryKernel k, string[] code, int pid = 1)
    {
        var image = $"TRIADVM 5\nprofile M1\nentry 0\nwords {code.Length}\n" + string.Join('\n', code) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success, k.TryLoad(pid, image, out var memory));
        Assert.IsNotNull(memory);
        Assert.AreEqual(M1ExecutionStatus.Success, k.Processor.TryRegister(memory, M1ProcessorMode.User, 1, 10000));
        Assert.AreEqual(M1ExecutionStatus.Success, k.Processor.TrySchedule(memory));
        return memory;
    }
    /// <summary>Verifies observe behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ProcessorObservation Observe(M1MemoryKernel k, M1ContextMemory c) =>
        M1ProcessorTests.Observe(k.Processor, c);
    /// <summary>Verifies step behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Step(M1MemoryKernel k, M1ExecutionStatus expected = M1ExecutionStatus.Success) =>
        Assert.AreEqual(expected, k.Processor.TryStep());
    /// <summary>Verifies advance behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    
    private static void Advance(M1MemoryKernel k, int n)
    {
        for (int i = 0; i < n; i++) Step(k);
    }
    /// <summary>Verifies recover behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="recovery">The recovery the scenario value supplied by this test or contract helper.</param>
    
    private static void Recover(M1MemoryKernel k, M1ContextMemory c, M1Recovery recovery = M1Recovery.Continue) =>
        Assert.AreEqual(M1ExecutionStatus.Success, k.Processor.TryRecover(c, recovery));
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Number(string value) => long.Parse(value, CultureInfo.InvariantCulture);
    /// <summary>Verifies independent encoded ownership service replay behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void IndependentEncodedOwnershipServiceReplay(bool modeled, bool profile)
    {
        var groups = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "m1g-b2b-vectors.tsv"))
            .Select(line => line.Split('\t')).GroupBy(row => row[0]);
        int attempts = 0;
        foreach (var group in groups)
        {
            var rows = group.ToArray();
            var code = rows.Select(row => row[1] switch
            {
                "LI" => Li((int)Number(row[2]), Number(row[3])),
                "MOV" => Enc(Move, (int)Number(row[2]), (int)Number(row[3])),
                "SYS" => Sys,
                "HALT" => Enc(Halt),
                _ => throw new InvalidDataException(row[1])
            }).ToArray();
            var k = new M1MemoryKernel(8 * W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
            var c = LoadImage(k, code);
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                string label = $"scenario {group.Key}, pc {i}, {row[1]} {row[2]} {row[3]}";
                var before = Observe(k, c);
                var expected = Enum.Parse<M1ExecutionStatus>(row[4]);
                Assert.AreEqual(expected, k.Processor.TryStep(), label);
                var o = Observe(k, c);
                Assert.AreEqual((long)i + 1, o.Steps, label);
                Assert.AreEqual(expected == M1ExecutionStatus.Success && row[1] != "HALT" ? i + 1L : i, o.Pc, label);
                Assert.AreEqual(M1ProcessorMode.User, o.Mode, label);
                Assert.AreEqual(0, k.Processor.KernelDepth, label);
                Assert.AreEqual(row[1] == "HALT", o.Halted, label);
                string actual = string.Join(",", o.Registers.Select(r => $"{r.Word}:{(r.Tagged ? 1 : 0)}:{(r.Owned ? 1 : 0)}"));
                Assert.AreEqual(row[5], actual, label);
                Assert.AreEqual(Number(row[6]), (long)k.CommittedPages, label);
                Assert.AreEqual(Number(row[7]), (long)k.ResidentPages, label);
                Assert.AreEqual(Number(row[8]), (long)c.Handles.LiveCount, label);
                Assert.AreEqual(Number(row[9]), c.Handles.TotalOwners, label);
                Assert.AreEqual(Number(row[10]), (long)c.Handles.BackingCount, label);
                Assert.AreEqual(Number(row[11]), (long)c.Handles.NonzeroWords, label);
                if (expected != M1ExecutionStatus.Success)
                {
                    Assert.AreEqual(new M1Fault(expected, i, i + 1), o.Fault, label);
                    CollectionAssert.AreEqual(before.Registers.ToArray(), o.Registers.ToArray(), label);
                    Recover(k, c);
                }
                else Assert.IsNull(o.Fault, label);
                k.ValidateInvariants();
                attempts++;
            }
            k.Exit(1, c);
            Assert.AreEqual(0, k.CommittedPages);
            Assert.AreEqual(0, k.ResidentPages);
            k.ValidateInvariants();
        }
        Assert.AreEqual(3440, attempts);
    }
    /// <summary>Verifies raw receipt first fit rights and complete reclamation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawReceiptFirstFitRightsAndCompleteReclamation()
    {
        var k = new M1MemoryKernel(8 * W);
        var c = LoadImage(k, [
            Li(0,2), Li(2,0), Li(5,4376), Sys,
            Enc(TernaryVmOpcode.Load,1,2), Li(1,9), Enc(Store,1,2),
            Enc(Move,6,0), Li(5,4377), Sys, Enc(Move,7,6), Enc(Halt)
        ]);
        Assert.AreEqual(M1MemoryStatus.Success, c.TryReserve(W,1,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1HandleStatus.Success, c.Handles.TryInstall(new(27,3*W,1,1),out _));
        Advance(k,4);
        var state = Observe(k,c);
        Assert.AreEqual(4L*W,state.Registers[2].Word);
        Assert.IsTrue(state.Registers[0].Owned);
        Assert.AreEqual(5,k.CommittedPages);
        Assert.AreEqual(1,k.ResidentPages);
        Advance(k,2);
        Step(k,M1ExecutionStatus.AccessDenied);
        Assert.AreEqual(1,k.ResidentPages);
        Recover(k,c);
        Advance(k,3);
        Assert.AreEqual(default, Observe(k,c).Registers[0]);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryRead(4*W,out _));
        Assert.AreEqual(3,k.CommittedPages);
        Step(k,M1ExecutionStatus.InvalidHandle);
        Recover(k,c);
        Step(k);
        k.ValidateInvariants();
        k.Exit(1,c);
        Assert.AreEqual(0,k.CommittedPages);
        Assert.AreEqual(0,k.ResidentPages);
    }
    /// <summary>Verifies object store failure is precise and retry reclaims both pages behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ObjectStoreFailureIsPreciseAndRetryReclaimsBothPages()
    {
        var k = new M1MemoryKernel(3 * W);
        var c = LoadImage(k, [
            Li(0,27),Li(2,W+1),Li(3,W),Li(5,4378),Sys,
            Li(3,W),Li(5,4382),Sys,Li(2,77),Li(5,4383),Sys,
            Li(5,4382),Sys,Li(5,4380),Sys,Enc(Halt)
        ]);
        Advance(k,8);
        Assert.AreEqual(0L,Observe(k,c).Registers[2].Word);
        Assert.AreEqual(3,k.CommittedPages);
        Assert.AreEqual(1,k.ResidentPages);
        Advance(k,2);
        var before=Observe(k,c);
        k.Frames.FailAfter(0);
        Step(k,M1ExecutionStatus.MemoryLimitExceeded);
        var after=Observe(k,c);
        CollectionAssert.AreEqual(before.Registers.ToArray(),after.Registers.ToArray());
        Assert.AreEqual(before.Pc,after.Pc);
        Assert.AreEqual(before.Steps+1,after.Steps);
        Assert.AreEqual(1,k.ResidentPages);
        Assert.AreEqual(0,c.Handles.NonzeroWords);
        Recover(k,c,M1Recovery.Retry);
        Step(k);
        Assert.AreEqual(2,k.ResidentPages);
        Advance(k,2);
        Assert.AreEqual(77L,Observe(k,c).Registers[2].Word);
        Advance(k,3);
        Assert.AreEqual(1,k.CommittedPages);
        Assert.AreEqual(1,k.ResidentPages);
        Assert.AreEqual(0,c.Handles.LiveCount);
        k.ValidateInvariants();
    }
    /// <summary>Verifies allocating service at end cannot publish and harness cannot select it behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllocatingServiceAtEndCannotPublishAndHarnessCannotSelectIt()
    {
        var k = new M1MemoryKernel(3*W);
        var c = LoadImage(k,[Li(0,1),Li(2,1),Li(5,4376),Sys]);
        Advance(k,3);
        Step(k,M1ExecutionStatus.InvalidProgramCounter);
        Assert.AreEqual(1,k.CommittedPages);
        Assert.AreEqual(0,c.Handles.LiveCount);
        Assert.AreEqual(0,k.Processor.KernelDepth);
        var other = LoadImage(k,[Li(0,0),Enc(Halt)],pid:2);
        Assert.AreEqual(M1ExecutionStatus.InvalidSystemCall,
            k.Processor.TryEnterService(new(M1HostService.RequestPages,1,1),out var ticket));
        Assert.IsNull(ticket);
        Assert.AreEqual(0,other.Handles.LiveCount);
        Assert.AreEqual(2,k.CommittedPages);
        k.ValidateInvariants();
    }
    /// <summary>Verifies equal receipts in private roots and pid reuse do not convey authority behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EqualReceiptsInPrivateRootsAndPidReuseDoNotConveyAuthority()
    {
        var k = new M1MemoryKernel(6*W);
        string[] code=[Li(0,1),Li(2,1),Li(5,4376),Sys,Enc(Halt)];
        var a=LoadImage(k,code);
        Advance(k,4);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryBorrowRegister(0,out var old));
        var b=LoadImage(k,code,pid:2);
        Advance(k,4);
        Assert.AreEqual(old.Word,Observe(k,b).Registers[0].Word);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,b.Handles.TryBorrow(old,out _));
        Assert.AreEqual(M1MemoryStatus.Success,a.TryWrite(W,11));
        Assert.AreEqual(M1MemoryStatus.Success,b.TryWrite(W,22));
        k.Exit(1,a);
        Assert.AreEqual(M1MemoryStatus.Success,b.TryRead(W,out var value));
        Assert.AreEqual(22L,value);
        var reused=LoadImage(k,code);
        Advance(k,4);
        Assert.AreEqual(old.Word,Observe(k,reused).Registers[0].Word);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,reused.Handles.TryBorrow(old,out _));
        Assert.AreEqual(M1MemoryStatus.Success,reused.TryRead(W,out value));
        Assert.AreEqual(0L,value);
        k.ValidateInvariants();
        k.Exit(1,reused);
        k.Exit(2,b);
        Assert.AreEqual(0,k.CommittedPages);
    }
    /// <summary>Verifies materialized raw extent reuses lowest address but advances generation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MaterializedRawExtentReusesLowestAddressButAdvancesGeneration()
    {
        var k = new M1MemoryKernel(2*W);
        var c = LoadImage(k,[
            Li(0,1),Li(2,1),Li(5,4376),Sys,
            Li(1,89),Enc(Store,1,2),Enc(TernaryVmOpcode.Load,7,2),
            Li(5,4377),Sys,
            Li(0,1),Li(2,1),Li(5,4376),Sys,Enc(TernaryVmOpcode.Load,8,2),
            Li(5,4377),Sys,Enc(Halt)
        ]);
        Advance(k,4);
        var first=Observe(k,c);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryTakeOwnerOut(0,out var receipt));
        var copied=receipt;
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryMoveOwnerIn(0,ref receipt));
        Assert.AreEqual(default,receipt);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryBorrow(copied,out _));
        Advance(k,3);
        Assert.AreEqual(89L,Observe(k,c).Registers[7].Word);
        Assert.AreEqual(2,k.ResidentPages);
        Advance(k,2);
        Assert.AreEqual(1,k.ResidentPages);
        Advance(k,5);
        var second=Observe(k,c);
        Assert.AreEqual(first.Registers[2].Word,second.Registers[2].Word);
        Assert.AreEqual(new M1LocalHandle(1,2).Pack(),second.Registers[0].Word);
        Assert.AreEqual(0L,second.Registers[8].Word);
        Assert.AreEqual(1,k.ResidentPages);
        Advance(k,3);
        Assert.AreEqual(1,k.CommittedPages);
        k.ValidateInvariants();
    }
    /// <summary>Verifies final guest release invalidates borrow but kernel pin keeps payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FinalGuestReleaseInvalidatesBorrowButKernelPinKeepsPayload()
    {
        var k = new M1MemoryKernel(2*W);
        var c = LoadImage(k,[
            Li(0,27),Li(2,1),Li(3,W),Li(5,4378),Sys,
            Li(3,0),Li(2,91),Li(5,4383),Sys,Enc(Move,6,0),
            Li(5,4380),Sys,Enc(Move,0,6),Enc(Halt)
        ]);
        Advance(k,10);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryBorrowRegister(0,out var borrowed));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryPin(borrowed,out var pin));
        Advance(k,2);
        Assert.AreEqual(0,c.Handles.LiveCount);
        Assert.AreEqual(1,c.Handles.BackingCount);
        Assert.AreEqual(2,k.CommittedPages);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryBorrow(borrowed,out _));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryReadPin(pin,0,out var word));
        Assert.AreEqual(91L,word);
        Step(k,M1ExecutionStatus.InvalidHandle);
        Recover(k,c);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryUnpin(pin));
        Assert.AreEqual(1,k.CommittedPages);
        Assert.AreEqual(1,k.ResidentPages);
        Step(k);
        k.ValidateInvariants();
    }
}
