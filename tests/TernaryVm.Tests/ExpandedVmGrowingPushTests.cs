using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm growing push behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmGrowingPushTests
{
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="numerator">The numerator the scenario value supplied by this test or contract helper.</param>
    /// <param name="denominator">The denominator the scenario value supplied by this test or contract helper.</param>
    /// <param name="initial">The initial the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedArray">The fixed array the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        // Prototype lowering: policy is explicit, not a language or ABI default.
    private static ValidatedProgram Program(int numerator, int denominator, int initial, int count, bool fixedArray = false, int? capacity = null)
    {
        string alloc = fixedArray ? "mem.alloc.fixed %initial,%capacity" : "mem.alloc.capacity %initial,%capacity";
        return TirParser.ParseAndValidate($$"""
            func @f() -> ti<27> {
            entry:
                %z: ti<27> = const 0
                %one: ti<27> = const 1
                %initial: ti<27> = const {{initial}}
                %capacity: ti<27> = const {{capacity ?? initial}}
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
    /// <summary>Verifies explicit policies agree across execution targets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies full fixed array rejects growth behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullFixedArrayRejectsGrowth()
    {
        var p = Program(3, 1, 1, 1, fixedArray: true);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p)).Code);
        var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
    }
    /// <summary>Verifies spare capacity avoids growth for both array policies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SpareCapacityAvoidsGrowthForBothArrayPolicies()
    {
        foreach (bool fixedArray in new[] { false, true })
        foreach (bool reclaim in new[] { false, true })
        {
            var p = Program(3, 1, 0, 2, fixedArray, capacity: 2);
            Assert.AreEqual(new BigInteger(2), new TirInterpreter().Run(p, maxCells: 2).Number);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: reclaim).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(2L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            if (!reclaim)
            {
                var h = new ExpandedVmHandle(0, 1);
                Assert.AreEqual(2L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
                Assert.AreEqual(1L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 4)));
            }
        }
    }
    /// <summary>Verifies logical exhaustion during growing push preserves array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalExhaustionDuringGrowingPushPreservesArray()
    {
        var p = Program(3, 1, 300, 1);
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p, maxCells: 1199)).Code);
        foreach (bool reclaim in new[] { false, true })
        {
            var image = TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: reclaim).Image;
            int page = ExpandedVmMemoryProfile.PageWords;
            int heapStart = ((image.Words.Count + page - 1) / page) * page;
            var vm = new ExpandedVmMachine(image, stackLimit: heapStart + 2 * page);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
            var h = new ExpandedVmHandle(0, 1);
            Assert.AreEqual(300L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
            Assert.AreEqual(300L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
            Assert.AreEqual(303, vm.Heap.LiveWords);
            Assert.AreEqual(1, vm.Heap.LiveCount);
        }
    }
    /// <summary>Verifies physical exhaustion during growing push preserves array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PhysicalExhaustionDuringGrowingPushPreservesArray()
    {
        var p = Program(2, 1, 726, 1);
        var image = TernaryVmBackend.Compile(p, expandedV5: true).Image;
        int words = (ExpandedVmMemoryProfile.FrameCount - 2) * ExpandedVmMemoryProfile.PageWords;
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        var vm = new ExpandedVmMachine(new TernaryVmImage(image.Words.Concat(
            Enumerable.Repeat(halt, words - image.Words.Count)), image.EntryPoint, 5));
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
        var h = new ExpandedVmHandle(0, 1);
        Assert.AreEqual(726L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
        Assert.AreEqual(726L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
        Assert.AreEqual(729, vm.Heap.LiveWords);
        Assert.AreEqual(1, vm.Heap.LiveCount);
    }
    /// <summary>Verifies failed append after successful reservation preserves live array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedAppendAfterSuccessfulReservationPreservesLiveArray()
    {
        // One full page of live array data, followed by a demand-zero spare page.
        // The blocker occupies the released source page after relocation.
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<27> {
            entry:
                %length: ti<27> = const 726
                %last: ti<27> = const 725
                %capacity: ti<27> = const 1452
                %value: ti<27> = const 42
                %a: buf<ti<27>> = mem.alloc %length
                mem.store %a,%last,%value
                mem.reserve %a,%capacity
                %blocker: buf<ti<27>> = mem.alloc %length
                mem.push.inplace %a,%value
                %r: ti<27> = mem.len %a
                ret %r
            }
            """);
        var image = TernaryVmBackend.Compile(p, expandedV5: true,
            expandedStaticReclamation: false).Image;
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        foreach (int budget in new[] { 4, 3 })
        {
            int words = (ExpandedVmMemoryProfile.FrameCount - budget) * ExpandedVmMemoryProfile.PageWords;
            var vm = new ExpandedVmMachine(new TernaryVmImage(image.Words.Concat(
                Enumerable.Repeat(halt, words - image.Words.Count)), image.EntryPoint, 5));
            var h = new ExpandedVmHandle(0, 1);
            var before = vm.Snapshot();
            TernaryVmStopReason reason = TernaryVmStopReason.VmInstructionLimit;
            for (int i = 0; i < 100000 && reason == TernaryVmStopReason.VmInstructionLimit; i++)
            {
                before = vm.Snapshot();
                reason = vm.Run(1);
            }
            Assert.AreEqual(1452L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
            Assert.AreEqual(27L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 2)));
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(2184, vm.Heap.LiveWords);
            for (int i = 0; i < 726; i++)
                Assert.AreEqual(i == 725 ? 42L : 0L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, i + 3)));
            if (budget == 4)
            {
                Assert.AreEqual(TernaryVmStopReason.Halted, reason);
                Assert.AreEqual(727L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
                Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 729)));
                continue;
            }
            Assert.AreEqual(TernaryVmStopReason.Trapped, reason);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
            Assert.AreEqual(726L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 729)));
            var after = vm.Snapshot();
            Assert.AreEqual(0, before.FreeFrames);
            Assert.AreEqual(before.FreeFrames, after.FreeFrames);
            Assert.AreEqual(before.HeapFrames, after.HeapFrames);
            Assert.AreEqual(before.HeapPages, after.HeapPages);
            Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
            Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
            Assert.AreEqual(3649L, TernaryVmInteger.ToInt64(before.Registers[5]));
            Assert.AreEqual(729L, TernaryVmInteger.ToInt64(before.Registers[2]));
            CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        }
    }

}
