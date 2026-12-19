using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir.Text;
using Triad.Tir;
using System.Numerics;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmAdaptivePushTargetTests
{
    [TestMethod]
    public void VmCompilationRejectsAdaptivePushWithoutOptIn()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %n: ti<27> = const 1 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.push.adaptive %a,%n ret %n }");
        foreach (bool expanded in new[] { false, true })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(
                () => TernaryVmBackend.Compile(p, expandedV5: expanded)).Message, "mem.push.adaptive");
    }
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

    [TestMethod]
    public void AdaptivePushLoweringRejectsLegacyEvenWithOptIn()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %n: ti<27> = const 1 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.push.adaptive %a,%n ret %n }");
        Assert.ThrowsExactly<NotSupportedException>(() =>
            TernaryVmBackend.Compile(p, enableAdaptivePush: true));
    }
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
}
