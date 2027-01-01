using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm string ownership compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStringOwnershipCompilerTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Parse(string type, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{entry: {body}}}");
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="staticArrays">The static arrays the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmArtifact Compile(ValidatedProgram p, bool lastUse = false,
        long budget = 100_000, bool staticArrays = false) =>
        TernaryVmBackend.Compile(p, budget, expandedV5: true,
            expandedStaticReclamation: staticArrays, enableStringServices: true,
            enableStringOwnership: true, expandedStringLastUse: lastUse);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, int stackLimit = ExpandedVmLayout.DefaultStackLimit) =>
        new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            stackLimit: stackLimit, profileGrowth: true, enableStringServices: true, enableStringOwnership: true);
    /// <summary>Verifies completely reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    
    private static void CompletelyReclaimed(ExpandedVmMachine vm)
    {
        var end = vm.Snapshot();
        Assert.IsNull(end.Trap);
        Assert.AreEqual(end.Layout.StackBase, end.StackPointer);
        Assert.AreEqual(0, end.StackFrames);
        Assert.AreEqual(0, end.StackPages);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="staticArrays">The static arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(ValidatedProgram p, bool lastUse, long budget = 100_000,
        bool staticArrays = false, int stackLimit = ExpandedVmLayout.DefaultStackLimit)
    {
        var expected = new TirInterpreter().Run(p, budget);
        var artifact = Compile(p, lastUse, budget, staticArrays);
        var vm = Machine(artifact, stackLimit);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        CompletelyReclaimed(vm);
        if (expected.Type.IsFloat)
        {
            // The unowned expanded VM already implements the same packed
            // scalar return convention. Compare exact bits after cleanup.
            var plain = new ExpandedVmMachine(TernaryVmBackend.Compile(p, budget,
                expandedV5: true, enableStringServices: true).Image, enableStringServices: true);
            Assert.AreEqual(TernaryVmStopReason.Halted, plain.Run(1_000_000));
            Assert.AreEqual(plain.Snapshot().Registers[0], vm.Snapshot().Registers[0]);
        }
        else
        {
            long value = expected.Type == TirType.Void ? 0 :
                expected.Type == TirType.Char ? char.ConvertToUtf32(expected.Text!, 0) : (long)expected.Number;
            Assert.AreEqual(value, ToInt64(vm.Snapshot().Registers[0]));
        }
        return vm;
    }
    /// <summary>Verifies source operations aliases and scalar return survive complete teardown behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceOperationsAliasesAndScalarReturnSurviveCompleteTeardown()
    {
        foreach (string source in new[]
        {
            """func main() -> char { let a: string = "AB" + "😀Z"; let b: string = a; return b[2]; }""",
            """func main() -> bool { let a: string = "é"; let b: string = "e\u{301}"; return a == b; }""",
            """func main() -> char { let a: string = "A😀B".slice(1, 1); return a[0]; }""",
            """func main() -> bool { return ("" + "").slice(0, 0) == ""; }""",
            """func main() -> trit { return "AB😀" <=> "AB😀Z"; }"""
        })
            foreach (bool early in new[] { false, true })
                Match(TriadCompiler.Compile(source).Validated, early);

        foreach (bool early in new[] { false, true })
        {
            Match(Parse("void", "%a: string = text.const \"A\" %b: string = text.concat %a,%a ret"), early);
            Match(Parse("tf<18,9>", "%a: string = text.const \"A\" %b: string = text.concat %a,%a " +
                "%f: tf<18,9> = fconst 7,3,evenrank ret %f"), early);
        }
    }
    /// <summary>Verifies duplicate edges cyclic swaps and identity parameters keep owners alive behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DuplicateEdgesCyclicSwapsAndIdentityParametersKeepOwnersAlive()
    {
        foreach (int iterations in new[] {7, 8})
        {
            var p = TirParser.ParseAndValidate($$"""
                func @f() -> trit {
                entry:
                    %al: string = text.const "A"
                    %bl: string = text.const "B"
                    %empty: string = text.const ""
                    %a: string = text.concat %al,%empty
                    %b: string = text.concat %bl,%empty
                    %zero: ti<12> = const 0
                    %one: ti<12> = const 1
                    %limit: ti<12> = const {{iterations}}
                    br loop(%a,%b,%a,%zero)
                loop(%x: string,%y: string,%held: string,%i: ti<12>):
                    %cmp: trit = tcmp3 %i,%limit
                    switch3 %cmp, again, done, done
                again:
                    %next: ti<12> = tadd.checked %i,%one
                    br loop(%y,%x,%held,%next)
                done:
                    %result: trit = text.cmp3 %x,%held
                    ret %result
                }
                """);
            foreach (bool early in new[] { false, true })
            {
                var vm = Match(p, early);
                Assert.AreEqual(iterations % 2 == 0 ? 0L : 1L, ToInt64(vm.Snapshot().Registers[0]));
            }
        }
    }
    /// <summary>Verifies repeated duplicate destination and fresh selected objects are safe behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedDuplicateDestinationAndFreshSelectedObjectsAreSafe()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> trit {
            entry:
                %seed: string = text.const "A"
                %other: string = text.const "B"
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %limit: ti<12> = const 16
                %z: trit = const 0
                br loop(%seed,%other,%zero)
            loop(%left: string,%right: string,%i: ti<12>):
                %cmp: trit = tcmp3 %i,%limit
                switch3 %cmp, again, done, done
            again:
                %joined: string = text.concat %left,%right
                %fresh: string = text.slice %joined,%zero,%one
                %selected: string = tselect3 %z,%other,%fresh,%seed
                %next: ti<12> = tadd.checked %i,%one
                br loop(%selected,%selected,%next)
            done:
                %result: trit = text.cmp3 %left,%right
                ret %result
            }
            """);
        foreach (bool early in new[] { false, true })
            Match(p, early);
    }
    /// <summary>Verifies branch specific last use and unused incoming parameters are safe behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BranchSpecificLastUseAndUnusedIncomingParametersAreSafe()
    {
        foreach (int sign in new[] {-1, 0, 1})
        {
            var p = TirParser.ParseAndValidate($$"""
                func @f() -> char {
                entry:
                    %a: string = text.const "A"
                    %b: string = text.const "B"
                    %zero: ti<12> = const 0
                    %x: string = text.concat %a,%b
                    %y: string = text.concat %b,%a
                    %sign: trit = const {{sign}}
                    switch3 %sign,left(%y),middle(%x),right(%x,%y)
                left(%unused1: string):
                    %p: char = text.at %x,%zero
                    ret %p
                middle(%unused2: string):
                    %q: char = text.at %y,%zero
                    ret %q
                right(%first: string,%unused3: string):
                    %r: char = text.at %first,%zero
                    ret %r
                }
                """);
            foreach (bool early in new[] { false, true })
                Match(p, early);
        }
    }
    /// <summary>Verifies dynamic loop completes with one heap page and last use reduces peak behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DynamicLoopCompletesWithOneHeapPageAndLastUseReducesPeak()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %two: ti<12> = const 2
                %limit: ti<12> = const 300
                br loop(%zero,%zero)
            loop(%i: ti<12>,%sum: ti<12>):
                %cmp: trit = tcmp3 %i,%limit
                switch3 %cmp, work, done, done
            work:
                %a: string = text.const "AB😀"
                %b: string = text.const "Z"
                %joined: string = text.concat %a,%b
                %part: string = text.slice %joined,%one,%two
                %n: ti<12> = text.count %part
                %total: ti<12> = tadd.checked %sum,%n
                %next: ti<12> = tadd.checked %i,%one
                br loop(%next,%total)
            done:
                ret %sum
            }
            """);
        // One image page, one heap page, then the guard page.
        var conservative = Match(p, false, stackLimit: 3 * Page);
        var optimized = Match(p, true, stackLimit: 3 * Page);
        Assert.AreEqual(Page, conservative.Layout.GuardStart - conservative.Layout.HeapStart);
        Assert.AreEqual(Page, optimized.Layout.GuardStart - optimized.Layout.HeapStart);
        Assert.AreEqual(600L, ToInt64(optimized.Snapshot().Registers[0]));
        // Cache roots are 6+5 words; dynamic concat+slice are 6+5.
        // Conservative replacement briefly overlaps one additional concat.
        Assert.AreEqual(28, conservative.GrowthMetrics!.PeakLogicalHeapWords);
        Assert.AreEqual(22, optimized.GrowthMetrics!.PeakLogicalHeapWords);

        var plain = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
            enableStringServices: true).Image, stackLimit: 3 * Page, enableStringServices: true);
        Assert.AreEqual(TernaryVmStopReason.Trapped, plain.Run(1_000_000));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, plain.Trap);
        plain.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies mixed protected primitive array static reclamation and strings behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedProtectedPrimitiveArrayStaticReclamationAndStrings()
    {
        var p = Parse("ti<12>", "%n: ti<12> = const 1 %i: ti<12> = const 0 %a: buf<ti<12>> = mem.alloc %n " +
            "%s: string = text.const \"AB😀\" %d: string = text.concat %s,%s %count: ti<12> = text.count %d " +
            "mem.store %a,%i,%count %r: ti<12> = mem.load %a,%i ret %r");
        foreach (bool early in new[] {false, true})
            Match(p, early, staticArrays: true);
    }
    /// <summary>Verifies instruction budgets and resumable machine stops do not charge ownership as tir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InstructionBudgetsAndResumableMachineStopsDoNotChargeOwnershipAsTir()
    {
        var p = Parse("ti<12>", "%a: string = text.const \"A\" %b: string = text.concat %a,%a " +
            "%n: ti<12> = text.count %b ret %n");
        foreach (bool early in new[] {false, true})
        {
            foreach (long budget in new[] {1L, 2L, 3L})
            {
                var failed = Machine(Compile(p, early, budget));
                Assert.AreEqual(TernaryVmStopReason.Trapped, failed.Run(10000));
                Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, failed.Trap);
                failed.Heap.ValidateAllocationInvariants();
            }
            var vm = Machine(Compile(p, early, 4));
            // Run a single attempted machine step at a time, including
            // between staging, retaining, slot publication and cleanup.
            for (int i = 0; i < 10000 && vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped); i++)
                vm.Run(1);
            Assert.AreEqual(TernaryVmState.Halted, vm.State);
            Assert.AreEqual(2L, ToInt64(vm.Snapshot().Registers[0]));
            CompletelyReclaimed(vm);
        }
    }
    /// <summary>Verifies profile mismatch fails before stack or heap and legacy assembly is unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProfileMismatchFailsBeforeStackOrHeapAndLegacyAssemblyIsUnchanged()
    {
        var p = Parse("ti<12>", "%a: string = text.const \"A\" %n: ti<12> = text.count %a ret %n");
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p,
            expandedV5: true, enableStringOwnership: true));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p,
            expandedV5: true, enableStringServices: true, expandedStringLastUse: true));
        var wrong = new ExpandedVmMachine(Compile(p).Image, enableStringServices: true);
        Assert.AreEqual(TernaryVmStopReason.Trapped, wrong.Run(1000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, wrong.Trap);
        Assert.AreEqual(0, wrong.Heap.LiveCount);
        Assert.AreEqual(wrong.Layout.StackBase, wrong.StackPointer);

        var numeric = Parse("ti<12>", "%a: ti<12> = const 3 ret %a");
        var plain = TernaryVmBackend.Compile(numeric, expandedV5: true, enableStringServices: true);
        var enabled = Compile(numeric);
        Assert.AreEqual(plain.Assembly, enabled.Assembly);
        Assert.AreEqual(plain.StackWords, enabled.StackWords);
    }
}
