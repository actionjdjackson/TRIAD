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
}
