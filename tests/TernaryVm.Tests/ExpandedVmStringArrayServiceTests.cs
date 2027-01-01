using System.Text;
using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm string array service behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed partial class ExpandedVmStringArrayServiceTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Gets or sets the parent value used by the surrounding test scenario.</summary>
        private static TritNumber Parent => new ExpandedVmHandle(0, 1).Pack();
    /// <summary>Gets or sets the child value used by the surrounding test scenario.</summary>
        private static TritNumber Child => new ExpandedVmHandle(1, 1).Pack();
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber value) => ExpandedVmHandle.Unpack(value);
    /// <summary>Verifies count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Count(ExpandedVmHeap heap, TritNumber value) => ToInt64(heap.Read(H(value), 0));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages, heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmImage Image(string source)
    {
        var image = new TernaryVmImage(new TernaryVmAssembler().Assemble(source).Words, version: 5);
        return TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image));
    }
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="arrays">The arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="owned">The owned the scenario value supplied by this test or contract helper.</param>
    /// <param name="strings">The strings the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(string source, bool arrays = true, bool owned = true,
        bool strings = true, int stackLimit = ExpandedVmLayout.DefaultStackLimit, bool profile = false,
        bool adaptive = true, bool bulk = false) =>
        new(Image(source), stackLimit: stackLimit, profileGrowth: profile, enableAdaptivePush: adaptive,
            enableStringServices: strings, enableStringOwnership: owned, enableStringArrays: arrays,
            enableStringArrayBulkMutation: bulk);
    /// <summary>Verifies new array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber NewArray(ExpandedVmHeap heap, int length, int capacity)
    {
        Assert.IsNull(heap.CreateManagedStringArray(length, capacity, false, out var a));
        return a;
    }
    /// <summary>Verifies new string behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber NewString(ExpandedVmHeap heap, string text)
    {
        Assert.IsNull(heap.CreateString(Utf9TEncoding.Instance.Encode(text), out var s));
        return s;
    }
    /// <summary>Verifies seed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="occupied">The occupied the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    
    private static void Seed(ExpandedVmHeap heap, bool occupied = true, int length = 1, int capacity = 3)
    {
        var a = NewArray(heap, length, capacity);
        var s = NewString(heap, "A😀");
        Assert.AreEqual(Parent, a);
        Assert.AreEqual(Child, s);
        if (occupied) Assert.IsNull(heap.StoreManagedStringElement(a, 0, s));
    }
    /// <summary>Verifies call setup behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <param name="r0">The r0 the scenario value supplied by this test or contract helper.</param>
    /// <param name="r2">The r2 the scenario value supplied by this test or contract helper.</param>
    /// <param name="r3">The r3 the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string CallSetup(long selector, long r0 = 0, long r2 = 0, long r3 = 0) =>
        $"LI r0, {r0}\nLI r2, {r2}\nLI r3, {r3}\nLI r1, 71\n" +
        $"LI r4, 41\nLI r6, -61\nLI r7, 72\nLI r8, -83\nLI r5, {selector}\n";
    /// <summary>Verifies pause behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="setup">The setup the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmSnapshot Pause(ExpandedVmMachine vm, string setup)
    {
        int steps = new TernaryVmAssembler().Assemble(setup).Words.Count;
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(steps));
        var snapshot = vm.Snapshot();
        Assert.AreEqual(steps, snapshot.ProgramCounter);
        return snapshot;
    }
    /// <summary>Verifies success behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="before">The before the scenario value supplied by this test or contract helper.</param>
    /// <param name="resultRegisters">The result registers the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmSnapshot Success(ExpandedVmMachine vm, ExpandedVmSnapshot before, params int[] resultRegisters)
    {
        vm.Step();
        var after = vm.Snapshot();
        Assert.IsNull(after.Trap);
        Assert.AreEqual(before.ProgramCounter + 1, after.ProgramCounter);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(0L, ToInt64(after.Registers[1]));
        for (int r = 0; r < before.Registers.Count; r++)
            if (r != 1 && !resultRegisters.Contains(r))
                Assert.AreEqual(before.Registers[r], after.Registers[r]);
        vm.Heap.ValidateAllocationInvariants();
        return after;
    }
    /// <summary>Verifies fault behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="before">The before the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void Fault(ExpandedVmMachine vm, ExpandedVmSnapshot before, TernaryVmTrap expected)
    {
        var heapBefore = State(vm.Heap);
        vm.Step();
        vm.Step(); // terminal steps are inert
        var after = vm.Snapshot();
        Assert.AreEqual(expected, after.Trap);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        Assert.AreEqual(heapBefore, State(vm.Heap));
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies fault call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="r0">The r0 the scenario value supplied by this test or contract helper.</param>
    /// <param name="r2">The r2 the scenario value supplied by this test or contract helper.</param>
    /// <param name="r3">The r3 the scenario value supplied by this test or contract helper.</param>
    /// <param name="seed">The seed the scenario value supplied by this test or contract helper.</param>
    /// <param name="arrays">The arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="owned">The owned the scenario value supplied by this test or contract helper.</param>
    /// <param name="strings">The strings the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    
    private static void FaultCall(long selector, TernaryVmTrap expected, long r0 = 0,
        long r2 = 0, long r3 = 0, Action<ExpandedVmHeap>? seed = null,
        bool arrays = true, bool owned = true, bool strings = true, bool adaptive = true, bool bulk = false)
    {
        string setup = CallSetup(selector, r0, r2, r3);
        var vm = Machine(setup + "SYS 13\nHALT", arrays, owned, strings, adaptive: adaptive, bulk: bulk);
        seed?.Invoke(vm.Heap);
        Fault(vm, Pause(vm, setup), expected);
    }
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    
    private static void Reclaimed(ExpandedVmMachine vm)
    {
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies new and info return only documented registers for both signed tags behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NewAndInfoReturnOnlyDocumentedRegistersForBothSignedTags()
    {
        foreach (long tag in new long[] {82, -82})
        {
            string setup = CallSetup(3664, 2, 5, tag);
            var vm = Machine(setup + "SYS 13\nHALT");
            var result = Success(vm, Pause(vm, setup), 0);
            Assert.AreEqual(Parent, result.Registers[0]);
            Assert.AreEqual(1L, Count(vm.Heap, Parent));
            Assert.AreEqual(2L, ToInt64(vm.Heap.Read(H(Parent), 1)));
            Assert.AreEqual(5L, ToInt64(vm.Heap.Read(H(Parent), 2)));
            Assert.AreEqual(tag, ToInt64(vm.Heap.Read(H(Parent), 3)));
            Assert.AreEqual(9, vm.Heap.LiveWords);
            Assert.AreEqual(Zero, vm.Heap.Read(H(Parent), 4));

            string infoSetup = CallSetup(3665, ToInt64(Parent), 222, 333);
            var info = Machine(infoSetup + "SYS 13\nHALT");
            Assert.AreEqual(Parent, NewArray(info.Heap, 2, 5));
            var before = Pause(info, infoSetup);
            var state = State(info.Heap);
            var queried = Success(info, before, 2, 3);
            Assert.AreEqual(2L, ToInt64(queried.Registers[2]));
            Assert.AreEqual(5L, ToInt64(queried.Registers[3]));
            Assert.AreEqual(state, State(info.Heap));
        }
    }
    /// <summary>Verifies load store append and pop preserve all other registers and count edges behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoadStoreAppendAndPopPreserveAllOtherRegistersAndCountEdges()
    {
        foreach (int selector in new[] {3666, 3667, 3668, 3669})
        {
            bool initiallyOccupied = selector is 3666 or 3669;
            string setup = CallSetup(selector, ToInt64(Parent),
                selector == 3668 ? ToInt64(Child) : 0, selector == 3667 ? ToInt64(Child) : -99);
            var vm = Machine(setup + "SYS 13\nHALT");
            Seed(vm.Heap, occupied: initiallyOccupied);
            var before = Pause(vm, setup);
            var after = Success(vm, before, selector is 3666 or 3669 ? new[] {3} : System.Array.Empty<int>());
            Assert.AreEqual(selector == 3666 ? 3L : 2L, Count(vm.Heap, Child));
            switch (selector)
            {
                case 3666:
                    Assert.AreEqual(Child, after.Registers[3]);
                    Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 4));
                    break;
                case 3667:
                    Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 4));
                    break;
                case 3668:
                    Assert.AreEqual(2L, ToInt64(vm.Heap.Read(H(Parent), 1)));
                    Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 5));
                    break;
                case 3669:
                    Assert.AreEqual(Child, after.Registers[3]);
                    Assert.AreEqual(Zero, vm.Heap.Read(H(Parent), 4));
                    Assert.AreEqual(0L, ToInt64(vm.Heap.Read(H(Parent), 1)));
                    break;
            }
        }
    }
    /// <summary>Verifies construct string behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string ConstructString(string text)
    {
        var packed = Utf9TEncoding.Instance.Encode(text);
        var code = new StringBuilder();
        code.AppendLine($"ADJSP -{packed.Words.Length}");
        for (int i = 0; i < packed.Words.Length; i++)
            code.AppendLine($"LI r4, {packed.Words[i]}\nSTSP r4, {i}");
        code.AppendLine($"LI r0, {packed.ScalarCount}\nLI r2, {packed.CodeUnitCount}\nLI r3, 0\nLI r5, 3655\nSYS 13");
        code.AppendLine($"ADJSP {packed.Words.Length}");
        return code.ToString();
    }
    /// <summary>Verifies guest lifecycle shares parent and children and transfers pop after parent dies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestLifecycleSharesParentAndChildrenAndTransfersPopAfterParentDies()
    {
        string source = ConstructString("A😀") + """
            MOV r6, r0
            LI r0, 0
            LI r2, 3
            LI r3, -82
            LI r5, 3664
            SYS 13
            MOV r7, r0
            MOV r2, r6
            LI r5, 3668
            SYS 13
            SYS 13
            LI r2, 1
            LI r5, 3663
            SYS 13
            LI r2, 0
            MOV r3, r6
            LI r5, 3667
            SYS 13
            LI r2, 1
            LI r5, 3666
            SYS 13
            MOV r0, r3
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r7
            LI r5, 3669
            SYS 13
            MOV r8, r3
            MOV r0, r6
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r7
            SYS 13
            SYS 13
            MOV r0, r8
            LI r2, 1
            LI r5, 3658
            SYS 13
            MOV r4, r3
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r4
            HALT
            """;
        foreach (bool profile in new[] {false, true})
        {
            var vm = Machine(source, profile: profile);
            // Exercise resume at every machine-instruction boundary.
            while (vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped) && vm.MachineSteps < 10000)
                vm.Run(1);
            Assert.AreEqual(TernaryVmState.Halted, vm.State);
            Assert.AreEqual(0x1F600L, ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(1, vm.Heap.ManagedStringArrayScratchPeakEntries);
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies generic href mode validation null and managed parent retain release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GenericHrefModeValidationNullAndManagedParentRetainRelease()
    {
        foreach (long mode in new[] { -1L, 0L, 1L })
        {
            string nullSetup = CallSetup(3663, 0, mode);
            var empty = Machine(nullSetup + "SYS 13\nHALT");
            Success(empty, Pause(empty, nullSetup));
            Reclaimed(empty);
            string setup = CallSetup(3663, ToInt64(Parent), mode);
            var vm = Machine(setup + "SYS 13\nHALT");
            Seed(vm.Heap);
            Success(vm, Pause(vm, setup));
            if (mode == -1)
            {
                Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Heap.ManagedStringArrayReference(Parent, 0));
                Assert.AreEqual(1L, Count(vm.Heap, Child));
            }
            else
            {
                Assert.AreEqual(1L + mode, Count(vm.Heap, Parent));
                Assert.AreEqual(2L, Count(vm.Heap, Child));
            }
        }
        FaultCall(3663, TernaryVmTrap.InvalidSystemCall, ToInt64(Parent), 4294967296L);
        FaultCall(3663, TernaryVmTrap.MemoryBounds, ToInt64(Parent), 0);
    }
    /// <summary>Verifies disabled profiles and unassigned or widened selectors fail closed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DisabledProfilesAndUnassignedOrWidenedSelectorsFailClosed()
    {
        for (int selector = 3664; selector <= 3675; selector++)
        {
            FaultCall(selector, TernaryVmTrap.InvalidSystemCall, arrays: false);
            FaultCall(selector, TernaryVmTrap.InvalidSystemCall, arrays: false, owned: false);
            FaultCall(selector, TernaryVmTrap.InvalidSystemCall, arrays: false, owned: false, strings: false);
            FaultCall(4294967296L + selector, TernaryVmTrap.InvalidSystemCall);
        }
        foreach (int selector in new[] {3650, 3652, 3654, 3676})
            FaultCall(selector, TernaryVmTrap.InvalidSystemCall);
        Assert.ThrowsExactly<ArgumentException>(() => Machine("HALT", arrays: true, owned: false));
        // An array seeded by a trusted host still cannot be HREF'd from a
        // scalar-only guest profile. The same kind stays raw-protected.
        FaultCall(3663, TernaryVmTrap.BufferTypeMismatch, ToInt64(Parent), -1,
            seed: heap => Seed(heap), arrays: false);
    }
    /// <summary>Verifies shallow construction returns independent owner and preserves registers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShallowConstructionReturnsIndependentOwnerAndPreservesRegisters()
    {
        foreach (int selector in new[] {3672, 3673, 3674})
        {
            string setup = CallSetup(selector, ToInt64(Parent),
                selector == 3674 ? ToInt64(Parent) : 0, 1);
            var vm = Machine(setup + "SYS 13\nHALT", adaptive: false);
            Assert.IsNull(vm.Heap.CreateManagedStringArray(2, 3, true, out var source));
            Assert.AreEqual(Parent, source);
            Assert.AreEqual(Child, NewString(vm.Heap, "X"));
            Assert.IsNull(vm.Heap.StoreManagedStringElement(source, 0, Child));
            Assert.IsNull(vm.Heap.StoreManagedStringElement(source, 1, Child));
            var result = Success(vm, Pause(vm, setup), 0).Registers[0];
            Assert.AreNotEqual(source, result);
            Assert.AreNotEqual(Zero, result);
            int length = selector == 3672 ? 2 : selector == 3673 ? 1 : 4;
            int capacity = selector == 3672 ? 3 : length;
            Assert.IsNull(vm.Heap.ManagedStringArraySize(result, out int actualLength, out int actualCapacity));
            Assert.AreEqual(length, actualLength);
            Assert.AreEqual(capacity, actualCapacity);
            Assert.AreEqual(selector == 3672 ? -82L : 82L, ToInt64(vm.Heap.Read(H(result), 3)));
            Assert.AreEqual(1L, Count(vm.Heap, source));
            Assert.AreEqual(1L, Count(vm.Heap, result));
            Assert.AreEqual(3L + length, Count(vm.Heap, Child));
            for (int i = 0; i < length; i++)
                Assert.AreEqual(Child, vm.Heap.Read(H(result), 4 + i));
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(source, -1));
            Assert.AreEqual(1L + length, Count(vm.Heap, Child));
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(result, -1));
            Assert.AreEqual(1L, Count(vm.Heap, Child));
            Assert.IsNull(vm.Heap.StringReference(Child, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies shallow construction rejects wide bounds and invalid right operand behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShallowConstructionRejectsWideBoundsAndInvalidRightOperand()
    {
        foreach (var (start, count) in new[] {(-1L, 0L), (0L, -1L), (4294967296L, 0L), (0L, 4294967296L), (1L, 1L)})
            FaultCall(3673, TernaryVmTrap.IndexOutOfBounds, ToInt64(Parent), start, count, heap => Seed(heap));
        FaultCall(3674, TernaryVmTrap.MemoryBounds, ToInt64(Parent), 0, seed: heap => Seed(heap));
        FaultCall(3674, TernaryVmTrap.BufferTypeMismatch, ToInt64(Parent), ToInt64(Child), seed: heap => Seed(heap));
    }
    /// <summary>Verifies shallow construction overflow leaves child and source unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShallowConstructionOverflowLeavesChildAndSourceUnchanged()
    {
        foreach (int selector in new[] {3672, 3673, 3674})
        {
            string setup = CallSetup(selector, ToInt64(Parent), selector == 3674 ? ToInt64(Parent) : 0, 2);
            var vm = Machine(setup + "SYS 13\nHALT");
            Seed(vm.Heap, length: 2);
            Assert.IsNull(vm.Heap.StoreManagedStringElement(Parent, 1, Child));
            long count = ExpandedVmOwnershipWord.MaximumCount - 1;
            vm.Heap.Write(H(Child), 0, FromInt64(count));
            Fault(vm, Pause(vm, setup), TernaryVmTrap.ArithmeticOverflow);
            Assert.AreEqual(count, Count(vm.Heap, Child));
            Assert.AreEqual(1L, Count(vm.Heap, Parent));
            Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 4));
            Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 5));
        }
    }
    /// <summary>Verifies shallow construction rejects exhausted logical extent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShallowConstructionRejectsExhaustedLogicalExtent()
    {
        foreach (int selector in new[] {3672, 3673, 3674})
        {
            string setup = CallSetup(selector, ToInt64(Parent), selector == 3674 ? ToInt64(Parent) : 0, 1);
            var vm = Machine(setup + "SYS 13\nHALT", stackLimit: 3 * Page);
            Seed(vm.Heap, capacity: 1);
            int remaining = Page - vm.Heap.LiveWords;
            Assert.IsTrue(vm.Heap.TryAllocate(remaining, out var filler));
            Fault(vm, Pause(vm, setup), TernaryVmTrap.MemoryLimitExceeded);
            Assert.AreEqual(2L, Count(vm.Heap, Child));
            Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 4));
            vm.Heap.Release(filler);
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(Parent, -1));
            Assert.IsNull(vm.Heap.StringReference(Child, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies guest deep copy preserves topology and register contract behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestDeepCopyPreservesTopologyAndRegisterContract()
    {
        foreach (bool fixedCapacity in new[] {false, true})
        foreach (bool profile in new[] {false, true})
        {
            string setup = CallSetup(3675, ToInt64(Parent), 4294967296L, -4294967296L);
            var vm = Machine(setup + "SYS 13\nHALT", profile: profile, adaptive: false);
            var heap = vm.Heap;
            Assert.IsNull(heap.CreateManagedStringArray(4, 6, fixedCapacity, out var a));
            Assert.AreEqual(Parent, a);
            var x = NewString(heap, "A😀");
            var y = NewString(heap, "A😀"); // equal text, different identity
            Assert.AreEqual(Child, x);
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, x));
            Assert.IsNull(heap.StoreManagedStringElement(a, 1, y));
            Assert.IsNull(heap.StoreManagedStringElement(a, 3, x));
            Assert.IsNull(heap.ManagedStringArrayReference(a, 1));

            var b = Success(vm, Pause(vm, setup), 0).Registers[0];
            Assert.AreNotEqual(a, b);
            Assert.AreNotEqual(Zero, b);
            Assert.IsNull(heap.ManagedStringArraySize(b, out int length, out int capacity));
            Assert.AreEqual(4, length);
            Assert.AreEqual(6, capacity);
            Assert.AreEqual(fixedCapacity ? -82L : 82L, ToInt64(heap.Read(H(b), 3)));
            var xx = heap.Read(H(b), 4);
            var yy = heap.Read(H(b), 5);
            foreach (var original in new[] {Zero, x, y})
            {
                Assert.AreNotEqual(original, xx);
                Assert.AreNotEqual(original, yy);
            }
            Assert.AreNotEqual(xx, yy);
            Assert.AreEqual(Zero, heap.Read(H(b), 6));
            Assert.AreEqual(xx, heap.Read(H(b), 7));
            Assert.AreEqual(Zero, heap.Read(H(b), 8));
            Assert.AreEqual(Zero, heap.Read(H(b), 9));
            Assert.AreEqual(2L, Count(heap, a));
            Assert.AreEqual(1L, Count(heap, b));
            Assert.AreEqual(3L, Count(heap, x));
            Assert.AreEqual(2L, Count(heap, y));
            Assert.AreEqual(2L, Count(heap, xx));
            Assert.AreEqual(1L, Count(heap, yy));
            Assert.AreEqual(6, heap.LiveCount);
            Assert.IsNull(heap.StringCompare(x, xx, out int comparison));
            Assert.AreEqual(0, comparison);
            Assert.IsNull(heap.StringCompare(y, yy, out comparison));
            Assert.AreEqual(0, comparison);
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(heap.StringReference(x, -1));
            Assert.IsNull(heap.StringReference(y, -1));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ValidateStringReference(x));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ValidateStringReference(y));
            Assert.IsNull(heap.StringAt(xx, 1, out int scalar));
            Assert.AreEqual(0x1F600, scalar);
            Assert.IsNull(heap.ManagedStringArrayReference(b, -1));
            Reclaimed(vm);
            if (vm.GrowthMetrics is { } metrics)
            {
                Assert.AreEqual(0L, metrics.Requests);
                Assert.AreEqual(0L, metrics.Relocations);
            }
        }
    }
    /// <summary>Verifies guest deep copy empty parent still returns an independent owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestDeepCopyEmptyParentStillReturnsAnIndependentOwner()
    {
        string setup = CallSetup(3675, ToInt64(Parent), -22, 33);
        var vm = Machine(setup + "SYS 13\nHALT", adaptive: false);
        Assert.IsNull(vm.Heap.CreateManagedStringArray(0, 0, true, out var a));
        Assert.AreEqual(Parent, a);
        var b = Success(vm, Pause(vm, setup), 0).Registers[0];
        Assert.AreEqual(new ExpandedVmHandle(1, 1), H(b));
        Assert.IsNull(vm.Heap.ManagedStringArraySize(b, out int length, out int capacity));
        Assert.AreEqual(0, length);
        Assert.AreEqual(0, capacity);
        Assert.AreEqual(-82L, ToInt64(vm.Heap.Read(H(b), 3)));
        Assert.AreEqual(1L, Count(vm.Heap, a));
        Assert.AreEqual(1L, Count(vm.Heap, b));
        Assert.IsNull(vm.Heap.ManagedStringArrayReference(b, -1));
        Assert.IsNull(vm.Heap.ManagedStringArrayReference(a, -1));
        Reclaimed(vm);
    }
    /// <summary>Verifies guest deep copy invalid later child leaves registers and graph unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestDeepCopyInvalidLaterChildLeavesRegistersAndGraphUnchanged()
    {
        foreach (bool malformed in new[] {false, true})
        {
            string setup = CallSetup(3675, ToInt64(Parent), 81, -82);
            var vm = Machine(setup + "SYS 13\nHALT");
            var heap = vm.Heap;
            Seed(heap, length: 2);
            var y = NewString(heap, "Y");
            Assert.IsNull(heap.StoreManagedStringElement(Parent, 1, y));
            var payload = heap.Read(H(y), 4);
            var stale = new ExpandedVmHandle(H(y).Identifier, H(y).Generation + 1).Pack();
            if (malformed)
                // A nonzero padding lane leaves the descriptor valid but its UTF-9T invalid.
                heap.Write(H(y), 4, FromInt64(ToInt64(payload) + 19683));
            else
                heap.Write(H(Parent), 5, stale);
            Fault(vm, Pause(vm, setup), malformed ? TernaryVmTrap.InvalidEncoding : TernaryVmTrap.MemoryBounds);
            Assert.AreEqual(1L, Count(heap, Parent));
            Assert.AreEqual(2L, Count(heap, Child));
            Assert.AreEqual(2L, Count(heap, y));
            Assert.AreEqual(Child, heap.Read(H(Parent), 4));
            Assert.AreEqual(malformed ? y : stale, heap.Read(H(Parent), 5));
            // Repair the trusted diagnostic mutation before exercising normal release.
            heap.Write(H(y), 4, payload);
            heap.Write(H(Parent), 5, y);
            Assert.IsNull(heap.CopyManagedStringArray(Parent, out var copy));
            Assert.AreEqual(new ExpandedVmHandle(3, 1), H(copy));
            Assert.IsNull(heap.ManagedStringArrayReference(copy, -1));
            Assert.IsNull(heap.ManagedStringArrayReference(Parent, -1));
            Assert.IsNull(heap.StringReference(Child, -1));
            Assert.IsNull(heap.StringReference(y, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies guest deep copy rejects when only parent extent fits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestDeepCopyRejectsWhenOnlyParentExtentFits()
    {
        string setup = CallSetup(3675, ToInt64(Parent));
        var vm = Machine(setup + "SYS 13\nHALT", stackLimit: 3 * Page);
        var heap = vm.Heap;
        Seed(heap, capacity: 1);
        // One heap page: leave exactly five words for the new parent, none for its child.
        Assert.IsTrue(heap.TryAllocate(Page - heap.LiveWords - 5, out var filler));
        Fault(vm, Pause(vm, setup), TernaryVmTrap.MemoryLimitExceeded);
        Assert.AreEqual(1L, Count(heap, Parent));
        Assert.AreEqual(2L, Count(heap, Child));
        Assert.AreEqual(Child, heap.Read(H(Parent), 4));
        // A shallow copy fits, proving the rejected batch did not consume the first identifier.
        Assert.IsNull(heap.CopyManagedStringArray(Parent, out var copy));
        Assert.AreEqual(new ExpandedVmHandle(3, 1), H(copy));
        Assert.IsNull(heap.ManagedStringArrayReference(copy, -1));
        heap.Release(filler);
        Assert.IsNull(heap.ManagedStringArrayReference(Parent, -1));
        Assert.IsNull(heap.StringReference(Child, -1));
        Reclaimed(vm);
    }
    /// <summary>Verifies guest deep copy rejects cold child when shared parent page already resident behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestDeepCopyRejectsColdChildWhenSharedParentPageAlreadyResident()
    {
        string setup = CallSetup(3675, ToInt64(Parent));
        var vm = Machine(setup + "SYS 13\nHALT");
        var heap = vm.Heap;
        Seed(heap, capacity: 1);
        // Keep a five-word hole at the end of the resident source page.
        Assert.IsTrue(heap.TryAllocate(Page - heap.LiveWords - 5, out var padding));
        Assert.IsTrue(heap.TryAllocate(5, out var hole));
        int physicalWords = heap.FreeFrames * Page;
        Assert.IsTrue(heap.TryAllocate(physicalWords, out var filler));
        for (int offset = 0; offset < physicalWords; offset += Page)
            heap.Write(filler, offset, FromInt64(1));
        heap.Release(hole);
        Assert.AreEqual(0, heap.FreeFrames);

        // The clone parent fits the resident hole. The clone child would
        // require a new cold page beyond filler; no frame is available.
        Fault(vm, Pause(vm, setup), TernaryVmTrap.MemoryLimitExceeded);
        Assert.AreEqual(1L, Count(heap, Parent));
        Assert.AreEqual(2L, Count(heap, Child));
        Assert.AreEqual(Child, heap.Read(H(Parent), 4));
        Assert.IsNull(heap.CopyManagedStringArray(Parent, out var copy));
        Assert.AreEqual(new ExpandedVmHandle(hole.Identifier, hole.Generation + 1), H(copy));
        Assert.IsNull(heap.ManagedStringArrayReference(copy, -1));
        heap.Release(filler);
        heap.Release(padding);
        Assert.IsNull(heap.ManagedStringArrayReference(Parent, -1));
        Assert.IsNull(heap.StringReference(Child, -1));
        Reclaimed(vm);
    }
    /// <summary>Verifies guest deep copy lifecycle can read clone after original and copy parents die behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestDeepCopyLifecycleCanReadCloneAfterOriginalAndCopyParentsDie()
    {
        string source = ConstructString("A😀") + """
            MOV r6, r0
            LI r0, 3
            LI r2, 4
            LI r3, -82
            LI r5, 3664
            SYS 13
            MOV r7, r0
            LI r2, 0
            MOV r3, r6
            LI r5, 3667
            SYS 13
            LI r2, 2
            SYS 13
            LI r5, 3675
            SYS 13
            MOV r8, r0
            MOV r0, r6
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r7
            SYS 13
            MOV r0, r8
            LI r2, 2
            LI r5, 3666
            SYS 13
            MOV r6, r3
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r6
            LI r2, 1
            LI r5, 3658
            SYS 13
            MOV r4, r3
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r4
            HALT
            """;
        foreach (bool profile in new[] {false, true})
        {
            var vm = Machine(source, profile: profile, adaptive: false);
            while (vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped) && vm.MachineSteps < 10000)
                vm.Run(1);
            Assert.AreEqual(TernaryVmState.Halted, vm.State);
            Assert.AreEqual(0x1F600L, ToInt64(vm.Snapshot().Registers[0]));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies new checks signed tag and full capacity before publishing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NewChecksSignedTagAndFullCapacityBeforePublishing()
    {
        FaultCall(3664, TernaryVmTrap.BufferTypeMismatch, 0, 0, 0);
        FaultCall(3664, TernaryVmTrap.BufferTypeMismatch, 0, 0, 4294967378L);
        FaultCall(3664, TernaryVmTrap.BufferTypeMismatch, 0, 0, -4294967378L);
        FaultCall(3664, TernaryVmTrap.InvalidAllocationSize, -1, 1, 82);
        FaultCall(3664, TernaryVmTrap.InvalidAllocationSize, 3, 2, -82);
        FaultCall(3664, TernaryVmTrap.MemoryLimitExceeded, 0, 4294967296L, 82);
        // An image page followed by its guard leaves no heap space.
        string setup = CallSetup(3664, 0, 0, 82);
        var vm = Machine(setup + "SYS 13\nHALT", stackLimit: 2 * Page);
        Fault(vm, Pause(vm, setup), TernaryVmTrap.MemoryLimitExceeded);
        Reclaimed(vm);
    }
    /// <summary>Verifies typed array services reject null stale and wrong kind parents behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedArrayServicesRejectNullStaleAndWrongKindParents()
    {
        Action<ExpandedVmHeap> raw = heap =>
        {
            Assert.IsTrue(heap.TryAllocate(5, out var handle));
            Assert.AreEqual(Parent, handle.Pack());
            heap.Write(handle, 0, FromInt64(1));
            heap.Write(handle, 1, FromInt64(1));
            heap.Write(handle, 2, FromInt64(1));
            heap.Write(handle, 3, FromInt64(82));
        };
        for (int selector = 3665; selector <= 3675; selector++)
        {
            FaultCall(selector, TernaryVmTrap.MemoryBounds);
            FaultCall(selector, TernaryVmTrap.MemoryBounds, ToInt64(Parent));
            FaultCall(selector, TernaryVmTrap.BufferTypeMismatch, ToInt64(Parent), seed: raw);
            FaultCall(selector, TernaryVmTrap.BufferTypeMismatch, ToInt64(Parent),
                seed: heap => NewString(heap, "s"));
        }
        FaultCall(3663, TernaryVmTrap.BufferTypeMismatch, ToInt64(Parent), 1, seed: raw);
    }
    /// <summary>Verifies bounds and overflow faults preserve guest registers and object words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundsAndOverflowFaultsPreserveGuestRegistersAndObjectWords()
    {
        foreach (int selector in new[] {3666, 3667})
            foreach (long index in new[] {-1L, 1L, 4294967296L})
                FaultCall(selector, TernaryVmTrap.IndexOutOfBounds,
                    ToInt64(Parent), index, ToInt64(Child), heap => Seed(heap));
        FaultCall(3668, TernaryVmTrap.IndexOutOfBounds, ToInt64(Parent), ToInt64(Child),
            seed: heap => Seed(heap, length: 1, capacity: 1));
        FaultCall(3669, TernaryVmTrap.IndexOutOfBounds, ToInt64(Parent),
            seed: heap => Seed(heap, occupied: false, length: 0));

        foreach (int selector in new[] {3666, 3667, 3668})
        {
            string setup = CallSetup(selector, ToInt64(Parent),
                selector == 3668 ? ToInt64(Child) : 0, ToInt64(Child));
            var vm = Machine(setup + "SYS 13\nHALT");
            Seed(vm.Heap, occupied: selector == 3666);
            long maximum = ExpandedVmOwnershipWord.MaximumCount;
            vm.Heap.Write(H(Child), 0, FromInt64(maximum));
            TritNumber slot = vm.Heap.Read(H(Parent), 4);
            Fault(vm, Pause(vm, setup), TernaryVmTrap.ArithmeticOverflow);
            Assert.AreEqual(maximum, Count(vm.Heap, Child));
            Assert.AreEqual(slot, vm.Heap.Read(H(Parent), 4));
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(H(Parent), 1)));
            Assert.AreEqual(Zero, vm.Heap.Read(H(Parent), 5));
        }
    }
    /// <summary>Verifies aggregate child failure in guest href is atomic and does not advance pc behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AggregateChildFailureInGuestHrefIsAtomicAndDoesNotAdvancePc()
    {
        string setup = CallSetup(3663, ToInt64(Parent), -1);
        var vm = Machine(setup + "SYS 13\nHALT");
        Seed(vm.Heap, length: 2);
        Assert.IsNull(vm.Heap.StoreManagedStringElement(Parent, 1, Child));
        vm.Heap.Write(H(Child), 0, FromInt64(1)); // invalid duplicate multiplicity
        Fault(vm, Pause(vm, setup), TernaryVmTrap.InvalidEncoding);
        Assert.AreEqual(1L, Count(vm.Heap, Parent));
        Assert.AreEqual(1L, Count(vm.Heap, Child));
        Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 4));
        Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 5));
    }
    /// <summary>Verifies guest constructed array cannot bypass typed ownership or string kind checks behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestConstructedArrayCannotBypassTypedOwnershipOrStringKindChecks()
    {
        foreach (int selector in new[] {3647, 3648, 3649, 3651, 3653, 3656, 3657, 3658, 3662})
        {
            string setup = CallSetup(3664, 1, 2, 82) + "SYS 13\n" +
                $"LI r2, 0\nLI r3, 1\nLI r5, {selector}\n";
            var vm = Machine(setup + "SYS 13\nHALT");
            var before = Pause(vm, setup);
            Assert.AreEqual(Parent, before.Registers[0]);
            Fault(vm, before, TernaryVmTrap.BufferTypeMismatch);
            Assert.AreEqual(1L, Count(vm.Heap, Parent));
            Assert.AreEqual(Zero, vm.Heap.Read(H(Parent), 4));
        }
    }
    /// <summary>Verifies reserve guest service preserves aliases and does not require adaptive push behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReserveGuestServicePreservesAliasesAndDoesNotRequireAdaptivePush()
    {
        foreach (bool profile in new[] {false, true})
        foreach (bool fixedCapacity in new[] {false, true})
        {
            long minimum = fixedCapacity ? 2 : Page + 1;
            string setup = CallSetup(3670, ToInt64(Parent), minimum, -99);
            var vm = Machine(setup + "SYS 13\nHALT", profile: profile, adaptive: false);
            Assert.IsNull(vm.Heap.CreateManagedStringArray(2, 3, fixedCapacity, out var a));
            Assert.AreEqual(Parent, a);
            Assert.AreEqual(Child, NewString(vm.Heap, "A"));
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(a, 1));
            Assert.IsNull(vm.Heap.StoreManagedStringElement(a, 0, Child));
            Assert.IsNull(vm.Heap.StoreManagedStringElement(a, 1, Child));
            var state = State(vm.Heap);
            Success(vm, Pause(vm, setup));
            Assert.AreEqual(2L, Count(vm.Heap, a));
            Assert.AreEqual(3L, Count(vm.Heap, Child));
            Assert.AreEqual(2L, ToInt64(vm.Heap.Read(H(a), 1)));
            Assert.AreEqual(fixedCapacity ? 3L : minimum, ToInt64(vm.Heap.Read(H(a), 2)));
            Assert.AreEqual(fixedCapacity ? -82L : 82L, ToInt64(vm.Heap.Read(H(a), 3)));
            Assert.AreEqual(Child, vm.Heap.Read(H(a), 4));
            Assert.AreEqual(Child, vm.Heap.Read(H(a), 5));
            Assert.AreEqual(Zero, vm.Heap.Read(H(a), 6));
            if (fixedCapacity) Assert.AreEqual(state, State(vm.Heap));
            if (vm.GrowthMetrics is { } metrics)
            {
                Assert.AreEqual(1L, metrics.Requests);
                Assert.AreEqual(0L, metrics.Failures);
                Assert.AreEqual(fixedCapacity ? 1L : 0L, metrics.NoOps);
                Assert.AreEqual(fixedCapacity ? 0L : 1L, metrics.Relocations);
                Assert.AreEqual(fixedCapacity ? 0L : 2L, metrics.LiveElementsRelocated);
            }
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(a, -1));
            Assert.AreEqual(1L, Count(vm.Heap, Child));
            Assert.IsNull(vm.Heap.StringReference(Child, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies adaptive string push requires both gates and accepts spare fixed capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveStringPushRequiresBothGatesAndAcceptsSpareFixedCapacity()
    {
        FaultCall(3671, TernaryVmTrap.InvalidSystemCall, ToInt64(Parent), ToInt64(Child),
            seed: heap => Seed(heap), adaptive: false);
        foreach (bool fixedCapacity in new[] {false, true})
        {
            string setup = CallSetup(3671, ToInt64(Parent), ToInt64(Child), 99);
            var vm = Machine(setup + "SYS 13\nHALT", profile: true);
            Assert.IsNull(vm.Heap.CreateManagedStringArray(1, 2, fixedCapacity, out var a));
            Assert.AreEqual(Parent, a);
            Assert.AreEqual(Child, NewString(vm.Heap, "A"));
            vm.Heap.ManagedStringArrayAdaptiveMetrics = new();
            vm.Heap.AdaptiveMetrics = new();
            Success(vm, Pause(vm, setup));
            Assert.AreEqual(2L, ToInt64(vm.Heap.Read(H(a), 1)));
            Assert.AreEqual(2L, ToInt64(vm.Heap.Read(H(a), 2)));
            Assert.AreEqual(2L, Count(vm.Heap, Child));
            Assert.AreEqual(Zero, vm.Heap.Read(H(a), 4));
            Assert.AreEqual(Child, vm.Heap.Read(H(a), 5));
            var metrics = vm.Heap.ManagedStringArrayAdaptiveMetrics!;
            Assert.AreEqual(1L, metrics.Attempts);
            Assert.AreEqual(1L, metrics.SpareSuccesses);
            Assert.AreEqual(1L, metrics.AppendStores);
            Assert.AreEqual(0L, metrics.Candidates);
            Assert.AreEqual(0L, vm.Heap.AdaptiveMetrics!.Attempts);
            Assert.AreEqual(0L, vm.GrowthMetrics!.Requests);
        }
    }
    /// <summary>Verifies guest adaptive push uses each fallback and keeps alias and child counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestAdaptivePushUsesEachFallbackAndKeepsAliasAndChildCounts()
    {
        // One image page, one heap page, one guard page. A parent occupies
        // capacity + 4 words, the ASCII child 5. The replacement must fit
        // in the remaining tail while the source and string survive.
        foreach (var (capacity, expected, rejected) in new[]
            {(175, 525, 0), (180, 360, 1), (240, 360, 2), (290, 290, 3)})
        foreach (bool profile in new[] {false, true})
        {
            string setup = CallSetup(3671, ToInt64(Parent), ToInt64(Child), -99);
            var vm = Machine(setup + "SYS 13\nHALT", stackLimit: 3 * Page, profile: profile);
            Assert.AreEqual(Parent, NewArray(vm.Heap, capacity, capacity));
            Assert.AreEqual(Child, NewString(vm.Heap, "A"));
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(Parent, 1));
            Assert.IsNull(vm.Heap.StoreManagedStringElement(Parent, 0, Child));
            Assert.IsNull(vm.Heap.StoreManagedStringElement(Parent, capacity - 1, Child));
            if (profile) vm.Heap.ManagedStringArrayAdaptiveMetrics = new();
            var before = Pause(vm, setup);
            if (rejected == 3)
                Fault(vm, before, TernaryVmTrap.MemoryLimitExceeded);
            else
            {
                Success(vm, before);
                Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 4 + capacity));
            }
            Assert.AreEqual(rejected == 3 ? (long)capacity : capacity + 1L,
                ToInt64(vm.Heap.Read(H(Parent), 1)));
            Assert.AreEqual((long)expected, ToInt64(vm.Heap.Read(H(Parent), 2)));
            Assert.AreEqual(2L, Count(vm.Heap, Parent));
            Assert.AreEqual(rejected == 3 ? 3L : 4L, Count(vm.Heap, Child));
            Assert.AreEqual(Child, vm.Heap.Read(H(Parent), 4));
            Assert.AreEqual(Child, vm.Heap.Read(H(Parent), capacity + 3));
            Assert.AreEqual(Zero, vm.Heap.Read(H(Parent), 5));
            if (vm.Heap.ManagedStringArrayAdaptiveMetrics is { } metrics)
            {
                Assert.AreEqual((long)rejected, metrics.LogicalRejects);
                Assert.AreEqual(1L, metrics.Attempts);
                Assert.AreEqual(metrics.Attempts, metrics.Failures + metrics.SpareSuccesses + metrics.GrowthSuccesses);
                Assert.AreEqual(metrics.Candidates,
                    metrics.LogicalRejects + metrics.StagingRejects + metrics.AppendRejects + metrics.GrowthSuccesses);
                Assert.AreEqual(rejected == 3 ? 0L : 1L, metrics.AppendStores);
            }
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(Parent, -1));
            Assert.IsNull(vm.Heap.ManagedStringArrayReference(Parent, -1));
            Assert.AreEqual(1L, Count(vm.Heap, Child));
            Assert.IsNull(vm.Heap.StringReference(Child, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies growth faults preserve header and edges and reserve counters reconcile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowthFaultsPreserveHeaderAndEdgesAndReserveCountersReconcile()
    {
        foreach (var (selector, operand, fixedCapacity, expected) in new[]
        {
            (3670, -1L, false, TernaryVmTrap.InvalidAllocationSize),
            (3670, 4294967296L, false, TernaryVmTrap.MemoryLimitExceeded),
            (3670, 2L, true, TernaryVmTrap.IndexOutOfBounds),
            (3670, 2L * Page, false, TernaryVmTrap.MemoryLimitExceeded),
            (3671, ToInt64(Child), true, TernaryVmTrap.IndexOutOfBounds),
            (3671, ToInt64(Parent), false, TernaryVmTrap.BufferTypeMismatch),
            (3671, ToInt64(new ExpandedVmHandle(5, 1).Pack()), false, TernaryVmTrap.MemoryBounds)
        })
        {
            string setup = CallSetup(selector, ToInt64(Parent), operand);
            var vm = Machine(setup + "SYS 13\nHALT", stackLimit: 3 * Page, profile: true);
            Assert.IsNull(vm.Heap.CreateManagedStringArray(1, 1, fixedCapacity, out var a));
            Assert.AreEqual(Parent, a);
            Assert.AreEqual(Child, NewString(vm.Heap, "A"));
            Assert.IsNull(vm.Heap.StoreManagedStringElement(a, 0, Child));
            vm.Heap.ManagedStringArrayAdaptiveMetrics = new();
            Fault(vm, Pause(vm, setup), expected);
            Assert.AreEqual(1L, Count(vm.Heap, a));
            Assert.AreEqual(2L, Count(vm.Heap, Child));
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(H(a), 1)));
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(H(a), 2)));
            Assert.AreEqual(Child, vm.Heap.Read(H(a), 4));
            Assert.AreEqual(selector == 3670 ? 1L : 0L, vm.GrowthMetrics!.Requests);
            Assert.AreEqual(selector == 3670 ? 1L : 0L, vm.GrowthMetrics!.Failures);
            Assert.AreEqual(0L, vm.GrowthMetrics!.Relocations);
            Assert.AreEqual(selector == 3671 ? 1L : 0L, vm.Heap.ManagedStringArrayAdaptiveMetrics!.Failures);
            Assert.AreEqual(0L, vm.Heap.ManagedStringArrayAdaptiveMetrics!.Candidates);
        }

        string overflowSetup = CallSetup(3671, ToInt64(Parent), ToInt64(Child));
        var overflow = Machine(overflowSetup + "SYS 13\nHALT");
        Seed(overflow.Heap, length: 1, capacity: 1);
        long maximum = ExpandedVmOwnershipWord.MaximumCount;
        overflow.Heap.Write(H(Child), 0, FromInt64(maximum));
        overflow.Heap.ManagedStringArrayAdaptiveMetrics = new();
        Fault(overflow, Pause(overflow, overflowSetup), TernaryVmTrap.ArithmeticOverflow);
        Assert.AreEqual(maximum, Count(overflow.Heap, Child));
        Assert.AreEqual(Child, overflow.Heap.Read(H(Parent), 4));
        Assert.AreEqual(1L, ToInt64(overflow.Heap.Read(H(Parent), 2)));
        Assert.AreEqual(0L, overflow.Heap.ManagedStringArrayAdaptiveMetrics!.Candidates);
    }
    /// <summary>Verifies guest growth lifecycle reclaims all objects after alias release and pop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestGrowthLifecycleReclaimsAllObjectsAfterAliasReleaseAndPop()
    {
        string source = ConstructString("A😀") + """
            MOV r6, r0
            LI r0, 0
            LI r2, 0
            LI r3, 82
            LI r5, 3664
            SYS 13
            MOV r7, r0
            MOV r2, r6
            LI r5, 3671
            SYS 13
            SYS 13
            LI r2, 1
            LI r5, 3663
            SYS 13
            MOV r8, r0
            MOV r0, r8
            LI r2, 4
            LI r5, 3670
            SYS 13
            MOV r0, r7
            MOV r2, r6
            LI r5, 3671
            SYS 13
            MOV r0, r8
            LI r5, 3669
            SYS 13
            MOV r8, r3
            MOV r0, r6
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r7
            SYS 13
            SYS 13
            MOV r0, r8
            LI r2, 1
            LI r5, 3658
            SYS 13
            MOV r4, r3
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r4
            HALT
            """;
        foreach (bool profile in new[] {false, true})
        {
            var vm = Machine(source, profile: profile);
            if (profile) vm.Heap.ManagedStringArrayAdaptiveMetrics = new();
            // No instruction-budget stop can interrupt a guest transaction.
            while (vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped) && vm.MachineSteps < 10000)
                vm.Run(1);
            Assert.AreEqual(TernaryVmState.Halted, vm.State);
            Assert.AreEqual(0x1F600L, ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(1, vm.Heap.ManagedStringArrayScratchPeakEntries);
            if (vm.Heap.ManagedStringArrayAdaptiveMetrics is { } metrics)
            {
                Assert.AreEqual(3L, metrics.Attempts);
                Assert.AreEqual(1L, metrics.Initial);
                Assert.AreEqual(1L, metrics.Triple);
                Assert.AreEqual(1L, metrics.SpareSuccesses);
                Assert.AreEqual(1L, vm.GrowthMetrics!.Requests);
                Assert.AreEqual(1L, vm.GrowthMetrics!.Relocations);
            }
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies empty string element results remain null and empty array is not null behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyStringElementResultsRemainNullAndEmptyArrayIsNotNull()
    {
        foreach (int selector in new[] {3666, 3669})
        {
            string setup = CallSetup(selector, ToInt64(Parent), 0, -71);
            var vm = Machine(setup + "SYS 13\nHALT");
            Assert.AreEqual(Parent, NewArray(vm.Heap, 1, 1));
            var after = Success(vm, Pause(vm, setup), 3);
            Assert.AreEqual(Zero, after.Registers[3]);
            Assert.AreEqual(1, vm.Heap.LiveCount);
            Assert.AreEqual(1L, Count(vm.Heap, Parent));
        }
        string emptySetup = CallSetup(3664, 0, 0, 82);
        var emptyArray = Machine(emptySetup + "SYS 13\nHALT");
        var result = Success(emptyArray, Pause(emptyArray, emptySetup), 0);
        Assert.AreEqual(Parent, result.Registers[0]);
        Assert.AreEqual(4, emptyArray.Heap.LiveWords);
    }
}
