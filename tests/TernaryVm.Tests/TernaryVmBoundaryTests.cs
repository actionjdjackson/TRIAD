using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm boundary behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmBoundaryTests
{
    /// <summary>Verifies terminal outcome on last attempt wins over budget stop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void TerminalOutcomeOnLastAttemptWinsOverBudgetStop()
    {
        var halt = new TernaryVmMachine(new TernaryVmAssembler().Assemble("HALT"));
        Assert.AreEqual(TernaryVmStopReason.Halted,halt.Run(1).StopReason);
        Assert.AreEqual(0,halt.Run(1).StepsExecuted);
        var trap = new TernaryVmMachine(new TernaryVmImage([TritNumber.Parse(new string('0',27))]));
        Assert.AreEqual(TernaryVmStopReason.Trapped,trap.Run(1).StopReason);
        Assert.AreEqual(TernaryVmTrap.InvalidOpcode,trap.Snapshot().Trap);
        Assert.AreEqual(1,trap.Step().MachineSteps);
    }
    /// <summary>Verifies invalid fetch consumes attempt and snapshots remain independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidFetchConsumesAttemptAndSnapshotsRemainIndependent()
    {
        var image = new TernaryVmAssembler().Assemble("LI r0, 7");
        var machine = new TernaryVmMachine(image);
        var before = machine.Snapshot(true);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit,machine.Run(1).StopReason);
        var after = machine.Run(1);
        Assert.AreEqual(TernaryVmTrap.InvalidProgramCounter,after.Snapshot.Trap);
        Assert.AreEqual(1,after.Snapshot.ProgramCounter);
        Assert.AreEqual(2,after.Snapshot.MachineSteps);
        Assert.AreEqual(TernaryVmState.Ready,before.State);
        Assert.AreEqual(new string('0',27),before.Registers[0].ToString());
        Assert.AreEqual(image.Words[0],before.Memory[0]);
    }
    /// <summary>Verifies writable code is decoded again and cannot escape image bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WritableCodeIsDecodedAgainAndCannotEscapeImageBounds()
    {
        var machine = new TernaryVmMachine(new TernaryVmAssembler().Assemble(
            """
            LI r0, 0
            LI r1, 4
            ST r0, r1, 0
            BR 0
            HALT
            """));
        var result = machine.Run(10);
        Assert.AreEqual(TernaryVmTrap.InvalidOpcode,result.Snapshot.Trap);
        Assert.AreEqual(4,result.Snapshot.ProgramCounter);
    }
}
