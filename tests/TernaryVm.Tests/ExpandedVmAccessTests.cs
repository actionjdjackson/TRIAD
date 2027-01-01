using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm access behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmAccessTests
{
    private const int End = 387420489;
    private static readonly TritNumber Halt = TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Halt));
    /// <summary>Verifies li behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Li(int register, long value) =>
        TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.LoadImmediate, register, Immediate: value));
    /// <summary>Verifies access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="opcode">The opcode the scenario value supplied by this test or contract helper.</param>
    /// <param name="data">The data the scenario value supplied by this test or contract helper.</param>
    /// <param name="basis">The basis the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Access(TernaryVmOpcode opcode, int data, int basis, long offset) =>
        TernaryVmInstructionCodec.Encode(new(opcode, data, basis, Immediate: offset));
    /// <summary>Verifies loads across page and legacy boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoadsAcrossPageAndLegacyBoundaries()
    {
        var words = Enumerable.Repeat(Halt, 4098).ToArray();
        words[0] = Li(1, 729);
        words[1] = Access(TernaryVmOpcode.Load, 2, 1, -1);
        words[2] = Access(TernaryVmOpcode.Load, 3, 1, 0);
        words[3] = Access(TernaryVmOpcode.Load, 1, 1, 4097 - 729);
        words[728] = Li(0, 17);
        words[729] = Li(0, -19);
        words[4097] = Li(0, 42);
        var vm = new ExpandedVmMachine(new TernaryVmImage(words, version: 5));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(5));
        var s = vm.Snapshot();
        Assert.AreEqual(words[728], s.Registers[2]);
        Assert.AreEqual(words[729], s.Registers[3]);
        Assert.AreEqual(words[4097], s.Registers[1]);
        Assert.AreEqual(4, s.ProgramCounter);
        Assert.AreEqual(723, s.FreeFrames);
        Assert.IsNull(s.AccessFault);
    }
    /// <summary>Verifies signed address addition matches legacy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SignedAddressAdditionMatchesLegacy()
    {
        TritNumber[] words = [Li(1, -3), Access(TernaryVmOpcode.Load, 1, 1, 3), Halt];
        var legacy = new TernaryVmMachine(new TernaryVmImage(words, version: 4)).Run(3);
        var vm = new ExpandedVmMachine(new TernaryVmImage(words, version: 5));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(3));
        Assert.AreEqual(words[0], vm.Snapshot().Registers[1]);
        CollectionAssert.AreEqual(legacy.Snapshot.Registers.ToArray(), vm.Snapshot().Registers.ToArray());
    }
    /// <summary>Verifies image stores preserve installed words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImageStoresPreserveInstalledWords()
    {
        foreach (int address in new[] { 0, 2, 728, 729 })
            CheckDenied(TernaryVmOpcode.Store, address, 0, ExpandedVmAccessFailure.ReadOnlyImage);
    }
    /// <summary>Verifies both opcodes reject padding heap guard and inactive stack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BothOpcodesRejectPaddingHeapGuardAndInactiveStack()
    {
        foreach (var op in new[] { TernaryVmOpcode.Load, TernaryVmOpcode.Store })
        {
            foreach (int address in new[] { 730, 1457 })
                CheckDenied(op, address, 0, ExpandedVmAccessFailure.ImagePadding);
            foreach (int address in new[] { 1458, 386888318 })
                CheckDenied(op, address, 0, ExpandedVmAccessFailure.ProtectedHeap);
            foreach (int address in new[] { 386888319, 386889047 })
                CheckDenied(op, address, 0, ExpandedVmAccessFailure.GuardPage);
            foreach (int address in new[] { 386889048, End - 1 })
                CheckDenied(op, address, 0, ExpandedVmAccessFailure.InactiveStack);
        }
    }
    /// <summary>Verifies wide sums never wrap into image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WideSumsNeverWrapIntoImage()
    {
        foreach (var op in new[] { TernaryVmOpcode.Load, TernaryVmOpcode.Store })
        foreach (long basis in new[] { 0L, End, 4294967297L, -4294967295L })
            CheckDenied(op, basis, basis == End ? 0 : -1, ExpandedVmAccessFailure.OutsideAddressSpace);
    }
    /// <summary>Verifies check denied behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="basis">The basis the scenario value supplied by this test or contract helper.</param>
    /// <param name="displacement">The displacement the scenario value supplied by this test or contract helper.</param>
    /// <param name="reason">The reason the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckDenied(TernaryVmOpcode op, long basis, int displacement,
        ExpandedVmAccessFailure reason)
    {
        var words = Enumerable.Repeat(Halt, 730).ToArray();
        words[0] = Li(1, basis);
        words[1] = Li(2, 123);
        words[2] = Access(op, 2, 1, displacement);
        var vm = new ExpandedVmMachine(new TernaryVmImage(words, version: 5));
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(2));
        var before = vm.Snapshot();
        vm.Step();
        vm.Step();
        var after = vm.Snapshot();
        Assert.AreEqual(TernaryVmState.Trapped, after.State);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, after.Trap);
        Assert.AreEqual(new ExpandedVmAccessFault(op, basis + displacement, reason), after.AccessFault);
        Assert.IsNull(after.UnsupportedOpcode);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(3L, after.MachineSteps);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        for (int i = 0; i < words.Length; i++) Assert.AreEqual(words[i], vm.InspectImageWord(i));
    }
    /// <summary>Verifies custom stack base excludes upper addresses behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CustomStackBaseExcludesUpperAddresses()
    {
        var vm = new ExpandedVmMachine(new TernaryVmImage(
            [Access(TernaryVmOpcode.Load, 0, 1, 2187)], version: 5), 1458, 2187);
        vm.Step();
        Assert.AreEqual(ExpandedVmAccessFailure.Unassigned, vm.AccessFault?.Reason);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Trap);
    }
    /// <summary>Verifies transfer honors sp inside mapped page and preserves payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TransferHonorsSpInsideMappedPageAndPreservesPayload()
    {
        var space = new ExpandedVmMemory();
        var layout = new ExpandedVmLayout(1, 1458, 2187);
        var registers = new[] { TernaryVmInteger.FromInt64(-57), TernaryVmInteger.FromInt64(1458) };
        var store = new TernaryVmInstruction(TernaryVmOpcode.Store, 0, 1, Immediate: 1);
        var load = new TernaryVmInstruction(TernaryVmOpcode.Load, 0, 1, Immediate: 1);
        // Executes a local helper step used by the surrounding test scenario.
                ExpandedVmAccessFault? Apply(TernaryVmInstruction op) =>
            ExpandedVmMachine.Transfer(space, layout, 1459, registers, op);

        Assert.AreEqual(ExpandedVmAccessFailure.Unmapped, Apply(store)?.Reason);
        space.Map(1458);
        Assert.AreEqual(ExpandedVmAccessFailure.InactiveStack, Apply(store with { Immediate = 0 })?.Reason);
        Assert.AreEqual(0, space.ResidentPages);
        Assert.IsNull(Apply(store));
        Assert.AreEqual(1, space.ResidentPages);
        registers[0] = Halt;
        Assert.IsNull(Apply(load));
        Assert.AreEqual(-57L, TernaryVmInteger.ToInt64(registers[0]));
        Assert.AreEqual(0L, TernaryVmInteger.ToInt64(space.Read(1458)));
    }
    /// <summary>Verifies full pool rejects first store but allows resident store behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullPoolRejectsFirstStoreButAllowsResidentStore()
    {
        var space = new ExpandedVmMemory();
        var layout = new ExpandedVmLayout(1, 1458, 731 * 729 + 729);
        for (int i = 2; i <= 731; i++)
        {
            space.Map(i * 729);
            if (i < 731) space.Write(i * 729, Halt);
        }
        var registers = new[] { TernaryVmInteger.FromInt64(42), TernaryVmInteger.FromInt64(731 * 729) };
        var store = new TernaryVmInstruction(TernaryVmOpcode.Store, 0, 1);
        var failure = ExpandedVmMachine.Transfer(space, layout, 1458, registers, store);
        Assert.AreEqual(ExpandedVmAccessFailure.FrameExhaustion, failure?.Reason);
        Assert.AreEqual(0, space.FreeFrames);
        Assert.AreEqual(ExpandedVmPageState.Nonresident, space.Lookup(731 * 729).State);
        Assert.AreEqual(Halt, space.Read(730 * 729));
        Assert.IsNull(ExpandedVmMachine.Transfer(space, layout, 1458, registers, store with { Immediate = -729 }));
        Assert.AreEqual(registers[0], space.Read(730 * 729));
    }
}
