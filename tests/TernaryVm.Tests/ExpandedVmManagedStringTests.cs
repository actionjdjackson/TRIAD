using System.Text;
using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmManagedStringTests
{
    private static readonly Utf9TEncoding Codec = Utf9TEncoding.Instance;
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static TritNumber Zero => FromInt64(0);

    private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);

    private static TritNumber Create(ExpandedVmHeap heap, string source)
    {
        Assert.IsNull(heap.CreateString(Codec.Encode(source), out var reference));
        return reference;
    }

    private static long Owners(ExpandedVmHeap heap, TritNumber reference) =>
        ToInt64(heap.Read(ExpandedVmHandle.Unpack(reference), 0));

    private static void ExactText(ExpandedVmHeap heap, TritNumber reference, string expected, long owners = 1)
    {
        var packed = Codec.Encode(expected);
        Assert.IsNull(heap.ValidateStringReference(reference));
        Assert.IsNull(heap.StringCount(reference, out int count));
        Assert.AreEqual(packed.ScalarCount, count);
        if (expected.Length == 0)
        {
            Assert.AreEqual(0L, ToInt64(reference));
            return;
        }
        Assert.IsTrue(heap.TryGetLiveHandle(reference, out var handle, out int words));
        Assert.IsTrue(heap.IsManagedString(handle));
        Assert.AreEqual(4 + packed.Words.Length, words);
        Assert.AreEqual(owners, Owners(heap, reference));
        Assert.AreEqual((long)packed.ScalarCount, ToInt64(heap.Read(handle, 1)));
        Assert.AreEqual((long)packed.CodeUnitCount, ToInt64(heap.Read(handle, 2)));
        Assert.AreEqual((long)ExpandedVmMemoryProfile.StringObjectTag, ToInt64(heap.Read(handle, 3)));
        for (int w = 0; w < packed.Words.Length; w++)
            Assert.AreEqual(packed.Words[w], ToInt64(heap.Read(handle, w + 4)));
    }

    [TestMethod]
    public void ManagedLayoutAndAllTypedStringOperationsUseAdjustedOffsets()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var a = Create(heap, "AB😀");
        var b = Create(heap, "\u0CD0Z");
        ExactText(heap, a, "AB😀");
        ExactText(heap, b, "\u0CD0Z");
        Assert.IsNull(heap.StringAt(a, 2, out int scalar));
        Assert.AreEqual(0x1F600, scalar);
        Assert.IsNull(heap.StringCompare(a, b, out int cmp));
        Assert.AreEqual(-1, cmp);
        Assert.IsNull(heap.StringConcat(a, b, out var concat));
        ExactText(heap, concat, "AB😀\u0CD0Z");
        Assert.IsNull(heap.StringSlice(concat, 2, 2, out var slice));
        ExactText(heap, slice, "😀\u0CD0");
        Assert.IsNull(heap.CopyManagedString(slice, out var copy));
        Assert.AreNotEqual(slice, copy);
        ExactText(heap, copy, "😀\u0CD0");
        ExactText(heap, slice, "😀\u0CD0");
        foreach (var reference in new[] { a, b, concat, slice, copy })
            Assert.IsNull(heap.StringReference(reference, -1));
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void SharingRetainsAndFinalReleaseInvalidatesTheHandle()
    {
        var heap = new ExpandedVmHeap(0, Page, 1, 3, enableStringOwnership: true);
        var reference = Create(heap, "A");
        var alias = reference;
        var before = State(heap);
        Assert.IsNull(heap.StringReference(reference, 1));
        Assert.IsNull(heap.StringReference(alias, 1));
        ExactText(heap, reference, "A", 3);
        Assert.IsNull(heap.StringReference(reference, 0));
        Assert.AreEqual(before, State(heap));
        Assert.IsNull(heap.StringReference(alias, -1));
        Assert.IsNull(heap.StringReference(reference, -1));
        ExactText(heap, alias, "A");
        Assert.IsFalse(heap.TryRelease(alias)); // Raw free cannot bypass ownership.
        Assert.IsNull(heap.StringReference(reference, -1));
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.ResidentPages);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringReference(alias, -1));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ValidateStringReference(alias));

        var next = Create(heap, "B");
        Assert.AreEqual(new ExpandedVmHandle(0, 2), ExpandedVmHandle.Unpack(next));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringReference(alias, 1));
        ExactText(heap, next, "B");
        heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void RepeatedLeafLifetimesReuseOneFrameAndIdentifier()
    {
        var heap = new ExpandedVmHeap(0, Page, 1, 256, enableStringOwnership: true);
        var emptyState = State(heap);
        string text = new('A', 3 * (Page - 4));
        for (int generation = 1; generation <= 128; generation++)
        {
            var reference = Create(heap, text);
            Assert.AreEqual(new ExpandedVmHandle(0, generation), ExpandedVmHandle.Unpack(reference));
            Assert.AreEqual(Page, heap.LiveWords);
            Assert.AreEqual(1, heap.ResidentPages);
            Assert.IsNull(heap.StringReference(reference, 1));
            Assert.IsNull(heap.StringReference(reference, -1));
            Assert.IsNull(heap.StringReference(reference, -1));
            Assert.AreEqual(emptyState, State(heap));
        }
        heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void NullAndIndependentCopiesHaveNoHiddenOwners()
    {
        var heap = new ExpandedVmHeap(0, Page, 2, 5, enableStringOwnership: true);
        var before = State(heap);
        foreach (long delta in new[] {-1L, 0L, 1L})
            Assert.IsNull(heap.StringReference(Zero, delta));
        Assert.IsNull(heap.CopyManagedString(Zero, out var empty));
        Assert.AreEqual(0L, ToInt64(empty));
        Assert.AreEqual(before, State(heap));

        var source = Create(heap, "A😀");
        Assert.IsNull(heap.StringReference(source, 1));
        Assert.IsNull(heap.CopyManagedString(source, out var copy));
        ExactText(heap, source, "A😀", 2);
        ExactText(heap, copy, "A😀");
        Assert.IsNull(heap.StringReference(copy, -1));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringCount(copy, out _));
        ExactText(heap, source, "A😀", 2);
        heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void MalformedCountsForgedKindsAndOverflowFailAtomically()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        var reference = Create(heap, "A");
        var h = ExpandedVmHandle.Unpack(reference);
        Assert.IsTrue(heap.TryAllocate(5, out var raw));
        // A perfect-looking managed-string extent is still raw.
        heap.Write(raw, 0, FromInt64(1));
        heap.Write(raw, 1, FromInt64(1));
        heap.Write(raw, 2, FromInt64(1));
        heap.Write(raw, 3, FromInt64(ExpandedVmMemoryProfile.StringObjectTag));
        heap.Write(raw, 4, FromInt64(Codec.Encode("A").Words[0]));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.StringReference(raw.Pack(), 1));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.StringCount(raw.Pack(), out _));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.CopyManagedString(raw.Pack(), out _));
        foreach (long invalid in new[] {-2L, 2L, 4_294_967_296L})
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, heap.StringReference(Zero, invalid));
        foreach (long corrupt in new[] {0L, -1L})
        {
            heap.Write(h, 0, FromInt64(corrupt));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.StringReference(reference, 1));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.StringReference(reference, -1));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.StringReference(reference, 0));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.StringAt(reference, 0, out _));
            Assert.AreEqual(corrupt, Owners(heap, reference));
            Assert.AreEqual(before, State(heap));
        }
        long max = ExpandedVmOwnershipWord.MaximumCount;
        heap.Write(h, 0, FromInt64(max));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.StringReference(reference, 1));
        Assert.AreEqual(max, Owners(heap, reference));
        Assert.AreEqual(before, State(heap));
        heap.Write(h, 0, FromInt64(1));
        // HREF validates ownership and descriptor, HSTRCHECK validates payload.
        heap.Write(h, 4, FromInt64(Codec.Encode("AB").Words[0]));
        Assert.IsNull(heap.StringReference(reference, 0));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ValidateStringReference(reference));
        Assert.IsNull(heap.StringReference(reference, -1));
        Assert.IsTrue(heap.TryRelease(raw.Pack()));
        heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void AllocationPreflightIncludesTheExtraOwnershipWordAtPageBoundary()
    {
        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 6 * Page,
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
        for (int i = 1; i < ExpandedVmMemoryProfile.FrameCount; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        // Old 3-word header fits the last 3 cells; a managed header crosses
        // the boundary even when the following payload is all-zero.
        Assert.IsTrue(heap.TryAllocate(Page - 3, out var raw));
        var packed = Codec.Encode("\u0CD0\u0CD0\u0CD0");
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CreateString(packed, out var failed));
        Assert.AreEqual(0L, ToInt64(failed));
        Assert.AreEqual(before, State(heap));
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.CreateString(packed, out var reference));
        Assert.AreEqual(new ExpandedVmHandle(1, 1), ExpandedVmHandle.Unpack(reference));
        ExactText(heap, reference, "\u0CD0\u0CD0\u0CD0");
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.IsNull(heap.StringReference(reference, -1));
        Assert.AreEqual(1, heap.ResidentPages); // Raw extent shares first page.
        heap.Release(raw);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void CopyExhaustionDoesNotChangeSourceOrConsumeAnIdentifier()
    {
        foreach (var heap in new[] {
            new ExpandedVmHeap(0, 9, 2, 2, enableStringOwnership: true),
            new ExpandedVmHeap(0, Page, 1, 2, enableStringOwnership: true) })
        {
            var reference = Create(heap, "A");
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CopyManagedString(reference, out var failed));
            Assert.AreEqual(0L, ToInt64(failed));
            Assert.AreEqual(before, State(heap));
            ExactText(heap, reference, "A");
            Assert.IsNull(heap.StringReference(reference, -1));
            var next = Create(heap, "B");
            Assert.AreEqual(new ExpandedVmHandle(0, 2), ExpandedVmHandle.Unpack(next));
            heap.ValidateAllocationInvariants();
        }
    }

    private static ExpandedVmMachine Machine(string source, bool owned = true) =>
        new(new TernaryVmImage(new TernaryVmAssembler().Assemble(source).Words, version: 5),
            enableAdaptivePush: true, enableStringServices: true, enableStringOwnership: owned);

    private static string Construct(string source)
    {
        var packed = Codec.Encode(source);
        var code = new StringBuilder();
        code.AppendLine($"ADJSP -{packed.Words.Length}");
        for (int i = 0; i < packed.Words.Length; i++)
        {
            code.AppendLine($"LI r4, {packed.Words[i]}");
            code.AppendLine($"STSP r4, {i}");
        }
        code.AppendLine($"LI r0, {packed.ScalarCount}\nLI r2, {packed.CodeUnitCount}\nLI r3, 0\nLI r5, 3655\nSYS 13");
        code.AppendLine($"ADJSP {packed.Words.Length}");
        return code.ToString();
    }

    private static void GuestFault(string setup, TernaryVmTrap expected, bool owned = true)
    {
        var vm = Machine(setup + "SYS 13\nHALT", owned);
        int steps = new TernaryVmAssembler().Assemble(setup).Words.Count;
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(steps));
        var before = vm.Snapshot();
        var heapBefore = State(vm.Heap);
        vm.Step();
        vm.Step();
        var after = vm.Snapshot();
        Assert.AreEqual(expected, after.Trap);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        Assert.AreEqual(heapBefore, State(vm.Heap));
        vm.Heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void GuestCopyAndRetainReleasePreserveRegistersAndReclaim()
    {
        foreach (int selector in new[] {3662, 3663})
        {
            string setup = Construct("AB😀") + $"MOV r6, r0\nLI r2, 1\nLI r3, 17\nLI r1, 7\nLI r5, {selector}\n";
            var vm = Machine(setup + "SYS 13\nHALT");
            int steps = new TernaryVmAssembler().Assemble(setup).Words.Count;
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(steps));
            var before = vm.Snapshot();
            vm.Step();
            var after = vm.Snapshot();
            Assert.IsNull(after.Trap);
            Assert.AreEqual(before.ProgramCounter + 1, after.ProgramCounter);
            Assert.AreEqual(before.StackPointer, after.StackPointer);
            Assert.AreEqual(0L, ToInt64(after.Registers[1]));
            for (int r = 0; r < before.Registers.Count; r++)
                if (r != 1 && !(r == 0 && selector == 3662))
                    Assert.AreEqual(before.Registers[r], after.Registers[r]);
            var source = before.Registers[0];
            if (selector == 3662)
            {
                Assert.AreNotEqual(source, after.Registers[0]);
                ExactText(vm.Heap, after.Registers[0], "AB😀");
                ExactText(vm.Heap, source, "AB😀");
            }
            else ExactText(vm.Heap, source, "AB😀", 2);
        }
        var release = Machine(Construct("A") +
            "LI r2, 1\nLI r5, 3663\nSYS 13\nLI r2, -1\nSYS 13\nSYS 13\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, release.Run(10000));
        Assert.AreEqual(0, release.Heap.LiveCount);
        Assert.AreEqual(0, release.Heap.ResidentPages);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, release.Heap.ValidateStringReference(release.Snapshot().Registers[0]));
    }

    [TestMethod]
    public void RawOperationsCannotBypassManagedKindOrRelease()
    {
        foreach (int selector in new[] {3647, 3648, 3649, 3651, 3653})
            GuestFault(Construct("AB") + $"LI r2, 0\nLI r3, 2\nLI r5, {selector}\n",
                TernaryVmTrap.BufferTypeMismatch);
        GuestFault("LI r0, 5\nLI r5, 3646\nSYS 13\nLI r2, 1\nLI r5, 3663\n",
            TernaryVmTrap.BufferTypeMismatch);
        GuestFault(Construct("A") + "LI r2, -1\nLI r5, 3663\nSYS 13\n",
            TernaryVmTrap.MemoryBounds);
        GuestFault(Construct("A") + "LI r2, 4294967296\nLI r5, 3663\n",
            TernaryVmTrap.InvalidSystemCall);
        // Raw extents remain compatible even in the new profile.
        var raw = Machine("LI r0, 1\nLI r5, 3646\nSYS 13\nLI r2, 0\nLI r3, 7\nLI r5, 3649\nSYS 13\n" +
            "LI r5, 3648\nSYS 13\nMOV r6, r3\nLI r5, 3647\nSYS 13\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, raw.Run(1000));
        Assert.AreEqual(7L, ToInt64(raw.Snapshot().Registers[6]));
        Assert.AreEqual(0, raw.Heap.LiveCount);
    }

    [TestMethod]
    public void OptInGatePreservesOldStringLayoutAndSelectors()
    {
        foreach (int selector in new[] {3662, 3663})
            GuestFault($"LI r5, {selector}\n", TernaryVmTrap.InvalidSystemCall, owned: false);
        var unowned = Machine(Construct("A") + "HALT", owned: false);
        Assert.AreEqual(TernaryVmStopReason.Halted, unowned.Run(1000));
        var reference = unowned.Snapshot().Registers[0];
        Assert.IsTrue(unowned.Heap.TryGetLiveHandle(reference, out var handle, out int words));
        Assert.AreEqual(4, words);
        Assert.IsFalse(unowned.Heap.IsManagedString(handle));
        Assert.AreEqual((long)ExpandedVmMemoryProfile.StringObjectTag, ToInt64(unowned.Heap.Read(handle, 2)));
        var image = new TernaryVmImage(new TernaryVmAssembler().Assemble("HALT").Words, version: 5);
        Assert.ThrowsExactly<ArgumentException>(() => new ExpandedVmMachine(image, enableStringOwnership: true));
    }
}
