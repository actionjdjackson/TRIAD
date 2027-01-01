using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm compact heap behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmCompactHeapTests
{
    private const string Init = "ADJSP -16\nLI r0, 4080\nLI r5, 2202\nSYS 13\n";
    /// <summary>Verifies call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Call(int selector) => $"LI r5, {selector}\nSYS 13\n";
    /// <summary>Verifies alloc behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Alloc(int selector = 2196) => "LI r0, 4\n" + Call(selector);
    /// <summary>Verifies replace behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Replace(int mode = 0, int offset = 0) =>
        $"LI r4, {offset}\nLI r1, {mode}\n" + Call(2199);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="limit">The limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmMachine Machine(string body, long limit = CompactHeapReference.MaximumGeneration) =>
        new(new TernaryVmAssembler().Assemble(body + "HALT\n"), compactGenerationLimit: limit);
    /// <summary>Verifies compact slots retain release and clear payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactSlotsRetainReleaseAndClearPayload()
    {
        var vm = Machine(Init + Alloc() + "MOV r6, r0\n" + Replace() +
            Call(2201) + "MOV r7, r0\nLI r4, 99\nST r4, r0, 0\nMOV r0, r6\n" +
            Replace(1, 15) + "LI r0, 0\n" + Replace() + Replace(0, 15) + Call(2193));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1000).StopReason);
        var state = vm.Snapshot(true);
        var handle = CompactHeapReference.UnpackFields(state.Registers[6]);
        Assert.AreEqual(1L, handle.Generation);
        Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(1L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.AreEqual(CompactHeapReference.PackFields(default), state.Memory[handle.Address]);
        Assert.AreEqual(CompactHeapReference.PackFields(default), state.Memory[4080]);
        Assert.AreEqual(CompactHeapReference.PackFields(default), state.Memory[4095]);
    }
    /// <summary>Verifies stale incoming does not release slot owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleIncomingDoesNotReleaseSlotOwner()
    {
        var vm = Machine(Init + Alloc() + Replace() + Alloc() + "MOV r6, r0\n" +
            Call(2198) + Alloc() + "MOV r0, r6\n" + Replace());
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Run(1000).Snapshot.Trap);
        Assert.AreEqual(8, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(1L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.AreEqual(1L, CompactHeapReference.UnpackFields(vm.Snapshot(true).Memory[4080]).Generation);
    }
    /// <summary>Verifies invalid outgoing and single owner self transfer do not mutate heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidOutgoingAndSingleOwnerSelfTransferDoNotMutateHeap()
    {
        // Numerical one has address=1, generation=0, a reserved pattern.
        var malformed = Machine(Init + "LI r0, 1\nSTSP r0, 0\n" + Alloc() + Replace(1));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, malformed.Run(1000).Snapshot.Trap);
        Assert.AreEqual(1, malformed.ManagedHeapBlocks.Single(b => b.State == HeapBlockState.Managed).References);
        var self = Machine(Init + Alloc() + Replace() + Replace());
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, self.Run(1000).Snapshot.Trap);
        Assert.AreEqual(4, self.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(0L, self.ManagedHeapDiagnostics!.Value.Reclamations);
        var borrowed = Machine(Init + Alloc() + Replace() + Replace(1) + "LI r0, 0\n" + Replace());
        Assert.AreEqual(TernaryVmStopReason.Halted, borrowed.Run(1000).StopReason);
        Assert.AreEqual(0, borrowed.ManagedHeapDiagnostics!.Value.LiveWords);
    }
    /// <summary>Verifies malformed incoming and out of range slot leave owners intact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedIncomingAndOutOfRangeSlotLeaveOwnersIntact()
    {
        var malformed = Machine(Init + Alloc() + Replace() + "LI r0, 1\n" + Replace());
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, malformed.Run(1000).Snapshot.Trap);
        Assert.AreEqual(4, malformed.ManagedHeapDiagnostics!.Value.LiveWords);
        var bounds = Machine(Init + Alloc() + Replace(0, 16));
        Assert.AreEqual(TernaryVmTrap.StackBounds, bounds.Run(1000).Snapshot.Trap);
        Assert.AreEqual(4, bounds.ManagedHeapDiagnostics!.Value.LiveWords);
    }
    /// <summary>Verifies null pinned and legacy bridge preserve ownership behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NullPinnedAndLegacyBridgePreserveOwnership()
    {
        var vm = Machine(Init + "LI r0, 0\n" + Call(2197) + Call(2198) + Call(2201) +
            Alloc(2191) + Call(2203) + Call(2197) + Call(2198) + Replace() +
            Alloc(2200) + Replace() + "LI r0, 0\n" + Replace() + Call(2193));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1000).StopReason);
        Assert.AreEqual(8, vm.ManagedHeapDiagnostics!.Value.PinnedWords);
        Assert.AreEqual(8, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(0L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
    }
    /// <summary>Verifies generation exhaustion precedes allocation mutation across abis behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GenerationExhaustionPrecedesAllocationMutationAcrossAbis()
    {
        string prefix = Init + Alloc() + Call(2198);
        foreach (string allocation in new[] { Alloc(), Alloc(2200), Alloc(2188), Alloc(2191),
            "LI r0, 42\nLI r2, 112\n" + Call(731) })
        {
            var vm = Machine(prefix + allocation, 1);
            Assert.AreEqual(TernaryVmTrap.HeapGenerationExhausted, vm.Run(1000).Snapshot.Trap);
            var d = vm.ManagedHeapDiagnostics!.Value;
            Assert.AreEqual(1L, d.Allocations);
            Assert.AreEqual(1L, d.Reclamations);
            Assert.AreEqual(0L, d.FailedAllocations);
            Assert.AreEqual(0, d.LiveWords);
            Assert.AreEqual(d.CapacityWords, d.LargestFreeBlock);
        }
        var legacy = Machine(Init.Replace("2202", "2194", StringComparison.Ordinal) +
            Alloc(2188) + Alloc(2188), 1);
        Assert.AreEqual(TernaryVmStopReason.Halted, legacy.Run(1000).StopReason);
        Assert.AreEqual(2L, legacy.ManagedHeapDiagnostics!.Value.Allocations);
    }
    /// <summary>Verifies compact mode is explicit and survives suspension behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactModeIsExplicitAndSurvivesSuspension()
    {
        var legacy = Machine(Init.Replace("2202", "2194", StringComparison.Ordinal) + Alloc());
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, legacy.Run(1000).Snapshot.Trap);
        var vm = Machine(Init + "LI r8, 2000\nloop:\n" + Alloc() + Replace() +
            "LI r0, 0\n" + Replace() + "ADDI r8, r8, -1\nBRP r8, loop\n" + Call(2193));
        TernaryVmRunResult result;
        int slices = 0;
        do { result = vm.Run(101); }
        while (result.StopReason == TernaryVmStopReason.VmInstructionLimit && ++slices < 1000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(2000L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
    }
}
