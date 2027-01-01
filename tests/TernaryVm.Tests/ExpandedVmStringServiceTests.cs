using System.Text;
using Triad.Text;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm string service behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStringServiceTests
{
    private static readonly Utf9TEncoding Codec = Utf9TEncoding.Instance;
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="enabled">The enabled the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(string source, bool enabled = true,
        int stackLimit = ExpandedVmLayout.DefaultStackLimit) =>
        new(new TernaryVmImage(new TernaryVmAssembler().Assemble(source).Words, version: 5),
            stackLimit: stackLimit, enableStringServices: enabled);
    /// <summary>Verifies new call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="scalars">The scalars the scenario value supplied by this test or contract helper.</param>
    /// <param name="units">The units the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string NewCall(long scalars, long units, long offset) =>
        $"LI r0, {scalars}\nLI r2, {units}\nLI r3, {offset}\nLI r5, 3655\nLI r1, 9\n";
    /// <summary>Verifies stage behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <param name="writePayload">The write payload the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Leave guard words on both sides of the source span and stage at SP+1.
    private static string Stage(PackedTernaryText text, bool writePayload = true)
    {
        var code = new StringBuilder();
        code.AppendLine($"ADJSP -{text.Words.Length + 2}");
        if (writePayload)
            for (int i = 0; i < text.Words.Length; i++)
            {
                code.AppendLine($"LI r4, {text.Words[i]}");
                code.AppendLine($"STSP r4, {i + 1}");
            }
        return code.Append(NewCall(text.ScalarCount, text.CodeUnitCount, 1)).ToString();
    }
    /// <summary>Verifies heap state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (int, int, int, int, int, int) HeapState(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies fault behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="setup">The setup the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="enabled">The enabled the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    
    private static void Fault(string setup, TernaryVmTrap expected, bool enabled = true,
        int stackLimit = ExpandedVmLayout.DefaultStackLimit)
    {
        var vm = Machine(setup + "SYS 13\nHALT", enabled, stackLimit);
        int setupSteps = new TernaryVmAssembler().Assemble(setup).Words.Count;
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(setupSteps));
        var before = vm.Snapshot();
        var heapBefore = HeapState(vm.Heap);
        vm.Step();
        vm.Step(); // Terminal faults are inert.
        var after = vm.Snapshot();
        Assert.AreEqual(expected, after.Trap);
        Assert.AreEqual(TernaryVmState.Trapped, after.State);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.StackPages, after.StackPages);
        Assert.AreEqual(before.StackFrames, after.StackFrames);
        Assert.AreEqual(heapBefore, HeapState(vm.Heap));
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies construction and query survive stack reclamation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConstructionAndQuerySurviveStackReclamation()
    {
        foreach (string source in new[] { "AB😀", "Aβ\0😀e\u0301", "\u0CD0\u0CD0\u0CD0",
            char.ConvertFromUtf32(0x10FFFF) })
        {
            var text = Codec.Encode(source);
            string setup = Stage(text);
            string suffix = $"ADJSP {text.Words.Length + 2}\nLI r5, 3656\nSYS 13\n" +
                "LI r5, 3657\nSYS 13\nMOV r7, r3\n" +
                $"LI r2, {text.ScalarCount - 1}\nLI r5, 3658\nSYS 13\nHALT";
            var vm = Machine(setup + "SYS 13\n" + suffix);
            int setupSteps = new TernaryVmAssembler().Assemble(setup).Words.Count;
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(setupSteps));
            var before = vm.Snapshot();
            vm.Step();
            var created = vm.Snapshot();
            Assert.AreEqual(before.ProgramCounter + 1, created.ProgramCounter);
            Assert.AreEqual(before.StackPointer, created.StackPointer);
            Assert.AreEqual(0L, ToInt64(created.Registers[1]));
            for (int r = 2; r < created.Registers.Count; r++)
                Assert.AreEqual(before.Registers[r], created.Registers[r]);
            var handle = created.Registers[0];
            Assert.AreNotEqual(0L, ToInt64(handle));
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1000));
            var end = vm.Snapshot();
            Assert.AreEqual(end.Layout.StackBase, end.StackPointer);
            Assert.AreEqual(0, end.StackFrames);
            Assert.AreEqual(handle, end.Registers[0]);
            Assert.AreEqual((long)text.ScalarCount, ToInt64(end.Registers[7]));
            Assert.AreEqual((long)Codec.GetScalar(text, text.ScalarCount - 1), ToInt64(end.Registers[3]));
            Assert.AreEqual(3 + text.Words.Length, vm.Heap.LiveWords);
            Assert.AreEqual(1, vm.Heap.LiveCount);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies empty string needs no allocation or stack backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyStringNeedsNoAllocationOrStackBacking()
    {
        var vm = Machine(NewCall(0, 0, 0) + "SYS 13\nLI r5, 3656\nSYS 13\nLI r5, 3657\nSYS 13\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100));
        Assert.AreEqual(0L, ToInt64(vm.Snapshot().Registers[0]));
        Assert.AreEqual(0L, ToInt64(vm.Snapshot().Registers[3]));
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Snapshot().StackFrames);
        Fault("LI r0, 0\nLI r2, 0\nLI r5, 3658\n", TernaryVmTrap.IndexOutOfBounds);
    }
    /// <summary>Verifies nonresident stack payload is a valid zero word not empty text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NonresidentStackPayloadIsAValidZeroWordNotEmptyText()
    {
        var text = Codec.Encode("\u0CD0\u0CD0\u0CD0");
        Assert.AreEqual(0L, text.Words[0]);
        var vm = Machine(Stage(text, writePayload: false) +
            "SYS 13\nLI r5, 3657\nSYS 13\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100));
        Assert.AreEqual(0, vm.Snapshot().StackFrames);
        Assert.AreEqual(3L, ToInt64(vm.Snapshot().Registers[3]));
        Assert.AreEqual(4, vm.Heap.LiveWords);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies invalid descriptors and stack spans trap before allocating behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidDescriptorsAndStackSpansTrapBeforeAllocating()
    {
        foreach (var (scalars, units) in new (long, long)[] { (-1, 0), (1, 0), (0, 1),
            (1, 3), (4_294_967_297, 4_294_967_297) })
            Fault(NewCall(scalars, units, 0), TernaryVmTrap.InvalidEncoding);
        foreach (long offset in new[] {-1L, 0L, 1L, 4_294_967_296L})
            Fault(NewCall(1, 1, offset), TernaryVmTrap.StackBounds);
        Fault("ADJSP -1\n" + NewCall(4, 4, 0), TernaryVmTrap.StackBounds);
        Fault(NewCall(0, 0, -1), TernaryVmTrap.StackBounds);

        var text = Codec.Encode("A");
        long badPadding = text.Words[0] + Utf9TCodeUnit.Radix;
        Fault($"ADJSP -1\nLI r4, {badPadding}\nSTSP r4, 0\n" +
            NewCall(1, 1, 0), TernaryVmTrap.InvalidEncoding);
        long start = Utf9TWord.Pack([Utf9TCodeUnit.Create(Utf9TControl.Start, 1)]).Value;
        Fault($"ADJSP -1\nLI r4, {start}\nSTSP r4, 0\n" +
            NewCall(1, 1, 0), TernaryVmTrap.InvalidEncoding);
    }
    /// <summary>Verifies stale wrong type and nonzero full width indices trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleWrongTypeAndNonzeroFullWidthIndicesTrap()
    {
        var text = Codec.Encode("A");
        foreach (long index in new[] {-1L, 1L, 4_294_967_296L})
            Fault(Stage(text) + $"SYS 13\nLI r2, {index}\nLI r5, 3658\n", TernaryVmTrap.IndexOutOfBounds);
        Fault(Stage(text) + "SYS 13\nLI r5, 3647\nSYS 13\nLI r5, 3657\n", TernaryVmTrap.MemoryBounds);
        Fault("LI r0, 3\nLI r5, 3646\nSYS 13\nLI r5, 3656\n", TernaryVmTrap.BufferTypeMismatch);
        Fault("LI r0, 1\nLI r5, 3656\n", TernaryVmTrap.MemoryBounds);
    }
    /// <summary>Verifies staged construction preflights physical frames before publishing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StagedConstructionPreflightsPhysicalFramesBeforePublishing()
    {
        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory,
            new ExpandedVmLayout(0, 6 * Page, ExpandedVmMemoryProfile.LogicalWords));
        for (int i = 1; i < ExpandedVmMemoryProfile.FrameCount; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, FromInt64(0));
        }
        Assert.AreEqual(1, heap.FreeFrames);
        var text = Codec.Encode(new string('A', 3 * Page));
        var before = HeapState(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.CreateStringFromStagedWords(text.ScalarCount, text.CodeUnitCount, text.Words.Length,
                i => text.Words[i], out var failed));
        Assert.AreEqual(0L, ToInt64(failed));
        Assert.AreEqual(before, HeapState(heap));
        heap.ValidateAllocationInvariants();

        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.CreateStringFromStagedWords(text.ScalarCount, text.CodeUnitCount, text.Words.Length,
            i => text.Words[i], out var reference));
        Assert.AreEqual(new ExpandedVmHandle(0, 1), ExpandedVmHandle.Unpack(reference));
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.IsNull(heap.StringAt(reference, 3 * Page - 1, out int scalar));
        Assert.AreEqual((int)'A', scalar);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies staged reader rejects malformed shape before reading behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StagedReaderRejectsMalformedShapeBeforeReading()
    {
        var heap = new ExpandedVmHeap();
        var before = HeapState(heap);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
            heap.CreateStringFromStagedWords(1, int.MaxValue, 0,
                _ => throw new InvalidOperationException("Must not read malformed shape."), out _));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
            heap.CreateStringFromStagedWords(1, 1, 1, _ => Utf9TWord.Maximum + 1, out _));
        Assert.IsNull(heap.CreateStringFromStagedWords(0, 0, 0,
            _ => throw new InvalidOperationException("Must not read empty span."), out var empty));
        Assert.AreEqual(0L, ToInt64(empty));
        Assert.AreEqual(before, HeapState(heap));
    }
    /// <summary>Verifies construct behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string Construct(string source)
    {
        var packed = Codec.Encode(source);
        return Stage(packed) + $"SYS 13\nADJSP {packed.Words.Length + 2}\n";
    }
    /// <summary>Verifies binary and slice services preserve non output registers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BinaryAndSliceServicesPreserveNonOutputRegisters()
    {
        foreach (int selector in new[] {3659, 3660, 3661})
        {
            string setup = Construct("AB😀") + "MOV r6, r0\n";
            setup += selector == 3661
                ? "LI r2, 2\nLI r3, 1\n"
                : Construct("Z") + "MOV r2, r0\nMOV r0, r6\nLI r3, 77\n";
            setup += $"LI r5, {selector}\nLI r1, 9\n";
            var vm = Machine(setup + "SYS 13\nHALT");
            int setupSteps = new TernaryVmAssembler().Assemble(setup).Words.Count;
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(setupSteps));
            var before = vm.Snapshot();
            var heapBefore = HeapState(vm.Heap);
            vm.Step();
            var after = vm.Snapshot();
            Assert.IsNull(after.Trap);
            Assert.AreEqual(before.ProgramCounter + 1, after.ProgramCounter);
            Assert.AreEqual(before.StackPointer, after.StackPointer);
            Assert.AreEqual(0L, ToInt64(after.Registers[1]));
            int output = selector == 3659 ? 3 : 0;
            for (int r = 0; r < before.Registers.Count; r++)
                if (r != output && r != 1) Assert.AreEqual(before.Registers[r], after.Registers[r]);
            if (selector == 3659)
            {
                Assert.AreEqual(-1L, ToInt64(after.Registers[3]));
                Assert.AreEqual(heapBefore, HeapState(vm.Heap));
            }
            else
            {
                var result = after.Registers[0];
                var expected = Codec.Encode(selector == 3660 ? "AB😀Z" : "😀");
                Assert.IsNull(vm.Heap.StringCount(result, out int count));
                Assert.AreEqual(expected.ScalarCount, count);
                for (int i = 0; i < count; i++)
                {
                    Assert.IsNull(vm.Heap.StringAt(result, i, out int scalar));
                    Assert.AreEqual(Codec.GetScalar(expected, i), scalar);
                }
            }
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies binary and slice faults preserve guest state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BinaryAndSliceFaultsPreserveGuestState()
    {
        // A raw allocation with a missing string marker is not a string.
        string wrong = Construct("A") + "MOV r6, r0\nLI r0, 4\nLI r5, 3646\nSYS 13\n";
        foreach (int selector in new[] {3659, 3660})
            Fault(wrong + $"MOV r2, r0\nMOV r0, r6\nLI r5, {selector}\n",
                TernaryVmTrap.BufferTypeMismatch);
        Fault(wrong + "LI r2, 0\nLI r3, 0\nLI r5, 3661\n", TernaryVmTrap.BufferTypeMismatch);
        Fault(Construct("A") + "LI r2, 4294967296\nLI r3, 0\nLI r5, 3661\n",
            TernaryVmTrap.IndexOutOfBounds);
        Fault(Construct("A") + "LI r2, 0\nLI r3, -1\nLI r5, 3661\n",
            TernaryVmTrap.IndexOutOfBounds);
    }
    /// <summary>Verifies logical exhaustion and selector gate are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalExhaustionAndSelectorGateAreAtomic()
    {
        var text = Codec.Encode("A");
        Fault($"LI r0, {Page}\nLI r5, 3646\nSYS 13\n" + Stage(text),
            TernaryVmTrap.MemoryLimitExceeded, stackLimit: 3 * Page);
        foreach (long selector in new[] {3655L, 3656L, 3657L, 3658L, 3659L, 3660L, 3661L})
            Fault($"LI r5, {selector}\n", TernaryVmTrap.InvalidSystemCall, enabled: false);
        foreach (long selector in new[] {3654L, 3662L, 4_294_970_951L})
            Fault($"LI r5, {selector}\n", TernaryVmTrap.InvalidSystemCall);
    }
}
