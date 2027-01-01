using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains legacy memory access behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class LegacyMemoryAccessTests
{
    /// <summary>Verifies final word is accessible and one past is atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FinalWordIsAccessibleAndOnePastIsAtomic()
    {
        foreach (string denied in new[] { "LD r2, r1, 1", "ST r0, r1, 1" })
        {
            var image = new TernaryVmAssembler().Assemble(
                "LI r0, 42\nLI r1, 4095\nST r0, r1, 0\nLD r2, r1, 0\n" + denied + "\nHALT");
            var vm = new TernaryVmMachine(image, enableProfiling: true);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(4).StopReason);
            var before = vm.Snapshot(true);
            Assert.AreEqual(42L, TernaryVmInteger.ToInt64(before.Memory[4095]));
            Assert.AreEqual(42L, TernaryVmInteger.ToInt64(before.Registers[2]));
            var after = vm.Step();
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, after.Trap);
            Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
            CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
            CollectionAssert.AreEqual(before.Memory.ToArray(), vm.Snapshot(true).Memory.ToArray());
            var w = vm.Profile!.Work;
            Assert.AreEqual(5L, w.FetchWords);
            Assert.AreEqual(1L, w.GuestReadWords);
            Assert.AreEqual(1L, w.GuestWriteWords);
        }
    }
    /// <summary>Verifies invalid fetch charges attempt without reading ram behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidFetchChargesAttemptWithoutReadingRam()
    {
        var vm = new TernaryVmMachine(new TernaryVmAssembler().Assemble("LI r1, 1"), enableProfiling: true);
        var result = vm.Run(2);
        Assert.AreEqual(TernaryVmTrap.InvalidProgramCounter, result.Snapshot.Trap);
        Assert.AreEqual(2L, result.Snapshot.MachineSteps);
        var p = vm.Profile!;
        Assert.AreEqual(1L, p.FetchFaults);
        Assert.AreEqual(1L, p.Work.TotalReadWords);
        Assert.AreEqual(0L, p.DecodeFaults);
    }
    /// <summary>Verifies managed denials preserve payload and ownership behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ManagedDenialsPreservePayloadAndOwnership()
    {
        const string init = "ADJSP -1\nLI r0, 4095\nLI r5, 2194\nSYS 13\n" +
            "LI r0, 3\nLI r5, 2188\nSYS 13\nLI r1, 1\nLI r4, 0\nLI r5, 2195\nLI r6, 0\nLI r7, 71\n";
        foreach (bool packed in new[] { false, true })
        foreach (bool profile in new[] { false, true })
        foreach (var (op, trap) in new[]
        {
            ("SYS 13", TernaryVmTrap.StackBounds), // Pair at 4095 would straddle the end.
            ("ADJSP -1", TernaryVmTrap.StackBounds),
            ("ST r7, r6, 0", TernaryVmTrap.MemoryBounds),
            ("LD r7, r0, 3", TernaryVmTrap.MemoryBounds), // First free heap word.
            ("ST r7, r0, 3", TernaryVmTrap.MemoryBounds)
        })
        {
            var image = new TernaryVmAssembler().Assemble(init + op + "\nHALT");
            var vm = new TernaryVmMachine(image, enableProfiling: profile, usePackedAllocator: packed);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(image.Words.Count - 2).StopReason);
            var before = vm.Snapshot(true);
            var owners = vm.ManagedHeapBlocks.ToArray();
            var prior = vm.Profile?.Work;
            vm.Step();
            var after = vm.Snapshot(true);
            Assert.AreEqual(trap, after.Trap, op);
            Assert.AreEqual(before.StackPointer, after.StackPointer);
            Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
            CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
            CollectionAssert.AreEqual(before.Memory.ToArray(), after.Memory.ToArray());
            CollectionAssert.AreEqual(owners, vm.ManagedHeapBlocks.ToArray());
            if (prior is not null)
            {
                var work = vm.Profile!.Work;
                Assert.AreEqual(prior.TotalReadWords + 1, work.TotalReadWords);
                Assert.AreEqual(prior.TotalWriteWords, work.TotalWriteWords);
            }
        }
    }
    /// <summary>Verifies oversized compact copy fails before allocating or writing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OversizedCompactCopyFailsBeforeAllocatingOrWriting()
    {
        // Corrupt only the length in the live allocation. Its last requested word is outside the block.
        const string source = "ADJSP -16\nLI r0, 4080\nLI r5, 2202\nSYS 13\nLI r0, 2\nLI r2, 112\n" +
            "LI r5, 1459\nSYS 13\nLI r6, BASE\nLI r7, 3\nST r7, r6, 0\nLI r2, 112\nLI r5, 1460\nSYS 13\nHALT";
        var assembler = new TernaryVmAssembler();
        int start = assembler.Assemble(source.Replace("BASE", "0")).Words.Count;
        var image = assembler.Assemble(source.Replace("BASE", start.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.HasCount(start, image.Words);
        foreach (bool packed in new[] { false, true })
        {
            var vm = new TernaryVmMachine(image, enableProfiling: true, usePackedAllocator: packed);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(start - 2).StopReason);
            var before = vm.Snapshot(true);
            var owners = vm.ManagedHeapBlocks.ToArray();
            Assert.AreEqual(3L, TernaryVmInteger.ToInt64(before.Memory[start]));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Step().Trap);
            CollectionAssert.AreEqual(before.Memory.ToArray(), vm.Snapshot(true).Memory.ToArray());
            CollectionAssert.AreEqual(before.Registers.ToArray(), vm.Snapshot().Registers.ToArray());
            CollectionAssert.AreEqual(owners, vm.ManagedHeapBlocks.ToArray());
            var w = vm.Profile!.Work;
            Assert.AreEqual(1L, w.AllocatorAllocateCalls);
            Assert.AreEqual(0L, w.CopyPayloadWords);
        }
    }
    /// <summary>Verifies internal bulk operations validate entire range before mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InternalBulkOperationsValidateEntireRangeBeforeMutation()
    {
        var counters = new TernaryVmProfileCounters();
        var zero = TernaryVmInteger.FromInt64(0);
        var ram = new LegacyVmMemory(new TernaryVmAssembler().Assemble("HALT"), zero, counters);
        var one = TernaryVmInteger.FromInt64(1);
        ram.WritePayload(4093, new[] { one, zero, one });
        var before = ram.Snapshot();
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ram.CopyPayload(4093, 4095, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ram.CopyPayload(4095, 4093, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ram.WritePayload(4095, new[] { zero, one }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ram.InitializeWords(4095, 2, zero));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ram.ReclaimWords(4095, 2, zero));
        CollectionAssert.AreEqual(before.ToArray(), ram.Snapshot().ToArray());
        Assert.AreEqual(0L, counters.MonitorReadWords);
        Assert.AreEqual(3L, counters.MonitorWriteWords);
        Assert.AreEqual(0L, counters.CopyPayloadWords);
        ram.CopyPayload(4096, 4096, 0);
        ram.CopyPayload(4093, 4094, 2);
        var after = ram.Snapshot();
        Assert.AreEqual(one, after[4094]);
        Assert.AreEqual(zero, after[4095]);
        Assert.AreEqual(one, before[4095]);
        Assert.AreEqual(2L, counters.CopyPayloadWords);
        Assert.AreEqual(2L, counters.MonitorReadWords);
        Assert.AreEqual(5L, counters.MonitorWriteWords);
    }
}
