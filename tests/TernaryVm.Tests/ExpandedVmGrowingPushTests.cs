using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmGrowingPushTests
{
    // Prototype lowering: policy is explicit, not a language or ABI default.
    private static ValidatedProgram Program(int numerator, int denominator, int initial, int count, bool fixedArray = false)
    {
        string alloc = fixedArray ? "mem.alloc.fixed %initial,%initial" : "mem.alloc %initial";
        return TirParser.ParseAndValidate($$"""
            func @f() -> ti<27> {
            entry:
                %z: ti<27> = const 0
                %one: ti<27> = const 1
                %initial: ti<27> = const {{initial}}
                %count: ti<27> = const {{count}}
                %num: ti<27> = const {{numerator}}
                %den: ti<27> = const {{denominator}}
                %max: ti<27> = const {{ExpandedVmMemoryProfile.LogicalWords - 3}}
                %a: buf<ti<27>> = {{alloc}}
                br loop(%z)
            loop(%i: ti<27>):
                %remaining: trit = tcmp3 %i,%count
                switch3 %remaining,check,done,done
            check:
                %len: ti<27> = mem.len %a
                %cap: ti<27> = mem.capacity %a
                %space: trit = tcmp3 %len,%cap
                switch3 %space,append,grow,grow
            grow:
                %empty: trit = tcmp3 %cap,%z
                switch3 %empty,first,first,scale
            first:
                br reserve(%one)
            scale:
                %product: ti<27> = tmul.checked %cap,%num
                %adjust: ti<27> = tsub.checked %den,%one
                %rounded: ti<27> = tadd.checked %product,%adjust
                %candidate: ti<27> = tdiv.checked %rounded,%den
                %limit: trit = tcmp3 %candidate,%max
                switch3 %limit,unclamped,unclamped,clamped
            unclamped:
                br reserve(%candidate)
            clamped:
                br reserve(%max)
            reserve(%minimum: ti<27>):
                mem.reserve %a,%minimum
                br append
            append:
                mem.push.inplace %a,%i
                %next: ti<27> = tadd.checked %i,%one
                br loop(%next)
            done:
                %result: ti<27> = mem.capacity %a
                ret %result
            }
            """);
    }

    [TestMethod]
    public void ExplicitPoliciesAgreeAcrossExecutionTargets()
    {
        foreach (var (num, den, expected) in new[] { (3, 2, 12), (2, 1, 16), (3, 1, 27) })
        {
            var p = Program(num, den, 0, 10);
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(p).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual((long)expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
                if (!reclaim)
                {
                    var handle = new ExpandedVmHandle(0, 1);
                    Assert.AreEqual(10L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 0)));
                    for (int i = 0; i < 10; i++)
                        Assert.AreEqual((long)i, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, i + 3)));
                }
            }
        }
    }

    [TestMethod]
    public void FullFixedArrayRejectsGrowth()
    {
        var p = Program(3, 1, 1, 1, fixedArray: true);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p)).Code);
        var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
    }
}
