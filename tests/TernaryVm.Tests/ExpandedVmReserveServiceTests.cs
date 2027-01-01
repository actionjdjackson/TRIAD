using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm reserve service behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmReserveServiceTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const string Allocate = "LI r5, 3646\nSYS 13\n";
    private const string Free = "LI r5, 3647\nSYS 13\n";
    /// <summary>Verifies array setup behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string ArraySetup(int capacity = 1, int tag = 27, int length = 1, int value = -42) =>
        $"LI r0, {capacity + 3}\n" + Allocate + "LI r5, 3649\n" +
        $"LI r2, 0\nLI r3, {length}\nSYS 13\nLI r2, 1\nLI r3, {capacity}\nSYS 13\n" +
        $"LI r2, 2\nLI r3, {tag}\nSYS 13\nLI r2, 3\nLI r3, {value}\nSYS 13\n";
    /// <summary>Verifies ready behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="setup">The setup the scenario value supplied by this test or contract helper.</param>
    /// <param name="minimum">The minimum the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <param name="tail">The tail the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    /// <param name="profileGrowth">The profile growth the scenario value supplied by this test or contract helper.</param>
    /// <param name="enableAdaptivePush">The enable adaptive push the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Ready(string setup, long minimum, long tag = 27,
        long selector = 3651, string tail = "HALT", int budget = 0,
        int stackLimit = ExpandedVmLayout.DefaultStackLimit, bool profileGrowth = false, bool enableAdaptivePush = false)
    {
        string prefix = setup + $"LI r1, -9\nLI r2, {minimum}\nLI r3, {tag}\nLI r4, 14\n" +
            $"LI r5, {selector}\nLI r6, 16\nLI r7, 17\nLI r8, 18\n";
        var assembler = new TernaryVmAssembler();
        int steps = assembler.Assemble(prefix, 5).Words.Count;
        var image = assembler.Assemble(prefix + "SYS 13\n" + tail, 5);
        if (budget > 0)
        {
            int words = (ExpandedVmMemoryProfile.FrameCount - budget) * Page;
            var halt = assembler.Assemble("HALT", 5).Words[0];
            image = new TernaryVmImage(image.Words.Concat(
                Enumerable.Repeat(halt, words - image.Words.Count)), image.EntryPoint, 5);
        }
        var vm = new ExpandedVmMachine(image, stackLimit, profileGrowth: profileGrowth, enableAdaptivePush: enableAdaptivePush);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(steps));
        return vm;
    }
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Read(ExpandedVmMachine vm, int offset)
    {
        var h = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        return TernaryVmInteger.ToInt64(vm.Heap.Read(h, offset));
    }
    /// <summary>Verifies success behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    
    private static void Success(ExpandedVmMachine vm)
    {
        var before = vm.Snapshot();
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(1));
        var after = vm.Snapshot();
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.ProgramCounter + 1, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        var expected = before.Registers.ToArray();
        expected[1] = TernaryVmInteger.FromInt64(0);
        CollectionAssert.AreEqual(expected, after.Registers.ToArray());
        Assert.IsNull(after.Trap);
    }
    /// <summary>Verifies fault behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
    
    private static void Fault(ExpandedVmMachine vm, TernaryVmTrap trap)
    {
        var before = vm.Snapshot();
        int count = vm.Heap.LiveCount, words = vm.Heap.LiveWords;
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1));
        vm.Step(); // Terminal faults cannot retry or consume another step.
        var after = vm.Snapshot();
        Assert.AreEqual(trap, after.Trap);
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.HeapFrames, after.HeapFrames);
        Assert.AreEqual(before.HeapPages, after.HeapPages);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
        Assert.AreEqual(count, vm.Heap.LiveCount);
        Assert.AreEqual(words, vm.Heap.LiveWords);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
    }
    /// <summary>Verifies adaptive push guest service is opt in and preserves registers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushGuestServiceIsOptInAndPreservesRegisters()
    {
        Fault(Ready(ArraySetup(), 7, selector: 3653), TernaryVmTrap.InvalidSystemCall);
        var vm = Ready(ArraySetup(), 7, selector: 3653, enableAdaptivePush: true);
        Success(vm);
        Assert.AreEqual(2L, Read(vm, 0));
        Assert.AreEqual(3L, Read(vm, 1));
        Assert.AreEqual(-42L, Read(vm, 3));
        Assert.AreEqual(7L, Read(vm, 4));
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies adaptive push guest service rejects invalid handle and width behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushGuestServiceRejectsInvalidHandleAndWidth()
    {
        Fault(Ready("LI r0, 0\n", 7, selector: 3653, enableAdaptivePush: true),
            TernaryVmTrap.MemoryBounds);
        var vm = Ready(ArraySetup(), 7, tag: 28, selector: 3653, enableAdaptivePush: true);
        Fault(vm, TernaryVmTrap.BufferTypeMismatch);
        Assert.AreEqual(1L, Read(vm, 0));
        Assert.AreEqual(-42L, Read(vm, 3));
    }
    /// <summary>Verifies adaptive push guest service fixed capacity and overflow are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushGuestServiceFixedCapacityAndOverflowAreAtomic()
    {
        var full = Ready(ArraySetup(tag: -27), 7, selector: 3653, enableAdaptivePush: true);
        Fault(full, TernaryVmTrap.IndexOutOfBounds);
        Assert.AreEqual(1L, Read(full, 0));
        Assert.AreEqual(1L, Read(full, 1));
        Assert.AreEqual(-42L, Read(full, 3));
        var spare = Ready(ArraySetup(capacity: 2, tag: -27), 7, selector: 3653, enableAdaptivePush: true);
        Success(spare);
        Assert.AreEqual(2L, Read(spare, 0));
        Assert.AreEqual(2L, Read(spare, 1));
        Assert.AreEqual(7L, Read(spare, 4));
        var overflow = Ready(ArraySetup(tag: 1), 2, tag: 1, selector: 3653, enableAdaptivePush: true);
        Fault(overflow, TernaryVmTrap.ArithmeticOverflow);
        Assert.AreEqual(1L, Read(overflow, 0));
        Assert.AreEqual(-42L, Read(overflow, 3));
        full.Heap.ValidateAllocationInvariants();
        spare.Heap.ValidateAllocationInvariants();
        overflow.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies adaptive push guest service logical fallback preserves payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushGuestServiceLogicalFallbackPreservesPayload()
    {
        // One image page, one guard page, and the requested heap pages.
        // The source and replacement must coexist within one heap page.
        foreach (bool profile in new[] { false, true })
        foreach (var (capacity, expected, rejects) in new[]
        {
            (180, 540, 0), (200, 400, 1), (250, 375, 2), (300, 300, 3)
        })
        {
            var vm = Ready(ArraySetup(capacity, length: capacity), 7,
                selector: 3653, stackLimit: 3 * Page, enableAdaptivePush: true);
            if (profile) vm.Heap.AdaptiveMetrics = new();
            if (rejects == 3) Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
            else Success(vm);
            Assert.AreEqual((long)expected, Read(vm, 1));
            Assert.AreEqual((long)(capacity + (rejects == 3 ? 0 : 1)), Read(vm, 0));
            Assert.AreEqual(-42L, Read(vm, 3));
            for (int i = 1; i < capacity; i++) Assert.AreEqual(0L, Read(vm, i + 3));
            if (rejects != 3) Assert.AreEqual(7L, Read(vm, capacity + 3));
            if (vm.Heap.AdaptiveMetrics is { } m)
            {
                Assert.AreEqual((long)rejects, m.LogicalRejects);
                Assert.AreEqual(rejects == 3 ? 1L : 0L, m.Failures);
            }
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies adaptive push guest physical staging and post detach append behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushGuestPhysicalStagingAndPostDetachAppend()
    {
        int capacity = Page - 3;
        string setup = ArraySetup(capacity, length: capacity) +
            $"LI r2, {Page - 1}\nLI r3, 19\nSYS 13\n";
        foreach (bool profile in new[] { false, true })
        foreach (int budget in new[] { 1, 2 })
        {
            var vm = Ready(setup, 7, selector: 3653, budget: budget, enableAdaptivePush: true);
            if (profile) vm.Heap.AdaptiveMetrics = new();
            Assert.AreEqual(budget - 1, vm.Heap.FreeFrames);
            if (budget == 1) Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
            else Success(vm);
            Assert.AreEqual((long)(budget == 1 ? capacity : 3 * capacity), Read(vm, 1));
            Assert.AreEqual((long)(capacity + budget - 1), Read(vm, 0));
            Assert.AreEqual(-42L, Read(vm, 3));
            for (int i = 4; i < Page - 1; i++) Assert.AreEqual(0L, Read(vm, i));
            Assert.AreEqual(19L, Read(vm, Page - 1));
            if (budget == 2) Assert.AreEqual(7L, Read(vm, Page));
            Assert.AreEqual(0, vm.Heap.FreeFrames);
            if (vm.Heap.AdaptiveMetrics is { } m)
            {
                Assert.AreEqual(budget == 1 ? 3L : 0L, m.StagingRejects);
                Assert.AreEqual(budget == 1 ? 1L : 0L, m.Failures);
                Assert.AreEqual(budget == 2 ? 1L : 0L, m.Triple);
            }
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies growth metrics distinguish relocation no op and failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowthMetricsDistinguishRelocationNoOpAndFailure()
    {
        var vm = Ready(ArraySetup(), 4, profileGrowth: true);
        Success(vm);
        var metrics = vm.GrowthMetrics!;
        Assert.AreEqual(1L, metrics.Requests);
        Assert.AreEqual(1L, metrics.Relocations);
        Assert.AreEqual(0L, metrics.Failures);
        Assert.AreEqual(0L, metrics.NoOps);
        Assert.AreEqual(1L, metrics.LiveElementsRelocated);
        Assert.AreEqual(2L, metrics.PayloadWordsExamined);
        Assert.AreEqual(1L, metrics.NonzeroPayloadWordsWritten);
        Assert.AreEqual(11, metrics.PeakLogicalHeapWords);
        Assert.AreEqual(7, vm.Heap.LiveWords);
        var noop = Ready(ArraySetup(), 1, profileGrowth: true);
        Success(noop);
        Assert.AreEqual(1L, noop.GrowthMetrics!.NoOps);
        Assert.AreEqual(0L, noop.GrowthMetrics!.Relocations);
        var invalid = Ready("LI r0, 0\n", 4, profileGrowth: true);
        Fault(invalid, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(1L, invalid.GrowthMetrics!.Requests);
        Assert.AreEqual(1L, invalid.GrowthMetrics!.Failures);
        Assert.IsNull(Ready(ArraySetup(), 4).GrowthMetrics);
    }
    /// <summary>Verifies dense and sparse relocation counters match page geometry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DenseAndSparseRelocationCountersMatchPageGeometry()
    {
        foreach (bool dense in new[] { false, true })
        {
            // Two page-aligned source pages; only the first is resident in the sparse case.
            int length = 2 * Page - 3;
            string setup = ArraySetup(length, length: length);
            if (dense)
                for (int i = 1; i < length; i++)
                    setup += $"LI r2, {i + 3}\nLI r3, 1\nSYS 13\n";
            var vm = Ready(setup, 3 * Page - 3, profileGrowth: true);
            int initialFrames = ExpandedVmMemoryProfile.FrameCount - vm.Heap.FreeFrames;
            Success(vm);
            var m = vm.GrowthMetrics!;
            Assert.AreEqual(1L, m.Requests);
            Assert.AreEqual(1L, m.Relocations);
            Assert.AreEqual(0L, m.Failures);
            Assert.AreEqual(0L, m.NoOps);
            Assert.AreEqual((long)length, m.LiveElementsRelocated);
            Assert.AreEqual(2L * (dense ? length : Page - 3), m.PayloadWordsExamined);
            Assert.AreEqual(dense ? (long)length : 1L, m.NonzeroPayloadWordsWritten);
            Assert.AreEqual(5 * Page, m.PeakLogicalHeapWords);
            Assert.AreEqual(initialFrames + (dense ? 2 : 1), m.PeakAllocatedFrames);
            Assert.AreEqual(3 * Page, vm.Heap.LiveWords);
            Assert.AreEqual(dense ? 2 : 1, vm.Heap.ResidentPages);
            Assert.AreEqual(-42L, Read(vm, 3));
            Assert.AreEqual(dense ? 1L : 0L, Read(vm, 2 * Page - 1));
        }
    }
    /// <summary>Verifies failed preflight records work without committed relocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedPreflightRecordsWorkWithoutCommittedRelocation()
    {
        string setup = ArraySetup(Page - 3, length: Page - 3) +
            $"LI r2, {Page - 1}\nLI r3, 7\nSYS 13\n";
        // Source occupies exactly one page. Destination also needs only one resident page,
        // so exhaust all free frames to force rejection at the first header.
        var vm = Ready(setup, Page, budget: 1, profileGrowth: true);
        Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
        var m = vm.GrowthMetrics!;
        Assert.AreEqual(1L, m.Requests);
        Assert.AreEqual(1L, m.Failures);
        Assert.AreEqual(0L, m.NoOps);
        Assert.AreEqual(0L, m.Relocations);
        Assert.AreEqual(0L, m.LiveElementsRelocated);
        Assert.AreEqual(0L, m.PayloadWordsExamined);
        Assert.AreEqual(0L, m.NonzeroPayloadWordsWritten);
        Assert.AreEqual(2 * Page + 3, m.PeakLogicalHeapWords);
        Assert.AreEqual(ExpandedVmMemoryProfile.FrameCount, m.PeakAllocatedFrames);
        Assert.AreEqual(7L, Read(vm, Page - 1));
    }
    /// <summary>Verifies failed preflight counts examined payload before second page rejection behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedPreflightCountsExaminedPayloadBeforeSecondPageRejection()
    {
        int length = 2 * Page - 3;
        string setup = ArraySetup(length, length: length) +
            $"LI r2, {Page}\nLI r3, 7\nSYS 13\n";
        // Two resident source pages, but only one free destination frame.
        var vm = Ready(setup, 3 * Page - 3, budget: 3, profileGrowth: true);
        Assert.AreEqual(1, vm.Heap.FreeFrames);
        Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
        var m = vm.GrowthMetrics!;
        Assert.AreEqual(1L, m.Requests);
        Assert.AreEqual(1L, m.Failures);
        Assert.AreEqual(0L, m.NoOps);
        Assert.AreEqual(0L, m.Relocations);
        Assert.AreEqual(0L, m.LiveElementsRelocated);
        Assert.AreEqual((long)Page - 2, m.PayloadWordsExamined);
        Assert.AreEqual(0L, m.NonzeroPayloadWordsWritten);
        Assert.AreEqual(5 * Page, m.PeakLogicalHeapWords);
        Assert.AreEqual(ExpandedVmMemoryProfile.FrameCount - 1, m.PeakAllocatedFrames);
        Assert.AreEqual((long)length, Read(vm, 0));
        Assert.AreEqual((long)length, Read(vm, 1));
        Assert.AreEqual(-42L, Read(vm, 3));
        Assert.AreEqual(7L, Read(vm, Page));
    }
    /// <summary>Verifies growth metrics accumulate across success no op and failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowthMetricsAccumulateAcrossSuccessNoOpAndFailure()
    {
        var vm = Ready(ArraySetup(), 4, profileGrowth: true, tail:
            "LI r2, 4\nSYS 13\nLI r2, 9\nSYS 13\nLI r2, -1\nSYS 13\nHALT");
        Success(vm);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100));
        Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, vm.Snapshot().Trap);
        var m = vm.GrowthMetrics!;
        Assert.AreEqual(4L, m.Requests);
        Assert.AreEqual(1L, m.Failures);
        Assert.AreEqual(1L, m.NoOps);
        Assert.AreEqual(2L, m.Relocations);
        Assert.AreEqual(2L, m.LiveElementsRelocated);
        Assert.AreEqual(4L, m.PayloadWordsExamined);
        Assert.AreEqual(2L, m.NonzeroPayloadWordsWritten);
        Assert.AreEqual(19, m.PeakLogicalHeapWords);
        Assert.AreEqual(12, vm.Heap.LiveWords);
        Assert.AreEqual(1L, Read(vm, 0));
        Assert.AreEqual(9L, Read(vm, 1));
        Assert.AreEqual(-42L, Read(vm, 3));
    }
    /// <summary>Verifies profiling preserves guest state and counters are machine local behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProfilingPreservesGuestStateAndCountersAreMachineLocal()
    {
        var plain = Ready(ArraySetup(), 1500);
        var profiled = Ready(ArraySetup(), 1500, profileGrowth: true);
        var untouched = Ready(ArraySetup(), 1500, profileGrowth: true);
        Success(plain);
        Success(profiled);
        Assert.AreEqual(TernaryVmStopReason.Halted, plain.Run(10));
        Assert.AreEqual(TernaryVmStopReason.Halted, profiled.Run(10));
        var a = plain.Snapshot();
        var b = profiled.Snapshot();
        Assert.AreEqual(a.MachineSteps, b.MachineSteps);
        Assert.AreEqual(a.ProgramCounter, b.ProgramCounter);
        Assert.AreEqual(a.StackPointer, b.StackPointer);
        Assert.AreEqual(a.FreeFrames, b.FreeFrames);
        Assert.AreEqual(a.HeapPages, b.HeapPages);
        Assert.AreEqual(a.HeapFrames, b.HeapFrames);
        CollectionAssert.AreEqual(a.Registers.ToArray(), b.Registers.ToArray());
        Assert.AreEqual(plain.Heap.LiveWords, profiled.Heap.LiveWords);
        for (int i = 0; i < 1503; i++)
            Assert.AreEqual(Read(plain, i), Read(profiled, i));
        Assert.IsNull(plain.GrowthMetrics);
        Assert.AreEqual(1L, profiled.GrowthMetrics!.Requests);
        Assert.AreEqual(0L, untouched.GrowthMetrics!.Requests);
        Assert.AreEqual(0L, untouched.GrowthMetrics!.Relocations);
        Assert.AreEqual(4, untouched.GrowthMetrics!.PeakLogicalHeapWords);
    }
    /// <summary>Verifies stack alias can use new capacity read original data and free behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StackAliasCanUseNewCapacityReadOriginalDataAndFree()
    {
        var vm = Ready(ArraySetup() + "ADJSP -1\nSTSP r0, 0\n", 1500, tail:
            "LI r0, 0\nLDSP r0, 0\nADJSP 1\nLI r2, 1502\nLI r3, 81\nLI r5, 3649\nSYS 13\n" +
            "LI r5, 3648\nLI r3, 0\nSYS 13\nMOV r6, r3\nLI r2, 3\nSYS 13\n" + Free + "HALT");
        Success(vm);
        Assert.AreEqual(1L, Read(vm, 0));
        Assert.AreEqual(1500L, Read(vm, 1));
        Assert.AreEqual(27L, Read(vm, 2));
        Assert.AreEqual(1503, vm.Heap.LiveWords);
        Assert.AreEqual(1, vm.Heap.ResidentPages);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100));
        Assert.AreEqual(81L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[6]));
        Assert.AreEqual(-42L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[3]));
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(ExpandedVmMemoryProfile.FrameCount - 1, vm.Heap.FreeFrames);
    }
    /// <summary>Verifies fixed capacity accepts no ops and rejects growth behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedCapacityAcceptsNoOpsAndRejectsGrowth()
    {
        foreach (int minimum in new[] { 0, 1, 2 })
        {
            var vm = Ready(ArraySetup(2, -27), minimum);
            Success(vm);
            Assert.AreEqual(5, vm.Heap.LiveWords);
            Assert.AreEqual(2L, Read(vm, 1));
            Assert.AreEqual(-27L, Read(vm, 2));
            Assert.AreEqual(-42L, Read(vm, 3));
        }
        var full = Ready(ArraySetup(2, -27), 3);
        Fault(full, TernaryVmTrap.IndexOutOfBounds);
        Assert.AreEqual(2L, Read(full, 1));
        Assert.AreEqual(-42L, Read(full, 3));
    }
    /// <summary>Verifies invalid handles precede tag and size checks behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidHandlesPrecedeTagAndSizeChecks()
    {
        foreach (int raw in new[] { 0, 1, -1, 531441 })
            Fault(Ready($"LI r0, {raw}\n", -1, 0), TernaryVmTrap.MemoryBounds);
        var stale = Ready(ArraySetup() + "ADJSP -1\nSTSP r0, 0\n" + Free +
            ArraySetup() + "LDSP r0, 0\n", 4);
        Fault(stale, TernaryVmTrap.MemoryBounds);
        Assert.AreEqual(-42L, TernaryVmInteger.ToInt64(stale.Heap.Read(new ExpandedVmHandle(0, 2), 3)));
    }
    /// <summary>Verifies header validation and full width arguments cannot be bypassed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void HeaderValidationAndFullWidthArgumentsCannotBeBypassed()
    {
        Fault(Ready("LI r0, 2\n" + Allocate, 4), TernaryVmTrap.InvalidAllocationSize);
        Fault(Ready(ArraySetup(tag: 0), 0), TernaryVmTrap.BufferTypeMismatch);
        Fault(Ready(ArraySetup(length: 2), 0), TernaryVmTrap.InvalidAllocationSize);
        Fault(Ready(ArraySetup() + "LI r2, 1\nLI r3, 6\nSYS 13\n", 4), TernaryVmTrap.InvalidAllocationSize);
        foreach (long tag in new long[] { 0, -27, 28, 4294967323 })
            Fault(Ready(ArraySetup(), -1, tag), TernaryVmTrap.BufferTypeMismatch);
        Fault(Ready(ArraySetup(), -4294967295), TernaryVmTrap.InvalidAllocationSize);
        Fault(Ready(ArraySetup(), 4294967297), TernaryVmTrap.MemoryLimitExceeded);
    }
    /// <summary>Verifies logical and physical exhaustion keep original array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalAndPhysicalExhaustionKeepOriginalArray()
    {
        var logical = Ready(ArraySetup(), Page, stackLimit: 3 * Page);
        var physical = Ready(ArraySetup(Page - 3), Page, budget: 1);
        Assert.AreEqual(0, physical.Heap.FreeFrames);
        foreach (var vm in new[] { logical, physical })
        {
            long capacity = Read(vm, 1);
            Fault(vm, TernaryVmTrap.MemoryLimitExceeded);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(capacity, Read(vm, 1));
            Assert.AreEqual(27L, Read(vm, 2));
            Assert.AreEqual(-42L, Read(vm, 3));
        }
    }
    /// <summary>Verifies adjacent and truncated selectors remain invalid behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdjacentAndTruncatedSelectorsRemainInvalid()
    {
        foreach (long selector in new long[] { 3650, 3652, 4294970947 })
            Fault(Ready(ArraySetup(), 3, selector: selector), TernaryVmTrap.InvalidSystemCall);
    }
    /// <summary>Verifies float adaptive guest operands remain canonical and failures are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatAdaptiveGuestOperandsRemainCanonicalAndFailuresAreAtomic()
    {
        foreach (int tag in new[] { 30, 31 })
        {
            var format = TernaryVmFloatCodec.ReferenceFormat(tag == 30 ? 1 : 0);
            long zero = TernaryVmInteger.ToInt64(TernaryVmFloatCodec.EncodeReference(
                Triad.Float.TernaryFloat.Finite(format, 0, format.Emin)));
            long nan = TernaryVmInteger.ToInt64(TernaryVmFloatCodec.EncodeReference(Triad.Float.TernaryFloat.NaN(format)));
            string setup = ArraySetup(tag: tag).Replace("LI r3, -42", $"LI r3, {nan}");
            var disabled = Ready(setup, zero, tag, selector: 3653);
            Fault(disabled, TernaryVmTrap.InvalidSystemCall);
            // Neither raw all-zero storage nor a malformed nonzero word is a valid register operand.
            foreach (long malformed in new[] { 0L, 1L })
            {
                var bad = Ready(setup, malformed, tag, selector: 3653, enableAdaptivePush: true);
                Fault(bad, TernaryVmTrap.InvalidFloatEncoding);
                Assert.AreEqual(1L, Read(bad, 0));
                Assert.AreEqual(nan, Read(bad, 3));
            }
            var wrong = Ready(setup, zero, tag == 30 ? 31 : 30, selector: 3653, enableAdaptivePush: true);
            Fault(wrong, TernaryVmTrap.BufferTypeMismatch);
            var good = Ready(setup, zero, tag, selector: 3653, enableAdaptivePush: true);
            Success(good);
            Assert.AreEqual(2L, Read(good, 0));
            Assert.AreEqual(3L, Read(good, 1));
            Assert.AreEqual(nan, Read(good, 3));
            Assert.AreEqual(0L, Read(good, 4));
            Assert.AreEqual(zero, TernaryVmInteger.ToInt64(good.Snapshot().Registers[2]));
            good.Heap.ValidateAllocationInvariants();
            var spare = Ready(ArraySetup(capacity: 2, tag: -tag).Replace("LI r3, -42", "LI r3, 0"),
                nan, tag, selector: 3653, enableAdaptivePush: true);
            Success(spare);
            Assert.AreEqual(2L, Read(spare, 0));
            Assert.AreEqual((long)-tag, Read(spare, 2));
            Assert.AreEqual(nan, Read(spare, 4));
        }
    }
    /// <summary>Verifies float reserve guest service preserves bits and rejects reserved tags behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatReserveGuestServicePreservesBitsAndRejectsReservedTags()
    {
        foreach (int tag in new[] { 30, 31 })
        {
            var format = TernaryVmFloatCodec.ReferenceFormat(tag == 30 ? 1 : 0);
            long infinity = TernaryVmInteger.ToInt64(TernaryVmFloatCodec.EncodeReference(
                Triad.Float.TernaryFloat.NegativeInfinity(format)));
            string setup = ArraySetup(tag: tag).Replace("LI r3, -42", $"LI r3, {infinity}");
            var vm = Ready(setup, 4, tag, profileGrowth: true);
            Success(vm);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(4L, Read(vm, 1));
            Assert.AreEqual((long)tag, Read(vm, 2));
            Assert.AreEqual(infinity, Read(vm, 3));
            Assert.AreEqual(0L, Read(vm, 4));
            vm.Heap.ValidateAllocationInvariants();
        }
        Fault(Ready(ArraySetup(tag: 32), 4, 32), TernaryVmTrap.BufferTypeMismatch);
        Fault(Ready(ArraySetup(tag: 32), 0, 32, selector: 3653, enableAdaptivePush: true),
            TernaryVmTrap.BufferTypeMismatch);
    }
    /// <summary>Verifies char adaptive guest service validates before relocation and preserves registers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CharAdaptiveGuestServiceValidatesBeforeRelocationAndPreservesRegisters()
    {
        const int tag = ExpandedVmMemoryProfile.CharArrayTag;
        string setup = ArraySetup(tag: tag, value: 0x10FFFF);
        Fault(Ready(setup, 0, tag, selector: 3653), TernaryVmTrap.InvalidSystemCall);
        foreach (long bad in new long[] { -1, 0xD800, 0xDFFF, 0x110000, 4294967296 })
        {
            var vm = Ready(setup, bad, tag, selector: 3653, enableAdaptivePush: true);
            vm.Heap.AdaptiveMetrics = new();
            Fault(vm, TernaryVmTrap.InvalidEncoding);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(1L, Read(vm, 1));
            Assert.AreEqual(0x10FFFFL, Read(vm, 3));
            Assert.AreEqual(0L, vm.Heap.AdaptiveMetrics!.Candidates);
            vm.Heap.ValidateAllocationInvariants();
        }
        foreach (int scalar in new[] { 0, 0xD7FF, 0xE000, 0x1F600, 0x10FFFF })
        {
            var vm = Ready(setup, scalar, tag, selector: 3653, enableAdaptivePush: true);
            Success(vm);
            Assert.AreEqual(2L, Read(vm, 0));
            Assert.AreEqual(3L, Read(vm, 1));
            Assert.AreEqual(0x10FFFFL, Read(vm, 3));
            Assert.AreEqual((long)scalar, Read(vm, 4));
            vm.Heap.ValidateAllocationInvariants();
        }
        var fixedFull = Ready(ArraySetup(tag: -tag, value: 65), 0, tag, selector: 3653, enableAdaptivePush: true);
        Fault(fixedFull, TernaryVmTrap.IndexOutOfBounds);
        Assert.AreEqual(65L, Read(fixedFull, 3));
        var reserve = Ready(setup, 4, tag);
        Success(reserve);
        Assert.AreEqual(4L, Read(reserve, 1));
        Assert.AreEqual(0x10FFFFL, Read(reserve, 3));
        reserve.Heap.ValidateAllocationInvariants();
        Fault(Ready(ArraySetup(tag: tag + 1, value: 65), 4, tag + 1), TernaryVmTrap.BufferTypeMismatch);
    }

}
