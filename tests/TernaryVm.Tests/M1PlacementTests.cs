using Triad.Architecture;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1ExecutionStatus;
using static Triad.TernaryVm.TernaryVmOpcode;

namespace TernaryVm.Tests;
/// <summary>Contains m1 placement behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1PlacementTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>Verifies e behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="imm">The imm the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string E(TernaryVmOpcode op, int d = 0, int a = 0, long imm = 0) =>
        TernaryVmInstructionCodec.Encode(new(op, d, a, 0, imm)).ToString();
    /// <summary>Verifies li behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Li(int d, long n) => E(LoadImmediate, d, imm: n);
    /// <summary>Gets or sets the sys value used by the surrounding test scenario.</summary>
        private static string Sys => E(SystemCall, imm: 13);
    /// <summary>Verifies place behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="rights">The rights the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string[] Place(int rights = 1, int pages = 2, int id = 1) =>
        [Li(0, id), Li(2, pages), Li(3, rights), Li(5, 4392), Sys];
    /// <summary>Gets or sets the collect value used by the surrounding test scenario.</summary>
        private static string[] Collect => [Li(5, 4393), Sys];
    /// <summary>Gets or sets the release value used by the surrounding test scenario.</summary>
        private static string[] Release => [Li(5, 4377), Sys];
    /// <summary>Verifies ok behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
        private static void Ok(M1ExecutionStatus status) => Assert.AreEqual(Success, status);
    /// <summary>Verifies kernel behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="variant">The variant the scenario value supplied by this test or contract helper.</param>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1MemoryKernel Kernel(int variant, int pages = 8) =>
        new(pages * W, variant == 0 ? M1PageMode.Host : M1PageMode.Modeled, variant == 2);
    /// <summary>Verifies start behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="supervisor">The supervisor the scenario value supplied by this test or contract helper.</param>
    /// <param name="halt">The halt the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ContextMemory Start(M1MemoryKernel k, int pid, string[] code,
        bool supervisor = false, bool halt = true)
    {
        if (halt) code = [.. code, E(Halt)];
        string image = $"TRIADVM 5\nprofile M1\nentry 0\nwords {code.Length}\n" + string.Join('\n', code) + "\n";
        Assert.AreEqual(M1MemoryStatus.Success, k.TryLoad(pid, image, out var c));
        Assert.IsNotNull(c);
        Ok(k.Processor.TryRegister(c, supervisor ? M1ProcessorMode.Supervisor : M1ProcessorMode.User, 1, 100));
        return c;
    }
    /// <summary>Verifies delegate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    
    private static void Delegate(M1MemoryKernel k, M1ContextMemory s, M1ContextMemory t)
    {
        Ok(k.TrySetCeiling(s, k.CapacityPages));
        Ok(k.TryDelegate(s, t));
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ProcessorObservation Run(M1MemoryKernel k, M1ContextMemory c, int count,
        M1ExecutionStatus expected = Success)
    {
        var p = k.Processor;
        Ok(p.TrySchedule(c));
        for (int i = 1; i < count; i++) Ok(p.TryStep());
        var before = M1ProcessorTests.Observe(p, c);
        int committed = k.CommittedPages;
        int frames = k.ResidentPages;
        Assert.AreEqual(expected, p.TryStep());
        var after = M1ProcessorTests.Observe(p, c);
        if (expected != Success)
        {
            CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
            Assert.AreEqual((before.Pc, before.Steps + 1, committed, frames),
                (after.Pc, after.Steps, k.CommittedPages, k.ResidentPages));
        }
        k.ValidateInvariants();
        return after;
    }
    /// <summary>Verifies immediate private placement survives withdrawal and issuer exit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="variant">The variant the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void ImmediatePrivatePlacementSurvivesWithdrawalAndIssuerExit(int variant)
    {
        var k = Kernel(variant);
        var s = Start(k, 1, [.. Place(), E(Move, 0, 4), .. Release], true);
        var t = Start(k, 2, [.. Collect, .. Release, .. Collect]);
        Delegate(k, s, t);
        Assert.AreEqual(M1MemoryStatus.Success, t.TryReserve(W, 1, M1DataRights.ReadWrite, false, out _));
        var o = Run(k, s, 5);
        Assert.AreEqual(new M1RegisterObservation(-1, false, false), o.Registers[4]);
        Assert.AreEqual((1, 4, 5, 2), (s.MappedPages, t.MappedPages, k.CommittedPages, k.ResidentPages));
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress, s.TryRead(2*W, out _));
        Assert.AreEqual(M1MemoryStatus.Success, t.TryWrite(2*W, 42));
        Assert.AreEqual(M1MemoryStatus.ObjectBusy, t.TryRelease(t.PendingPlacement()));
        Run(k, s, 3, InvalidHandle);
        Ok(k.TryWithdraw(s, t));
        k.Exit(1, s);
        var replacement = Start(k, 1, Place(), true);
        Run(k, replacement, 5, AccessDenied);
        var r = Run(k, t, 2).Registers;
        Assert.IsTrue(r[0].Owned && r[0].Tagged);
        Assert.AreEqual((2L*W, 2L, 1L), (r[2].Word, r[3].Word, r[4].Word));
        Assert.AreEqual(1L, t.Handles.TotalOwners);
        Assert.AreEqual(M1MemoryStatus.Success, t.TryRead(2*W, out long word));
        Assert.AreEqual(42L, word);
        Run(k, t, 2);
        Assert.AreEqual(0L, t.Handles.TotalOwners);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress, t.TryRead(2*W, out _));
        Run(k, t, 2, InvalidHandle);
    }
    /// <summary>Verifies quota global and busy denials preserve receipt and support explicit retry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="variant">The variant the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void QuotaGlobalAndBusyDenialsPreserveReceiptAndSupportExplicitRetry(int variant)
    {
        var k = Kernel(variant, 5);
        var s = Start(k, 1, [.. Place(0), Sys], true);
        var t = Start(k, 2, [.. Collect, .. Release]);
        var other = k.Create(3);
        Assert.AreEqual(M1MemoryStatus.Success, other.TryReserve(0, 2, M1DataRights.ReadWrite, false, out _));
        Delegate(k, s, t);
        Run(k, s, 5, MemoryLimitExceeded);
        k.Exit(3, other);
        Ok(k.TrySetQuota(t, 2));
        Ok(k.Processor.TryRecover(s, M1Recovery.Retry));
        Run(k, s, 1, MemoryLimitExceeded);
        Assert.AreEqual((0L, 0L, 1), (s.LastPlacement, t.Handles.TotalOwners, t.MappedPages));
        Ok(k.TrySetQuota(t, 3));
        Ok(k.Processor.TryRecover(s, M1Recovery.Retry));
        Assert.AreEqual(-1L, Run(k, s, 1).Registers[4].Word);
        Assert.AreEqual(M1MemoryStatus.AccessDenied, t.TryWrite(W, 9));
        Run(k, s, 1, ObjectBusy);
        Assert.AreEqual(1L, s.LastPlacement);
        Assert.AreEqual(0L, Run(k, t, 2).Registers[4].Word);
        Run(k, t, 2);
        Ok(k.Processor.TryRecover(s, M1Recovery.Retry));
        Assert.AreEqual(-2L, Run(k, s, 1).Registers[4].Word);
        k.Exit(2, t);
        if (t.Control is { } control) Assert.AreEqual(0L, control.Store.Usage.ActiveWords);
        var fresh = Start(k, 2, Collect);
        Run(k, fresh, 2, InvalidHandle);
        Assert.AreEqual(2, k.CommittedPages);
    }
    /// <summary>Verifies competing supervisors and stale delegation cannot replace pending owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="variant">The variant the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void CompetingSupervisorsAndStaleDelegationCannotReplacePendingOwner(int variant)
    {
        var k = Kernel(variant);
        var s = Start(k, 1, [.. Place(-1), Sys], true);
        var t = Start(k, 2, [.. Collect, .. Release, .. Collect]);
        var rival = Start(k, 3, Place(), true);
        Delegate(k, s, t);
        Delegate(k, rival, t);
        Run(k, s, 5);
        Ok(k.TryWithdraw(s, t));
        Delegate(k, s, t);
        Run(k, s, 1, AccessDenied);
        Run(k, rival, 5, ObjectBusy);
        Assert.AreEqual(M1MemoryStatus.AccessDenied, t.TryRead(W, out _));
        Assert.AreEqual(-1L, Run(k, t, 2).Registers[4].Word);
        Ok(k.Processor.TryRecover(rival, M1Recovery.Retry));
        Run(k, rival, 1);
        Assert.AreEqual(2L, t.Handles.TotalOwners);
        Run(k, t, 2);
        Assert.AreEqual(3L*W, Run(k, t, 2).Registers[2].Word);
    }
    /// <summary>Verifies occupied collection output leaves owner available behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="variant">The variant the scenario value supplied by this test or contract helper.</param>
    /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(1, 2)]
    [DataRow(2, 3)]
    [DataRow(2, 4)]
    public void OccupiedCollectionOutputLeavesOwnerAvailable(int variant, int register)
    {
        var k = Kernel(variant);
        var s = Start(k, 1, Place(), true);
        var t = Start(k, 2, Collect);
        Delegate(k, s, t);
        Run(k, s, 5);
        Ok(k.Processor.TrySchedule(t));
        Assert.AreEqual(M1HandleStatus.Success, t.Handles.TryInstall(new(25, 4*W, 1, 1), out var old));
        Ok(k.Processor.TryMoveOwnerIn(register, ref old));
        Run(k, t, 2, OwnershipViolation);
        Assert.IsNotNull(t.PendingPlacement());
        Ok(k.Processor.TryRecover(t, M1Recovery.Retry));
        Ok(k.Processor.TryTakeOwnerOut(register, out old));
        Assert.AreEqual(M1HandleStatus.Success, t.Handles.TryRelease(ref old, out _));
        Assert.IsTrue(Run(k, t, 1).Registers[0].Owned);
    }
    /// <summary>Verifies bad requests continuation and receipt exhaustion do not publish behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BadRequestsContinuationAndReceiptExhaustionDoNotPublish()
    {
        var k = Kernel(2);
        var t = Start(k, 1, Place());
        Run(k, t, 5, AccessDenied);
        var s = Start(k, 2, [.. Place(2), .. Place(1, 0), .. Place(1, 1, 0), .. Place()], true);
        Delegate(k, s, t);
        for (int i = 0; i < 3; i++)
        {
            Run(k, s, 5, InvalidSystemCall);
            Ok(k.Processor.TryRecover(s, M1Recovery.Continue));
        }
        s.Control!.Write(M1ControlMap.Placement, [M1LocalHandle.MaximumWord]);
        Run(k, s, 5, HandleLimitExceeded);
        var last = Start(k, 3, Place(), true, false);
        Delegate(k, last, t);
        Run(k, last, 5, InvalidProgramCounter);
        Assert.AreEqual(1, t.MappedPages);
        Assert.IsNull(t.PendingPlacement());
    }
    /// <summary>Verifies occupied issuer output blocks publication and target pid reuse revokes delegation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="variant">The variant the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void OccupiedIssuerOutputBlocksPublicationAndTargetPidReuseRevokesDelegation(int variant)
    {
        var k = Kernel(variant);
        var s = Start(k, 1, [.. Place(), Sys], true);
        var t = Start(k, 2, Collect);
        Delegate(k, s, t);
        Ok(k.Processor.TrySchedule(s));
        Assert.AreEqual(M1HandleStatus.Success, s.Handles.TryInstall(new(25, W, 1, 1), out var old));
        Ok(k.Processor.TryMoveOwnerIn(4, ref old));
        Run(k, s, 5, OwnershipViolation);
        Assert.IsNull(t.PendingPlacement());
        Assert.AreEqual(0L, s.LastPlacement);
        Ok(k.Processor.TryRecover(s, M1Recovery.Retry));
        Ok(k.Processor.TryTakeOwnerOut(4, out old));
        Assert.AreEqual(M1HandleStatus.Success, s.Handles.TryRelease(ref old, out _));
        Run(k, s, 1);
        k.Exit(2, t);
        var fresh = Start(k, 2, Collect);
        Delegate(k, s, fresh);
        Run(k, s, 1, AccessDenied);
        Assert.AreEqual(1L, s.LastPlacement);
        Run(k, fresh, 2, InvalidHandle);
    }
    /// <summary>Verifies mismatched protected placement cannot be collected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MismatchedProtectedPlacementCannotBeCollected()
    {
        var k = Kernel(2);
        var s = Start(k, 1, Place(), true);
        var t = Start(k, 2, Collect);
        Delegate(k, s, t);
        Run(k, s, 5);
        var map = t.Control!;
        long at = M1ControlMap.Placement + 1;
        map.Expect(at, [new M1LocalHandle(1, 1).Pack(), W, 2, 1]);
        map.Write(at + 2, [3]);
        Assert.ThrowsExactly<InvalidOperationException>(() => t.PendingPlacement());
        map.Write(at + 2, [2]);
        Run(k, t, 2);
        map.Expect(at, [0, 0, 0, 0]);
        k.Exit(2, t);
        k.Exit(1, s);
        Assert.AreEqual(0L, map.Store.Usage.AllocatedBlockWords);
        Assert.AreEqual(0L, s.Control!.Store.Usage.AllocatedBlockWords);
    }
}
