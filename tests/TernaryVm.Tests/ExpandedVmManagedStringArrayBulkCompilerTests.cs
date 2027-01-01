using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array bulk compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayBulkCompilerTests
{
    /// <summary>Verifies modes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static IEnumerable<(Compilation Program, bool Adaptive)> Modes(string source)
    {
        yield return (TriadCompiler.Compile(source), false);
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.ThreeHalves), false);
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.Double), false);
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.Triple), false);
        yield return (TriadCompiler.CompileWithAdaptivePush(source), true);
    }
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Parse(string body, string result = "ti<27>") =>
        TirParser.ParseAndValidate($"func @f() -> {result} {{entry: {body}}}");
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmArtifact Compile(ValidatedProgram p, bool adaptive = false) =>
        TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableAdaptivePush: adaptive);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="onePage">The one page the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, bool adaptive, bool profile,
        bool onePage = false)
    {
        int page = ExpandedVmMemoryProfile.PageWords;
        int heapStart = (artifact.Image.Words.Count + page - 1) / page * page;
        return new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            stackLimit: onePage ? heapStart + 2 * page : ExpandedVmLayout.DefaultStackLimit,
            profileGrowth: profile, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableAdaptivePush: adaptive);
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
        Assert.AreEqual(expected, (long)reference.Number);
        var vm = Machine(Compile(p, adaptive), adaptive, profile, onePage);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        Assert.AreEqual(expected, ToInt64(vm.Snapshot().Registers[0]));
        Assert.IsNull(vm.Trap);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies bounds trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    
    private static void BoundsTrap(ValidatedProgram p, bool adaptive = false)
    {
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        foreach (bool profile in new[] { false, true })
        {
            var vm = Machine(Compile(p, adaptive), adaptive, profile);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100_000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies bulk push pop and independent copies agree in all source modes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkPushPopAndIndependentCopiesAgreeInAllSourceModes()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", "", "😀"];
                var copy: [string] = a.push(a);
                var n: ti<12> = 1;
                n = n + 1;
                let removed: [string] = a.pop(n);
                let empty: [string] = a.pop(0);
                a.push(empty);
                let rest: [string] = a.pop(a.count);
                a.push("fresh");
                copy[0] = "changed";
                return (a[0] == "fresh" && copy[3] == "A" && copy[5] == "😀"
                    && rest[0] == "A" && rest[1] == "" && rest[2] == "😀" && rest[3] == "A"
                    && removed[0] == "" && removed[1] == "😀");
            }
            """;
        foreach (var (program, adaptive) in Modes(source))
        {
            StringAssert.Contains(program.TirText, "mem.concat");
            StringAssert.Contains(program.TirText, "mem.slice");
            Match(program.Validated, 1, adaptive);
            Match(program.Validated, 1, adaptive, profile: true);
        }
    }
    /// <summary>Verifies nested bulk mutations and captured indexed assignments agree behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedBulkMutationsAndCapturedIndexedAssignmentsAgree()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", "B", "CC"];
                a.push(a.pop(2));
                let observed: string = a[a.pop(1)[0].count];
                a.push(observed);
                a[0] = a.pop(1)[0];
                return observed == "CC" && a[0] == "A" && a[1] == "B";
            }
            """;
        foreach (var (program, adaptive) in Modes(source))
            Match(program.Validated, 1, adaptive);
    }
    /// <summary>Verifies zero and full pop and default scalar pop retain existing semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ZeroAndFullPopAndDefaultScalarPopRetainExistingSemantics()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = [];
                let empty: [string] = a.pop(0);
                a.push(empty);
                a.push("X");
                let last: string = a.pop;
                a.push("Y");
                let full: [string] = a.pop(a.count);
                a.push("Z");
                return a[0] == "Z" && last == "X" && full[0] == "Y";
            }
            """;
        foreach (var (program, adaptive) in Modes(source))
            Match(program.Validated, 1, adaptive);
    }
    /// <summary>Verifies negative and excessive counts keep slice bounds trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NegativeAndExcessiveCountsKeepSliceBoundsTrap()
    {
        foreach (string count in new[] { "-1", "3" })
        {
            string source = "func main() -> ti<12> { var a: [string] = [\"A\", \"B\"]; " +
                $"let n: ti<12> = {count}; a.pop(n); return 0; }}";
            foreach (var (program, adaptive) in Modes(source))
                BoundsTrap(program.Validated, adaptive);
        }

        // The largest positive word count produces a representable negative
        // remaining length, not a word overflow or a truncated index.
        var huge = Parse("%one: ti<40> = const 1 %a: buf<string> = mem.alloc %one " +
            $"%count: ti<40> = const {MaximumForWidth(27)} " +
            "%len: ti<40> = mem.len %a %start: ti<40> = tsub.checked %len,%count " +
            "%tail: buf<string> = mem.slice %a,%start,%count %r: ti<27> = const 0 ret %r");
        BoundsTrap(huge);
    }
    /// <summary>Verifies proven word subtraction preserves exact signed boundary values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProvenWordSubtractionPreservesExactSignedBoundaryValues()
    {
        long maximum = MaximumForWidth(27);
        foreach (long count in new[] { maximum, 0L, -1L, -(maximum - ExpandedVmMemoryProfile.LogicalWords) })
        {
            var p = Parse("%one: ti<40> = const 1 %a: buf<string> = mem.alloc %one " +
                $"%k: ti<27> = const {count} %count: ti<40> = tconvert.checked %k " +
                "%len: ti<40> = mem.len %a %remaining: ti<40> = tsub.checked %len,%count " +
                "%r: ti<27> = tconvert.checked %remaining ret %r");
            Match(p, 1 - count);
        }
    }
    /// <summary>Verifies unproven or unrelated wide arithmetic remains rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnprovenOrUnrelatedWideArithmeticRemainsRejected()
    {
        var general = Parse("%x: ti<40> = const 1 %y: ti<40> = tsub.checked %x,%x " +
            "%r: ti<27> = tconvert.checked %y ret %r");
        var raw = Parse("%one: ti<40> = const 1 %a: buf<ti<12>> = mem.alloc %one " +
            "%len: ti<40> = mem.len %a %remaining: ti<40> = tsub.checked %len,%one " +
            "%r: ti<27> = tconvert.checked %remaining ret %r");
        var overflow = Parse("%one: ti<40> = const 1 %a: buf<string> = mem.alloc %one " +
            $"%count: ti<40> = const {-MaximumForWidth(27)} " +
            "%len: ti<40> = mem.len %a %remaining: ti<40> = tsub.checked %len,%count " +
            "%r: ti<27> = const 0 ret %r");
        var unknownWord = Parse("%one: ti<40> = const 1 %a: buf<string> = mem.alloc %one " +
            "%small: ti<27> = const 1 %k: ti<27> = tadd.checked %small,%small " +
            "%count: ti<40> = tconvert.checked %k %len: ti<40> = mem.len %a " +
            "%remaining: ti<40> = tsub.checked %len,%count %r: ti<27> = const 0 ret %r");
        var wideAdd = Parse("%one: ti<40> = const 1 %a: buf<string> = mem.alloc %one " +
            "%len: ti<40> = mem.len %a %sum: ti<40> = tadd.checked %len,%one " +
            "%r: ti<27> = const 0 ret %r");
        foreach (var p in new[] { general, raw, overflow, unknownWord, wideAdd })
            Assert.ThrowsExactly<NotSupportedException>(() => Compile(p));
        // These are real valid TIR programs, not deliberately malformed IR.
        Assert.AreEqual(0L, (long)new TirInterpreter().Run(overflow).Number);
        Assert.AreEqual(0L, (long)new TirInterpreter().Run(unknownWord).Number);
    }
    /// <summary>Verifies repeated copy based bulk mutation reclaims within one page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedCopyBasedBulkMutationReclaimsWithinOnePage()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", ""];
                var i: ti<12> = 0;
                while i < 100 {
                    a.push(a);
                    let suffix: [string] = a.pop(2);
                    a[1] = suffix[1];
                    i = i + 1;
                }
                return a[0] == "A" && a[1] == "";
            }
            """;
        foreach (var (program, adaptive) in Modes(source))
        {
            var plain = Match(program.Validated, 1, adaptive, onePage: true);
            var profiled = Match(program.Validated, 1, adaptive, profile: true, onePage: true);
            Assert.AreEqual(ExpandedVmMemoryProfile.PageWords, profiled.Layout.GuardStart - profiled.Layout.HeapStart);
            Assert.AreEqual(plain.MachineSteps, profiled.MachineSteps);
            Assert.IsLessThanOrEqualTo(150, profiled.GrowthMetrics!.PeakLogicalHeapWords);
        }
    }
}
