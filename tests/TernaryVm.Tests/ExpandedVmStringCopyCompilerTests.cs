using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm string copy compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStringCopyCompilerTests
{
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmArtifact Compile(ValidatedProgram p, bool lastUse = false, long budget = 100_000) =>
        TernaryVmBackend.Compile(p, budget, expandedV5: true, enableStringServices: true,
            enableStringOwnership: true, expandedStringLastUse: lastUse);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact) =>
        new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            profileGrowth: true, enableStringServices: true, enableStringOwnership: true);
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    
    private static void Reclaimed(ExpandedVmMachine vm)
    {
        Assert.IsNull(vm.Trap);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(string source, bool lastUse)
    {
        var p = TriadCompiler.Compile(source).Validated;
        var expected = new TirInterpreter().Run(p);
        var vm = Machine(Compile(p, lastUse));
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        long number = expected.Type == TirType.Char ? char.ConvertToUtf32(expected.Text!, 0) : (long)expected.Number;
        Assert.AreEqual(number, ToInt64(vm.Snapshot().Registers[0]));
        Reclaimed(vm);
        return vm;
    }
    /// <summary>Verifies explicit forms construct fresh managed objects and alias does not allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitFormsConstructFreshManagedObjectsAndAliasDoesNotAllocate()
    {
        var p = TriadCompiler.Compile("""
            func main() -> bool {
                let a: string = "A😀";
                let alias: string = a;
                let b: string := a;
                let c: string ::= a;
                let d: string = a.copy();
                let e: string = a.deepCopy();
                return alias == b && b == c && c == d && d == e;
            }
            """).Validated;
        var artifact = Compile(p);
        var vm = Machine(artifact);
        // Pause just as the fifth nonempty allocation is published.
        for (int i = 0; i < 10000 && vm.Heap.LiveCount < 5 &&
            vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped); i++) vm.Step();
        Assert.AreEqual(5, vm.Heap.LiveCount);
        var original = new ExpandedVmHandle(0, 1).Pack();
        for (int i = 0; i < 5; i++)
        {
            var handle = new ExpandedVmHandle(i, 1);
            Assert.IsTrue(vm.Heap.IsManagedString(handle));
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(handle, 0)));
            Assert.IsNull(vm.Heap.StringCompare(original, handle.Pack(), out int cmp));
            Assert.AreEqual(0, cmp);
        }
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
        Assert.AreEqual(1L, ToInt64(vm.Snapshot().Registers[0]));
        Assert.AreEqual(25, vm.GrowthMetrics!.PeakLogicalHeapWords);
        Reclaimed(vm);
    }
    /// <summary>Verifies dead explicit copies are executed but can be reclaimed immediately behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeadExplicitCopiesAreExecutedButCanBeReclaimedImmediately()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %s: string = text.const "A"
                %a: string = text.copy %s
                %b: string = text.copy %s
                %n: ti<12> = text.count %s
                ret %n
            }
            """);
        foreach (bool early in new[] {false, true})
        {
            var vm = Machine(Compile(p, early));
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
            Assert.AreEqual(1L, ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(early ? 10 : 15, vm.GrowthMetrics!.PeakLogicalHeapWords);
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies copy reassignment and loop header use old owner before replacing it behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CopyReassignmentAndLoopHeaderUseOldOwnerBeforeReplacingIt()
    {
        foreach (bool early in new[] {false, true})
        {
            Match("""func main() -> char { var a: string = "A😀"; a := a; a ::= a; return a[1]; }""", early);
            Match("""
                func main() -> char {
                    var a: string = "A😀";
                    var i: ti<12> = 0;
                    for (a := a; i < 15; a ::= a) { i += 1; }
                    return a[1];
                }
                """, early);
            Match("""func main() -> bool { let a: string := ""; let b: string ::= a; return b.copy() == ""; }""", early);
        }
    }
    /// <summary>Verifies copy of call result evaluates once and retains fresh ownership behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CopyOfCallResultEvaluatesOnceAndRetainsFreshOwnership()
    {
        foreach (bool early in new[] {false, true})
            Match("""
                func make(s: string) -> string { return s + "😀"; }
                func main() -> char { let a: string := make("A"); return a[1]; }
                """, early);
    }
    /// <summary>Verifies explicit copy needs ownership profile and consumes one tir step behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitCopyNeedsOwnershipProfileAndConsumesOneTirStep()
    {
        var p = TirParser.ParseAndValidate(
            "func @f() -> ti<12> {entry: %s: string = text.const \"A\" %c: string = text.copy %s %n: ti<12> = text.count %c ret %n}");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true));
        var failed = Machine(Compile(p, budget: 3));
        Assert.AreEqual(TernaryVmStopReason.Trapped, failed.Run(10000));
        Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, failed.Trap);
        var ok = Machine(Compile(p, budget: 4));
        Assert.AreEqual(TernaryVmStopReason.Halted, ok.Run(10000));
        Assert.AreEqual(1L, ToInt64(ok.Snapshot().Registers[0]));
        Reclaimed(ok);
    }
}
