using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using Triad.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmStringCompilerTests
{
    private static ValidatedProgram Parse(string type, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{entry: {body}}}");

    private static TernaryVmArtifact Compile(ValidatedProgram p, long budget = 100_000, bool reclaim = false) =>
        TernaryVmBackend.Compile(p, budget, expandedV5: true,
            expandedStaticReclamation: reclaim, enableStringServices: true);

    private static ExpandedVmMachine Match(ValidatedProgram p, long budget = 100_000, bool reclaim = false)
    {
        var expected = new TirInterpreter().Run(p, budget);
        var artifact = Compile(p, budget, reclaim);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        var vm = new ExpandedVmMachine(image, enableStringServices: true);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        Assert.IsNull(vm.Trap);
        var end = vm.Snapshot();
        long result = expected.Type == TirType.Char ? char.ConvertToUtf32(expected.Text!, 0) : (long)expected.Number;
        Assert.AreEqual(result, ToInt64(end.Registers[0]));
        Assert.AreEqual(end.Layout.StackBase, end.StackPointer);
        Assert.AreEqual(0, end.StackFrames);
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }

    [TestMethod]
    public void ScalarStringSourceCountAndIndexMatchInterpreter()
    {
        foreach (string source in new[]
        {
            "func main() -> char { let s: string = \"AB😀\"; return s[2]; }",
            "func main() -> char { let s: string = \"A\\u{0}B\"; return s[1]; }",
            "func main() -> char { let s: string = \"A😀B\"; let t: string = s; return t[1]; }"
        })
        {
            var vm = Match(TriadCompiler.Compile(source).Validated);
            Assert.AreEqual(1, vm.Heap.LiveCount);
        }
        // Source .count is ti<40>; the expanded target admits it as a
        // word-bounded index, not as a general wide return type.
        var count = Match(TriadCompiler.Compile(
            "func main() -> char { let s: string = \"A😀B\"; return \"abcd\"[s.count]; }").Validated);
        Assert.AreEqual(2, count.Heap.LiveCount);
    }

    [TestMethod]
    public void EmptyLiteralUsesCanonicalZeroWithoutConstruction()
    {
        var p = Parse("ti<12>", "%s: string = text.const \"\" %n: ti<12> = text.count %s ret %n");
        var artifact = Compile(p);
        Assert.IsFalse(artifact.Assembly.Contains("LI r5, 3655", StringComparison.Ordinal));
        var vm = Match(p);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
    }

    [TestMethod]
    public void LoopLiteralSiteAllocatesOnceAndRetainsValidReference()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %limit: ti<12> = const 128
                br loop(%zero,%zero)
            loop(%i: ti<12>,%sum: ti<12>):
                %c: trit = tcmp3 %i,%limit
                switch3 %c, body, done, done
            body:
                %s: string = text.const "AB😀"
                %n: ti<12> = text.count %s
                %next: ti<12> = tadd.checked %i,%one
                %total: ti<12> = tadd.checked %sum,%n
                br loop(%next,%total)
            done:
                ret %sum
            }
            """);
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = Match(p, reclaim: reclaim);
            var reference = new ExpandedVmHandle(0, 1).Pack();
            Assert.AreEqual(1, vm.Heap.LiveCount);
            Assert.IsNull(vm.Heap.StringCount(reference, out int count));
            Assert.AreEqual(3, count);
        }
    }

    [TestMethod]
    public void SelectionAndEdgesPreserveHandleIdentityAndSkipUntakenLiteralSite()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> char {
            entry:
                %c: trit = const 0
                switch3 %c, other, chosen, other
            chosen:
                %a: string = text.const "A😀"
                %b: string = text.const "XYZ"
                %selected: string = tselect3 %c,%b,%a,%b
                br joined(%selected,%selected)
            other:
                %unused: string = text.const "unused"
                br joined(%unused,%unused)
            joined(%x: string,%y: string):
                %idx: ti<12> = const 1
                %r: char = text.at %y,%idx
                ret %r
            }
            """);
        var vm = Match(p);
        Assert.AreEqual(2, vm.Heap.LiveCount);
        Assert.AreEqual(0x1F600L, ToInt64(vm.Snapshot().Registers[0]));
    }

    [TestMethod]
    public void EqualLiteralSitesHaveIndependentCaches()
    {
        var p = Parse("ti<12>", "%a: string = text.const \"x\" %b: string = text.const \"x\" " +
            "%n: ti<12> = text.count %a %m: ti<12> = text.count %b %sum: ti<12> = tadd.checked %n,%m ret %sum");
        var vm = Match(p);
        Assert.AreEqual(2, vm.Heap.LiveCount);
    }

    [TestMethod]
    public void StagingSpansPagesAndPreservesZeroWordSparsity()
    {
        const int count = 3 * ExpandedVmMemoryProfile.PageWords;
        string literal = new('\u0CD0', count);
        var p = Parse("ti<12>", $"%s: string = text.const \"{literal}\" %n: ti<12> = text.count %s ret %n");
        var artifact = Compile(p);
        int expectedStackWords = 2 + Utf9TEncoding.Instance.Encode(literal).Words.Length;
        Assert.AreEqual(expectedStackWords, artifact.StackWords);
        var vm = Match(p);
        Assert.AreEqual(1, vm.Heap.ResidentPages);
        Assert.AreEqual(3 + ExpandedVmMemoryProfile.PageWords, vm.Heap.LiveWords);
    }

    [TestMethod]
    public void FaultsAndTirBudgetPreserveExistingSemantics()
    {
        void Trap(ValidatedProgram p, TernaryVmTrap trap, long budget = 100_000)
        {
            var vm = new ExpandedVmMachine(Compile(p, budget).Image, enableStringServices: true);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100_000));
            Assert.AreEqual(trap, vm.Trap);
            vm.Heap.ValidateAllocationInvariants();
        }
        Trap(Parse("char", "%s: string = text.const \"\" %i: ti<12> = const 0 %x: char = text.at %s,%i ret %x"),
            TernaryVmTrap.IndexOutOfBounds);
        Trap(Parse("char", "%s: string = text.const \"A\" %i: ti<27> = const 4294967296 %x: char = text.at %s,%i ret %x"),
            TernaryVmTrap.IndexOutOfBounds);
        Trap(Parse("ti<1>", "%s: string = text.const \"AB\" %n: ti<1> = text.count %s ret %n"),
            TernaryVmTrap.ArithmeticOverflow);
        var count = Parse("ti<12>", "%s: string = text.const \"AB\" %n: ti<12> = text.count %s ret %n");
        Trap(count, TernaryVmTrap.TirInstructionLimit, 1);
        Trap(count, TernaryVmTrap.TirInstructionLimit, 2);
        Match(count, 3);
    }

    [TestMethod]
    public void SourceComparisonConcatenationAndSlicingMatchInterpreter()
    {
        foreach (string source in new[]
        {
            """func main() -> trit { return "abc" <=> "abcd"; }""",
            """func main() -> bool { return "\u{10000}" > "\u{E000}"; }""",
            """func main() -> bool { return "é" == "e\u{301}"; }""",
            """func main() -> char { let s: string = "AB" + "😀Z"; return s[2]; }""",
            """func main() -> char { let s: string = "A😀B".slice(1, 1); return s[0]; }""",
            """func main() -> bool { return ("AB😀" + "Z").slice(2, 2) == "😀Z"; }""",
            """func main() -> bool { return "A".slice(1, 0) == ""; }"""
        })
            Match(TriadCompiler.Compile(source).Validated);
    }

    [TestMethod]
    public void ExplicitTirDynamicStringsRemainLiveAndUseScalarBoundaries()
    {
        var p = Parse("char", "%a: string = text.const \"AB😀\" %b: string = text.const \"Z\" " +
            "%c: string = text.concat %a,%b %start: ti<12> = const 2 %count: ti<12> = const 2 " +
            "%s: string = text.slice %c,%start,%count %i: ti<12> = const 0 %r: char = text.at %s,%i ret %r");
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = Match(p, reclaim: reclaim);
            Assert.AreEqual(4, vm.Heap.LiveCount);
        }
    }

    [TestMethod]
    public void SliceFaultMatchesInterpreter()
    {
        var p = Parse("ti<12>", "%s: string = text.const \"A😀\" %start: ti<27> = const 4294967296 " +
            "%count: ti<12> = const 0 %r: string = text.slice %s,%start,%count %n: ti<12> = text.count %r ret %n");
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        var vm = new ExpandedVmMachine(Compile(p).Image, enableStringServices: true);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100_000));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
        Assert.AreEqual(1, vm.Heap.LiveCount);
        vm.Heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void TargetGateAndDeferredTextOperationsFailClosed()
    {
        var p = Parse("ti<12>", "%s: string = text.const \"AB\" %n: ti<12> = text.count %s ret %n");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, expandedV5: true));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p, enableStringServices: true));
        var disabled = new ExpandedVmMachine(Compile(p).Image);
        Assert.AreEqual(TernaryVmStopReason.Trapped, disabled.Run(100_000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, disabled.Trap);

        foreach (var unsupported in new[]
        {
            Parse("string", "%s: string = text.const \"x\" ret %s"),
            Parse("ti<12>", "%v: ti<12> = const 1 %s: string = text.format %v %n: ti<12> = text.count %s ret %n"),
            Parse("ti<12>", "%n: ti<12> = const 1 %a: buf<string> = mem.alloc %n ret %n")
        })
            Assert.ThrowsExactly<NotSupportedException>(() => Compile(unsupported));
    }
}
