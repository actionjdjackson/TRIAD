using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm machine behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmMachineTests
{
    /// <summary>Verifies encode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="opcode">The opcode the scenario value supplied by this test or contract helper.</param>
    /// <param name="immediate">The immediate the scenario value supplied by this test or contract helper.</param>
    /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Encode(TernaryVmOpcode opcode, long immediate = 0, int register = 0) =>
        TernaryVmInstructionCodec.Encode(new(opcode,
            Destination: opcode == TernaryVmOpcode.LoadImmediate ? register : 0,
            SourceA: opcode == TernaryVmOpcode.LoadImmediate ? 0 : register, Immediate: immediate));

    private static readonly TritNumber Halt = Encode(TernaryVmOpcode.Halt);
    /// <summary>Verifies parsed image beyond legacy ram uses six frames behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ParsedImageBeyondLegacyRamUsesSixFrames()
    {
        var image = new TernaryVmImage(Enumerable.Repeat(Halt, 4097), 4096, 5);
        var parsed = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image));
        var vm = new ExpandedVmMachine(parsed);
        var before = vm.Snapshot();
        Assert.AreEqual(TernaryVmState.Ready, before.State);
        Assert.AreEqual(0L, before.MachineSteps);
        Assert.AreEqual(387420489, before.StackPointer);
        Assert.AreEqual(386889048, before.Layout.StackLimit);
        Assert.AreEqual(386888319, before.Layout.GuardStart);
        Assert.AreEqual(4374, before.Layout.HeapStart);
        Assert.AreEqual(6, before.ImageFrames);
        Assert.AreEqual(0, before.StackFrames + before.HeapFrames);
        Assert.AreEqual(723, before.FreeFrames);
        Assert.HasCount(9, before.Registers);
        foreach (var word in before.Registers) Assert.AreEqual(0L, TernaryVmInteger.ToInt64(word));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1));
        vm.Step();
        Assert.AreEqual(1L, vm.MachineSteps);
        Assert.AreEqual(4096, vm.ProgramCounter);
        Assert.ThrowsExactly<NotSupportedException>(() => new TernaryVmMachine(parsed));
    }
    /// <summary>Verifies padding is never executable and snapshots are detached behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PaddingIsNeverExecutableAndSnapshotsAreDetached()
    {
        var words = Enumerable.Repeat(Halt, 730).ToArray();
        words[729] = Encode(TernaryVmOpcode.LoadImmediate, -42, 8);
        var vm = new ExpandedVmMachine(new TernaryVmImage(words, 729, 5));
        var initial = vm.Snapshot();
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(1));
        Assert.AreEqual(730, vm.ProgramCounter);
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(initial.Registers[8]));
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1));
        Assert.AreEqual(TernaryVmTrap.InvalidProgramCounter, vm.Trap);
        vm.Step();
        Assert.AreEqual(2L, vm.MachineSteps);
        Assert.AreEqual(730, vm.ProgramCounter);
        Assert.AreEqual(-42L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[8]));
    }
    /// <summary>Verifies full image can halt with no free frames behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullImageCanHaltWithNoFreeFrames()
    {
        var vm = new ExpandedVmMachine(new TernaryVmImage(Enumerable.Repeat(Halt, 531441), 531440, 5));
        Assert.AreEqual(729, vm.Snapshot().ImageFrames);
        Assert.AreEqual(0, vm.Snapshot().FreeFrames);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1));
        Assert.AreEqual(531440, vm.ProgramCounter);
    }
    /// <summary>Verifies stack window requires alignment and guard behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StackWindowRequiresAlignmentAndGuard()
    {
        var image = new TernaryVmImage([Halt], version: 5);
        var vm = new ExpandedVmMachine(image, stackLimit: 1458, stackBase: 2187);
        Assert.AreEqual(2187, vm.StackPointer);
        Assert.AreEqual(729, vm.Layout.GuardStart);
        Assert.AreEqual(728, vm.Snapshot().FreeFrames);
        foreach (var (limit, top) in new[] { (729, 2187), (1459, 2187), (1458, 2186),
            (1458, 1458), (2187, 1458), (1458, 387421218), (int.MinValue, 2187) })
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ExpandedVmMachine(image, limit, top));
    }
    /// <summary>Verifies loader rejects legacy and invalid direct branches behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoaderRejectsLegacyAndInvalidDirectBranches()
    {
        for (int version = 1; version <= 4; version++)
            Assert.ThrowsExactly<ArgumentException>(() => new ExpandedVmMachine(new TernaryVmImage([Halt], version: version)));
        foreach (long offset in new[] { -2L, 0L, 3000000000L })
        {
            var bad = new TernaryVmImage([Encode(TernaryVmOpcode.Branch, offset)], version: 5);
            Assert.ThrowsExactly<FormatException>(() => new ExpandedVmMachine(bad));
        }
    }
    /// <summary>Verifies zero page consumes a frame and malformed words trap only on fetch behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ZeroPageConsumesAFrameAndMalformedWordsTrapOnlyOnFetch()
    {
        var bad = TritNumber.Parse(new string('-', 27));
        var words = Enumerable.Repeat(TernaryVmInteger.FromInt64(0), 730).ToArray();
        words[0] = bad;
        var vm = new ExpandedVmMachine(new TernaryVmImage(words, version: 5));
        Assert.AreEqual(2, vm.Snapshot().ImageFrames);
        vm.Step();
        Assert.AreEqual(TernaryVmTrap.InvalidOpcode, vm.Trap);
        Assert.IsNull(vm.UnsupportedOpcode);
        Assert.AreEqual(0, vm.ProgramCounter);
        Assert.AreEqual(1L, vm.MachineSteps);
    }
    /// <summary>Verifies unsupported valid instruction stops without legacy fallback behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedValidInstructionStopsWithoutLegacyFallback()
    {
        var vm = new ExpandedVmMachine(new TernaryVmImage([TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Field, FieldFunction: TernaryVmFieldFunction.Extract, FieldWidth: 1)), Halt], version: 5));
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(2));
        Assert.AreEqual(TernaryVmTrap.InvalidOpcode, vm.Trap);
        Assert.AreEqual(TernaryVmOpcode.Field, vm.UnsupportedOpcode);
        Assert.AreEqual(0, vm.ProgramCounter);
        Assert.AreEqual(1L, vm.MachineSteps);
    }
    /// <summary>Verifies branch reaches beyond legacy ram behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BranchReachesBeyondLegacyRam()
    {
        var words = Enumerable.Repeat(Halt, 4098).ToArray();
        words[0] = Encode(TernaryVmOpcode.Branch, 4095);
        words[4096] = Encode(TernaryVmOpcode.LoadImmediate, 42);
        var vm = new ExpandedVmMachine(new TernaryVmImage(words, version: 5));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(3));
        Assert.AreEqual(4097, vm.ProgramCounter);
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
    }
    /// <summary>Verifies backward branch resumes within budget behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BackwardBranchResumesWithinBudget()
    {
        var vm = new ExpandedVmMachine(new TernaryVmImage([Encode(TernaryVmOpcode.Branch, -1)], version: 5));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => vm.Run(0));
        Assert.AreEqual(0L, vm.MachineSteps);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(7));
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(2));
        Assert.AreEqual(9L, vm.MachineSteps);
        Assert.AreEqual(0, vm.ProgramCounter);
    }
    /// <summary>Verifies conditional branches match legacy across page boundary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConditionalBranchesMatchLegacyAcrossPageBoundary()
    {
        foreach (var opcode in new[] { TernaryVmOpcode.BranchZero, TernaryVmOpcode.BranchNegative, TernaryVmOpcode.BranchPositive })
        foreach (int value in new[] { -1, 0, 1 })
        {
            var words = Enumerable.Repeat(Halt, 731).ToArray();
            words[727] = Encode(TernaryVmOpcode.LoadImmediate, value, 3);
            words[728] = Encode(opcode, 1, 3);
            words[729] = Encode(TernaryVmOpcode.LoadImmediate, 99, 0);
            var legacy = new TernaryVmMachine(new TernaryVmImage(words, 727, 4)).Run(4);
            var vm = new ExpandedVmMachine(new TernaryVmImage(words, 727, 5));
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(4));
            Assert.AreEqual(legacy.StepsExecuted, vm.MachineSteps);
            Assert.AreEqual(legacy.Snapshot.ProgramCounter, vm.ProgramCounter);
            CollectionAssert.AreEqual(legacy.Snapshot.Registers.ToArray(), vm.Snapshot().Registers.ToArray());
        }
    }
}
