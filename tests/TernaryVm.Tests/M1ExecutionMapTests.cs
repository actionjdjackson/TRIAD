using Triad.Architecture;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1ExecutionStatus;

namespace TernaryVm.Tests;
/// <summary>Contains m1 execution map behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ExecutionMapTests
{
    /// <summary>Verifies kernel behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static M1MemoryKernel Kernel(bool profile = true) =>
        new(8 * ExpandedMemoryGeometry.PageWords, M1PageMode.Modeled, profile);
    /// <summary>Verifies wide budget fault retry and shutdown behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WideBudgetFaultRetryAndShutdown(bool profile)
    {
        var k = Kernel(profile);
        var p = k.Processor;
        var c = M1ProcessorTests.Register(k, 1, M1ProcessorMode.Supervisor, int.MaxValue, 0);
        var map = c.Execution!;
        Assert.AreEqual(Success, p.TrySchedule(c));
        Assert.AreEqual(VmInstructionLimit, p.TryAdvance());
        Assert.AreEqual(new M1Fault(VmInstructionLimit, 0, null), map.ReadFault());
        Assert.AreEqual(Success, p.TryExtendBudget(c, long.MaxValue));
        Assert.AreEqual(InvalidSystemCall, p.TryExtendBudget(c, 1));
        Assert.AreEqual(Success, p.TryRecover(c, M1Recovery.Retry));
        Assert.IsNull(map.ReadFault());
        map.SetCounter(M1ExecutionMap.Steps, long.MaxValue - 1);
        Assert.AreEqual(Success, p.TryEnterService(new(M1HostService.Copy, long.MinValue,
            long.MaxValue, long.MaxValue), out var ticket));
        k.ValidateInvariants();
        Assert.AreEqual(AccessDenied, p.TryDenyService(ticket));
        Assert.AreEqual(Success, p.TryRecover(c, M1Recovery.Continue));
        Assert.AreEqual(VmInstructionLimit, p.TryAdvance());
        var observed = M1ProcessorTests.Observe(p, c);
        Assert.AreEqual(long.MaxValue, observed.Steps);
        Assert.AreEqual(long.MaxValue, observed.Budget);
        Assert.AreEqual(1L, observed.Pc);
        Assert.AreEqual(profile, map.Store.Usage.Reads.HasValue);
        Assert.AreEqual(profile, map.Store.Usage.Writes.HasValue);
        k.Exit(1, c);
        Assert.AreEqual(0L, map.Store.Usage.ActiveWords);
        Assert.AreEqual(0L, map.Store.Usage.AllocatedBlockWords);
    }
    /// <summary>Verifies damaged snapshot prevents output and clears frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DamagedSnapshotPreventsOutputAndClearsFrame()
    {
        var k = Kernel();
        var p = k.Processor;
        var c = M1ProcessorTests.Register(k, 1, M1ProcessorMode.User, 7, 10);
        var map = c.Execution!;
        Assert.AreEqual(Success, p.TrySchedule(c));
        Assert.AreEqual(Success, p.TryNumericWrite(0, -17));
        long before = map.Store.Usage.ActiveWords;
        Assert.AreEqual(Success, p.TryEnterService(new(M1HostService.Probe), out var ticket));
        Assert.AreEqual(before + M1ExecutionMap.FrameSize, map.Store.Usage.ActiveWords);
        map.Write(M1ExecutionMap.Frame + 4, [12]);
        Assert.AreEqual(PrivilegeViolation, p.TryCompleteService(ticket, [new(0, 81)]));
        Assert.AreEqual(before + 3, map.Store.Usage.ActiveWords);
        Assert.AreEqual(-17L, M1ProcessorTests.Observe(p, c).Registers[0].Word);
        Assert.AreEqual(Success, p.TryRecover(c, M1Recovery.Continue));
        Assert.AreEqual(2L, M1ProcessorTests.Observe(p, c).Pc);
        Assert.AreEqual(Success, p.TryEnterService(new(M1HostService.Probe), out _));
        k.Exit(1, c);
        Assert.AreEqual(0L, map.Store.Usage.ActiveWords);
        Assert.AreEqual(0, p.KernelDepth);
    }
    /// <summary>Verifies register and stack kinds require authentic witnesses behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RegisterAndStackKindsRequireAuthenticWitnesses()
    {
        var k = Kernel();
        var c = M1ProcessorTests.Register(k, 1, M1ProcessorMode.User, 1, 10);
        var map = c.Execution!;
        map.Write(M1ExecutionMap.Registers, [-19, 0]);
        Assert.AreEqual(-19L, M1ProcessorTests.Observe(k.Processor, c).Registers[0].Word);
        map.Write(M1ExecutionMap.Registers + 1, [2]);
        Assert.ThrowsExactly<InvalidOperationException>(() => k.Processor.TryObserve(c, out _));
        map.Clear(M1ExecutionMap.Registers, 2);
        Assert.AreEqual(M1MemoryStatus.Success, c.TryResizeStack(ExpandedMemoryGeometry.LogicalWords - 1));
        Assert.AreEqual(M1HandleStatus.Success, c.Handles.TryInstall(new(25, 729, 1, 1), out var owner));
        Assert.AreEqual(M1MemoryStatus.Success, c.TryMoveToStack(0, ref owner));
        int at = M1ExecutionMap.Tags + c.StackPointer;
        Assert.AreEqual(2L, map.Word(at));
        map.Write(at, [1]);
        Assert.ThrowsExactly<InvalidOperationException>(() => c.TryWriteStack(0, 0));
        map.Write(at, [2]);
        k.ValidateInvariants();
        k.Exit(1, c);
        Assert.AreEqual(0L, map.Store.Usage.AllocatedBlockWords);
    }
}
