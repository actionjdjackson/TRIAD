using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm static reclamation stress behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStaticReclamationStressTests
{
    private const int Visits = 128;
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const int Frames = ExpandedVmMemoryProfile.FrameCount;
    /// <summary>Verifies churn behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // The checksum observes both the fresh zero and the final write of every lifetime.
    private static ValidatedProgram Churn(int length) => TirParser.ParseAndValidate($$"""
        func @f() -> ti<27> {
        entry:
            %n: ti<27> = const {{length}}
            %i: ti<27> = const {{length - 1}}
            %z: ti<27> = const 0
            %one: ti<27> = const 1
            %count: ti<27> = const {{Visits}}
            br loop(%count,%z)
        loop(%left: ti<27>,%sum: ti<27>):
            %c: trit = tcmp3 %left,%z
            switch3 %c,done,done,body
        body:
            %a: buf<ti<27>> = mem.alloc %n
            %fresh: ti<27> = mem.load %a,%i
            mem.store %a,%i,%left
            %read: ti<27> = mem.load %a,%i
            %pair: ti<27> = tadd.checked %fresh,%read
            %total: ti<27> = tadd.checked %sum,%pair
            %next: ti<27> = tsub.checked %left,%one
            br loop(%next,%total)
        done:
            ret %sum
        }
        """);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(ValidatedProgram program, bool reclaim, int? budget = null)
    {
        var image = TernaryVmBackend.Compile(program, expandedV5: true,
            expandedStaticReclamation: reclaim).Image;
        if (budget is null) return new ExpandedVmMachine(image);

        // Equalize available frames even when HFREE changes the code size.
        int padding = (Frames - budget.Value) * Page - image.Words.Count;
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        return new ExpandedVmMachine(new TernaryVmImage(
            image.Words.Concat(Enumerable.Repeat(halt, padding)), image.EntryPoint, 5));
    }
    /// <summary>Verifies check result behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckResult(ExpandedVmMachine vm, BigInteger expected)
    {
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(500_000));
        var end = vm.Snapshot();
        Assert.AreEqual(expected, new BigInteger(TernaryVmInteger.ToInt64(end.Registers[0])));
        Assert.AreEqual(0, end.StackFrames);
        Assert.AreEqual(Frames, end.ImageFrames + end.HeapFrames + end.FreeFrames);
    }
    /// <summary>Verifies churn matches interpreter across page boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ChurnMatchesInterpreterAcrossPageBoundaries()
    {
        foreach (int length in new[] { 1, Page - 4, Page - 3, Page - 2 })
        {
            var p = Churn(length);
            var oracle = new TirInterpreter().Run(p, 10_000).Number;
            Assert.AreEqual(new BigInteger(Visits * (Visits + 1) / 2), oracle);
            var retained = Machine(p, false);
            var released = Machine(p, true);
            int initial = released.Heap.FreeFrames;
            CheckResult(retained, oracle);
            CheckResult(released, oracle);
            Assert.AreEqual(Visits, retained.Heap.LiveCount);
            Assert.AreEqual(Visits * (length + 3), retained.Heap.LiveWords);
            Assert.AreEqual(0, released.Heap.LiveCount);
            Assert.AreEqual(0, released.Heap.LiveWords);
            Assert.AreEqual(0, released.Heap.MappedPages);
            Assert.AreEqual(0, released.Heap.ResidentPages);
            Assert.AreEqual(initial, released.Heap.FreeFrames);
        }
    }
    /// <summary>Verifies one heap frame supports repeated allocations only with reclamation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OneHeapFrameSupportsRepeatedAllocationsOnlyWithReclamation()
    {
        // Three header words plus payload fill one page. The stack needs one more.
        var p = Churn(Page - 3);
        var oracle = new TirInterpreter().Run(p, 10_000).Number;
        var retained = Machine(p, false, 2);
        var released = Machine(p, true, 2);
        Assert.AreEqual(TernaryVmStopReason.Trapped, retained.Run(500_000));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, retained.Trap);
        Assert.AreEqual(0, retained.Heap.FreeFrames);
        Assert.AreEqual(1, retained.Heap.ResidentPages);
        Assert.AreEqual(1, retained.Snapshot().StackFrames);
        CheckResult(released, oracle);
        Assert.AreEqual(2, released.Heap.FreeFrames);
        Assert.AreEqual(0, released.Heap.MappedPages);
        Assert.AreEqual(0, released.Heap.LiveCount);
    }
    /// <summary>Verifies releasing copies preserves aliases on the same page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReleasingCopiesPreservesAliasesOnTheSamePage()
    {
        var p = TirParser.ParseAndValidate($$"""
            func @f() -> ti<27> {
            entry:
                %z: ti<27> = const 0
                %one: ti<27> = const 1
                %count: ti<27> = const {{Visits}}
                %a: buf<ti<27>> = mem.alloc %one
                br loop(%a,%a,%count)
            loop(%x: buf<ti<27>>,%y: buf<ti<27>>,%left: ti<27>):
                %c: trit = tcmp3 %left,%z
                switch3 %c,done,done,body
            body:
                %tmp: buf<ti<27>> = mem.copy %x
                mem.store %tmp,%z,%left
                %v: ti<27> = mem.load %tmp,%z
                %old: ti<27> = mem.load %y,%z
                %sum: ti<27> = tadd.checked %old,%v
                mem.store %x,%z,%sum
                %next: ti<27> = tsub.checked %left,%one
                br loop(%y,%x,%next)
            done:
                %r: ti<27> = mem.load %y,%z
                ret %r
            }
            """);
        var oracle = new TirInterpreter().Run(p, 10_000).Number;
        Assert.AreEqual(new BigInteger(Visits * (Visits + 1) / 2), oracle);
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = Machine(p, reclaim);
            CheckResult(vm, oracle);
            Assert.AreEqual(reclaim ? 1 : Visits + 1, vm.Heap.LiveCount);
            Assert.AreEqual(reclaim ? 4 : 4 * (Visits + 1), vm.Heap.LiveWords);
            Assert.AreEqual(1, vm.Heap.MappedPages);
            Assert.AreEqual(1, vm.Heap.ResidentPages);
        }
    }
}
