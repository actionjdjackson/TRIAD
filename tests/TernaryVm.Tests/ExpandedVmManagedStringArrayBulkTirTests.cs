using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array bulk tir behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayBulkTirTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Parse(string body, string result = "ti<27>") =>
        TirParser.ParseAndValidate($"func @f() -> {result} {{entry: {body}}}");
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmArtifact Compile(ValidatedProgram p, bool adaptive = false,
        bool bulk = true, long budget = 100_000) =>
        TernaryVmBackend.Compile(p, budget, expandedV5: true, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableAdaptivePush: adaptive,
            enableStringArrayBulkMutation: bulk);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="onePage">The one page the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, bool adaptive = false,
        bool bulk = true, bool profile = false, bool onePage = false)
    {
        int heapStart = (artifact.Image.Words.Count + Page - 1) / Page * Page;
        return new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            stackLimit: onePage ? heapStart + 2 * Page : ExpandedVmLayout.DefaultStackLimit,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableAdaptivePush: adaptive, enableStringArrayBulkMutation: bulk, profileGrowth: profile);
    }
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    
    private static void Reclaimed(ExpandedVmMachine vm)
    {
        Assert.IsNull(vm.Trap);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="onePage">The one page the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(ValidatedProgram p, long expected, bool adaptive = false,
        bool profile = false, bool onePage = false)
    {
        var reference = new TirInterpreter().Run(p);
        Assert.AreEqual(expected, reference.Type == TirType.Char
            ? char.ConvertToUtf32(reference.Text!, 0) : (long)reference.Number);
        var vm = Machine(Compile(p, adaptive), adaptive, profile: profile, onePage: onePage);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        Assert.AreEqual(expected, ToInt64(vm.Snapshot().Registers[0]));
        Reclaimed(vm);
        return vm;
    }
    /// <summary>Verifies typed bulk policies mutate aliased parent and return fresh suffix behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedBulkPoliciesMutateAliasedParentAndReturnFreshSuffix()
    {
        foreach (var (policy, capacity, expected) in new[] {
            (0, 5, 9), (1, 2, 8), (2, 2, 8), (3, 2, 10), (-1, 2, 10)
        })
        {
            var p = Parse($"""
                %two: ti<27> = const 2
                %capacity: ti<27> = const {capacity}
                %a: buf<string> = mem.alloc.capacity %two,%capacity
                %sign: trit = const 0
                %alias: buf<string> = tselect3 %sign,%a,%a,%a
                %zero: ti<27> = const 0
                %s: string = text.const "😀"
                mem.store %a,%zero,%s
                mem.push.many %alias,%a,{policy}
                %tail: buf<string> = mem.pop.many %a,%two
                %l: ti<27> = mem.len %alias
                %c: ti<27> = mem.capacity %a
                %t: ti<27> = mem.capacity %tail
                %sum: ti<27> = tadd.checked %l,%c
                %r: ti<27> = tadd.checked %sum,%t
                ret %r
                """);
            Match(p, expected, adaptive: policy == -1);
            Match(p, expected, adaptive: policy == -1, profile: true);
        }
    }
    /// <summary>Verifies suffix preserves duplicate strings and independent parent contents behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SuffixPreservesDuplicateStringsAndIndependentParentContents()
    {
        var p = Parse("""
            %zero: ti<27> = const 0
            %one: ti<27> = const 1
            %two: ti<27> = const 2
            %a: buf<string> = mem.alloc %two
            %s: string = text.const "😀"
            %other: string = text.const "X"
            mem.store %a,%zero,%s
            mem.store %a,%one,%s
            mem.push.many %a,%a,-1
            %suffix: buf<string> = mem.pop.many %a,%two
            mem.store %a,%zero,%other
            mem.store %suffix,%one,%other
            %child: string = mem.load %suffix,%zero
            %r: char = text.at %child,%zero
            ret %r
            """, "char");
        Match(p, 0x1F600, adaptive: true);
    }
    /// <summary>Verifies bulk definitions on backedges replace owning suffix homes within one page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkDefinitionsOnBackedgesReplaceOwningSuffixHomesWithinOnePage()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<27> {
            entry:
                %z: ti<27> = const 0
                %one: ti<27> = const 1
                %two: ti<27> = const 2
                %limit: ti<27> = const 100
                %a: buf<string> = mem.alloc %two
                %s: string = text.const "😀"
                mem.store %a,%z,%s
                br loop(%z,%z)
            loop(%i: ti<27>,%sum: ti<27>):
                %cmp: trit = tcmp3 %i,%limit
                switch3 %cmp, work, done, done
            work:
                mem.push.many %a,%a,-1
                %suffix: buf<string> = mem.pop.many %a,%two
                %child: string = mem.load %suffix,%z
                %n: ti<27> = text.count %child
                %total: ti<27> = tadd.checked %sum,%n
                %next: ti<27> = tadd.checked %i,%one
                br loop(%next,%total)
            done:
                ret %sum
            }
            """);
        var plain = Match(p, 100, adaptive: true, onePage: true);
        var profiled = Match(p, 100, adaptive: true, profile: true, onePage: true);
        Assert.AreEqual(Page, profiled.Layout.GuardStart - profiled.Layout.HeapStart);
        Assert.AreEqual(plain.MachineSteps, profiled.MachineSteps);
        Assert.IsLessThanOrEqualTo(100, profiled.GrowthMetrics!.PeakLogicalHeapWords);
    }
    /// <summary>Verifies capability gates reject before lowering and at guest dispatch behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapabilityGatesRejectBeforeLoweringAndAtGuestDispatch()
    {
        var p = Parse("%one: ti<27> = const 1 %a: buf<string> = mem.alloc %one " +
            "mem.push.many %a,%a,-1 ret %one");
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(p, adaptive: true, bulk: false));
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(p));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p,
            expandedV5: true, enableStringArrayBulkMutation: true));
        foreach (var (adaptive, bulk) in new[] { (false, true), (true, false) })
        {
            var vm = Machine(Compile(p, adaptive: true), adaptive, bulk);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, vm.Trap);
            vm.Heap.ValidateAllocationInvariants();
        }
        var fixedProgram = Parse("%two: ti<27> = const 2 %a: buf<string> = mem.alloc %two " +
            "mem.push.many %a,%a,1 %tail: buf<string> = mem.pop.many %a,%two ret %two");
        Match(fixedProgram, 2);
    }
    /// <summary>Verifies bulk bounds failures agree and no partial mutation occurs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkBoundsFailuresAgreeAndNoPartialMutationOccurs()
    {
        foreach (string mutation in new[] {
            "mem.push.many %a,%a,0",
            "%tail: buf<string> = mem.pop.many %a,%neg",
            "%tail: buf<string> = mem.pop.many %a,%tooMany"
        })
        {
            var p = Parse("%one: ti<27> = const 1 %neg: ti<27> = const -1 " +
                "%tooMany: ti<27> = const 4294967296 %a: buf<string> = mem.alloc.fixed %one,%one " +
                mutation + " ret %one");
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            var vm = Machine(Compile(p));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            Assert.AreEqual(1, vm.Heap.LiveCount);
            var handle = new ExpandedVmHandle(0, 1);
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(handle, 1)));
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(handle, 2)));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies bulk ops count as one tir step each and resume without duplicating edges behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkOpsCountAsOneTirStepEachAndResumeWithoutDuplicatingEdges()
    {
        var p = Parse("""
            %zero: ti<27> = const 0
            %one: ti<27> = const 1
            %a: buf<string> = mem.alloc %one
            %s: string = text.const "😀"
            mem.store %a,%zero,%s
            mem.push.many %a,%a,2
            %tail: buf<string> = mem.pop.many %a,%one
            %child: string = mem.load %tail,%zero
            %r: char = text.at %child,%zero
            ret %r
            """, "char");
        Assert.AreEqual("😀", new TirInterpreter().Run(p, 10).Text);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, 9));
        var failed = Machine(Compile(p, budget: 9));
        Assert.AreEqual(TernaryVmStopReason.Trapped, failed.Run(10000));
        Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, failed.Trap);
        failed.Heap.ValidateAllocationInvariants();
        var vm = Machine(Compile(p, budget: 10));
        for (int i = 0; i < 10000 && vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped); i++)
            vm.Run(1);
        Assert.AreEqual(TernaryVmState.Halted, vm.State);
        Assert.AreEqual(0x1F600L, ToInt64(vm.Snapshot().Registers[0]));
        Reclaimed(vm);
    }
}
