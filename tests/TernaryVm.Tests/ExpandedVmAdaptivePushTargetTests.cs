using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir.Text;
using Triad.Tir;
using System.Numerics;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm adaptive push target behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmAdaptivePushTargetTests
{
    /// <summary>Verifies vm compilation rejects adaptive push without opt in behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void VmCompilationRejectsAdaptivePushWithoutOptIn()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %n: ti<27> = const 1 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.push.adaptive %a,%n ret %n }");
        foreach (bool expanded in new[] { false, true })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(
                () => TernaryVmBackend.Compile(p, expandedV5: expanded)).Message, "mem.push.adaptive");
    }
    /// <summary>Verifies adaptive push lowering preserves values and supports reclamation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AdaptivePushLoweringPreservesValuesAndSupportsReclamation()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: " +
            "%z: ti<27> = const 0 %one: ti<27> = const 1 %v: ti<27> = const -42 " +
            "%a: buf<ti<27>> = mem.alloc %one mem.store %a,%z,%v " +
            "mem.push.adaptive %a,%one %old: ti<27> = mem.load %a,%z " +
            "%new: ti<27> = mem.load %a,%one %r: ti<27> = tadd.checked %old,%new ret %r }");
        Assert.AreEqual(new BigInteger(-41), new TirInterpreter().Run(p).Number);
        foreach (bool reclaim in new[] { false, true })
        {
            var artifact = TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: reclaim, enableAdaptivePush: true);
            StringAssert.Contains(artifact.Assembly, "LI r5, 3653");
            var disabled = new ExpandedVmMachine(artifact.Image);
            Assert.AreEqual(TernaryVmStopReason.Trapped, disabled.Run(10000));
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, disabled.Trap);
            var vm = new ExpandedVmMachine(artifact.Image, enableAdaptivePush: true);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
            Assert.AreEqual(-41L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(reclaim ? 0 : 1, vm.Heap.LiveCount);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies adaptive push lowering rejects legacy even with opt in behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushLoweringRejectsLegacyEvenWithOptIn()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %n: ti<27> = const 1 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.push.adaptive %a,%n ret %n }");
        Assert.ThrowsExactly<NotSupportedException>(() =>
            TernaryVmBackend.Compile(p, enableAdaptivePush: true));
    }
    /// <summary>Verifies adaptive push source compiler opt in and parity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AdaptivePushSourceCompilerOptInAndParity()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = [1,2]; a.push(3); a.push(a.pop); return a[0] + a[1] + a[2]; }";
        var ordinary = TriadCompiler.Compile(source);
        StringAssert.Contains(ordinary.TirText, "mem.concat");
        Assert.IsFalse(ordinary.TirText.Contains("mem.push.adaptive", StringComparison.Ordinal));
        var adaptive = TriadCompiler.CompileWithAdaptivePush(source);
        StringAssert.Contains(adaptive.TirText, "mem.push.adaptive");
        StringAssert.Contains(adaptive.TirText, "mem.pop");
        Assert.AreEqual(new BigInteger(6), new TirInterpreter().Run(adaptive.Validated).Number);
        foreach (bool reclaim in new[] { false, true })
        {
            var artifact = TernaryVmBackend.Compile(adaptive.Validated, expandedV5: true,
                expandedStaticReclamation: reclaim, enableAdaptivePush: true);
            var vm = new ExpandedVmMachine(artifact.Image, enableAdaptivePush: true);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(6L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies adaptive push source profiling and instruction budget parity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AdaptivePushSourceProfilingAndInstructionBudgetParity()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = [1,2]; a.push(3); a.push(4); a.push(5); return a[0] + a[4]; }";
        var p = TriadCompiler.CompileWithAdaptivePush(source).Validated;
        Assert.AreEqual(new BigInteger(6), new TirInterpreter().Run(p).Number);
        foreach (bool reclaim in new[] { false, true })
        {
            var artifact = TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: reclaim, enableAdaptivePush: true);
            var baseline = new ExpandedVmMachine(artifact.Image, enableAdaptivePush: true);
            Assert.AreEqual(TernaryVmStopReason.Halted, baseline.Run(100000));
            var profiled = new ExpandedVmMachine(artifact.Image, profileGrowth: true, enableAdaptivePush: true);
            profiled.Heap.AdaptiveMetrics = new();
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, profiled.Run(baseline.MachineSteps - 1));
            Assert.AreEqual(TernaryVmStopReason.Halted, profiled.Run(1));
            Assert.AreEqual(baseline.MachineSteps, profiled.MachineSteps);
            Assert.AreEqual(6L, TernaryVmInteger.ToInt64(profiled.Snapshot().Registers[0]));
            CollectionAssert.AreEqual(baseline.Snapshot().Registers.ToArray(), profiled.Snapshot().Registers.ToArray());
            Assert.AreEqual(baseline.Heap.LiveWords, profiled.Heap.LiveWords);
            Assert.AreEqual(baseline.Snapshot().FreeFrames, profiled.Snapshot().FreeFrames);
            var m = profiled.Heap.AdaptiveMetrics!;
            Assert.AreEqual(3L, m.Attempts);
            Assert.AreEqual(0L, m.Failures);
            Assert.AreEqual(1L, m.Triple);
            Assert.AreEqual(2L, m.SpareSuccesses);
            Assert.AreEqual(3L, m.AppendStores);
            profiled.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies adaptive push module file policy and parity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AdaptivePushModuleFilePolicyAndParity()
    {
        string directory = Path.Combine(Path.GetTempPath(), "triad-adaptive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string entry = Path.Combine(directory, "Main.triad");
            File.WriteAllText(entry, "import Numbers\nfunc main() -> ti<12> { return Numbers.value(); }");
            File.WriteAllText(Path.Combine(directory, "Numbers.triad"),
                "public func value() -> ti<12> { var a: [ti<12>] = [1,2]; a.push(3); return a[0] + a[2]; }");
            var ordinary = TriadCompiler.CompileFile(entry);
            var adaptive = TriadCompiler.CompileFileWithAdaptivePush(entry);
            Assert.IsFalse(ordinary.TirText.Contains("mem.push.adaptive", StringComparison.Ordinal));
            StringAssert.Contains(adaptive.TirText, "mem.push.adaptive");
            Assert.AreEqual(new BigInteger(4), new TirInterpreter().Run(ordinary.Validated).Number);
            Assert.AreEqual(new BigInteger(4), new TirInterpreter().Run(adaptive.Validated).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var artifact = TernaryVmBackend.Compile(adaptive.Validated, expandedV5: true,
                    expandedStaticReclamation: reclaim, enableAdaptivePush: true);
                var vm = new ExpandedVmMachine(artifact.Image, enableAdaptivePush: true);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual(4L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
                vm.Heap.ValidateAllocationInvariants();
            }
        }
        finally { Directory.Delete(directory, true); }
    }
    /// <summary>Verifies adaptive push block aliases observe relocation but copy does not behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushBlockAliasesObserveRelocationButCopyDoesNot()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: " +
            "%n: ti<27> = const 1 %z: ti<27> = const 0 %v: ti<27> = const 42 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.store %a,%z,%v " +
            "%b: buf<ti<27>> = mem.copy %a br join(%a,%a,%b) " +
            "join(%x: buf<ti<27>>,%y: buf<ti<27>>,%copy: buf<ti<27>>): " +
            "mem.push.adaptive %x,%v %new: ti<27> = mem.load %y,%n " +
            "%old: ti<27> = mem.load %copy,%z %len: ti<27> = mem.len %copy " +
            "%sum: ti<27> = tadd.checked %new,%old %r: ti<27> = tadd.checked %sum,%len ret %r }");
        Assert.AreEqual(new BigInteger(85), new TirInterpreter().Run(p).Number);
        foreach (bool reclaim in new[] { false, true })
        {
            var artifact = TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: reclaim, enableAdaptivePush: true);
            var vm = new ExpandedVmMachine(artifact.Image, enableAdaptivePush: true);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(85L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies adaptive push compiled source logical fallback behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AdaptivePushCompiledSourceLogicalFallback()
    {
        int page = ExpandedVmMemoryProfile.PageWords;
        foreach (var (capacity, reclaimedRejects, unreclaimedRejects) in new[]
        {
            (180, 1, 1),
            (200, 2, 2),
            (250, 3, 3),
            (300, 3, 3)
        })
        {
            string values = string.Join(",", Enumerable.Repeat("1", capacity));
            string source = $"func main() -> ti<12> {{ var a: [ti<12>] = [{values}]; a.push(7); return a[0] + a[{capacity}]; }}";
            var p = TriadCompiler.CompileWithAdaptivePush(source).Validated;
            Assert.AreEqual(new BigInteger(8), new TirInterpreter().Run(p).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var artifact = TernaryVmBackend.Compile(p, expandedV5: true,
                    expandedStaticReclamation: reclaim, enableAdaptivePush: true);
                int heapStart = ((artifact.Image.Words.Count + page - 1) / page) * page;
                var vm = new ExpandedVmMachine(artifact.Image, stackLimit: heapStart + 2 * page,
                    enableAdaptivePush: true);
                vm.Heap.AdaptiveMetrics = new() { CaptureLayout = true };
                var stop = vm.Run(1000000);
                var m = vm.Heap.AdaptiveMetrics!;
                int expectedRejects = reclaim
                    ? reclaimedRejects
                    : unreclaimedRejects;
                Console.WriteLine(
                    $"capacity={capacity}, reclaim={reclaim}, " +
                    $"rejects={m.LogicalRejects}, stop={stop}, " +
                    $"growths={m.GrowthSuccesses}, failures={m.Failures}");
                Console.WriteLine(m.BeforeGrowthLayout);
                Console.WriteLine($"candidates={m.Candidates}, stagingRejects={m.StagingRejects}, " +
                    $"appendRejects={m.AppendRejects}, triple={m.Triple}, double={m.Double}, " +
                    $"threeHalves={m.ThreeHalves}");
                Assert.IsNotNull(m.BeforeGrowthLayout);
                int predictedRejects = ExpandedVmHeap.AdaptiveCandidates(capacity)
                    .TakeWhile(c => c.Capacity + ExpandedVmMemoryProfile.ArrayHeaderWords >
                        m.BeforeGrowthLargestFreeExtent).Count();
                Assert.AreEqual((long)predictedRejects, m.LogicalRejects,
                    $"Extent model: capacity={capacity}, reclaim={reclaim}");
                Assert.AreEqual((long)expectedRejects, m.LogicalRejects,
                    $"capacity={capacity}, reclaim={reclaim}");
                Assert.AreEqual(1L, m.Attempts);
                if (expectedRejects == 3)
                {
                    Assert.AreEqual(TernaryVmStopReason.Trapped, stop);
                    Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
                    Assert.AreEqual(1L, m.Failures);
                }
                else
                {
                    Assert.AreEqual(TernaryVmStopReason.Halted, stop);
                    Assert.AreEqual(8L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
                    Assert.AreEqual(1L, m.GrowthSuccesses);
                    Assert.AreEqual(0L, m.Failures);
                }
                vm.Heap.ValidateAllocationInvariants();
            }
        }
    }
}
