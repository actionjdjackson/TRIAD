using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm static reclamation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStaticReclamationTests
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmMachine Run(ValidatedProgram p, bool reclaim)
    {
        var expected = new TirInterpreter().Run(p, 10000);
        var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
            expandedStaticReclamation: reclaim).Image);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
        Assert.AreEqual(expected.Number, new BigInteger(TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0])));
        return vm;
    }
    /// <summary>Verifies copies and unused arrays are released after results are stored behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CopiesAndUnusedArraysAreReleasedAfterResultsAreStored()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: " +
            "%n: ti<27> = const 730 %i: ti<27> = const 729 %v: ti<27> = const 42 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.store %a,%i,%v " +
            "%b: buf<ti<27>> = mem.copy %a %r: ti<27> = mem.load %b,%i " +
            "%unused: buf<trit> = mem.alloc %n ret %r }");
        var retained = Run(p, false);
        var released = Run(p, true);
        Assert.AreEqual(3, retained.Heap.LiveCount);
        Assert.AreEqual(0, released.Heap.LiveCount);
        Assert.AreEqual(0, released.Heap.LiveWords);
        Assert.AreEqual(0, released.Heap.ResidentPages);
        Assert.AreEqual(0, released.Heap.MappedPages);
        Assert.IsGreaterThan(retained.Heap.FreeFrames, released.Heap.FreeFrames);
    }
    /// <summary>Verifies loop temporaries are released but carried aliases remain live behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopTemporariesAreReleasedButCarriedAliasesRemainLive()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: " +
            "%n: ti<27> = const 730 %i: ti<27> = const 729 %z: ti<27> = const 0 " +
            "%one: ti<27> = const 1 %v: ti<27> = const 42 %visits: ti<27> = const 20 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.store %a,%i,%v br loop(%a,%visits) " +
            "loop(%x: buf<ti<27>>,%left: ti<27>): %c: trit = tcmp3 %left,%z switch3 %c,done,done,body " +
            "body: %tmp: buf<ti<27>> = mem.alloc %n mem.store %tmp,%i,%v " +
            "%next: ti<27> = tsub.checked %left,%one br loop(%x,%next) " +
            "done: %r: ti<27> = mem.load %x,%i ret %r }");
        var retained = Run(p, false);
        var released = Run(p, true);
        Assert.AreEqual(21, retained.Heap.LiveCount);
        Assert.AreEqual(1, released.Heap.LiveCount);
        Assert.AreEqual(733, released.Heap.LiveWords);
        Assert.AreEqual(42L, TernaryVmInteger.ToInt64(released.Heap.Read(new ExpandedVmHandle(0, 1), 732)));
        Assert.IsGreaterThan(retained.Heap.FreeFrames, released.Heap.FreeFrames);
    }
    /// <summary>Verifies static policy requires expanded profile and default is unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaticPolicyRequiresExpandedProfileAndDefaultIsUnchanged()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %n: ti<27> = const 1 ret %n }");
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p, expandedStaticReclamation: true));
        Assert.AreEqual(TernaryVmBackend.Compile(p, expandedV5: true).Assembly,
            TernaryVmBackend.Compile(p, expandedV5: true, expandedStaticReclamation: false).Assembly);
    }
}
