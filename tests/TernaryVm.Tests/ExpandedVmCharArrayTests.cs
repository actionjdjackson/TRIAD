using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm char array behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmCharArrayTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private const int Tag = ExpandedVmMemoryProfile.CharArrayTag;
    private static readonly int[] Scalars = [0, 65, 0xD7FF, 0xE000, 0x1F600, 0x10FFFF];
    /// <summary>Verifies literal behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="scalar">The scalar the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string Literal(int scalar) => "'\\u{" + scalar.ToString("X") + "}'";
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Parse(string type, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{entry: {body}}}");
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Read(ExpandedVmMachine vm, int offset, int id = 0) =>
        ToInt64(vm.Heap.Read(new ExpandedVmHandle(id, 1), offset));
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(ValidatedProgram p, bool reclaim = false,
        bool adaptive = false, bool profile = false)
    {
        var expected = new TirInterpreter().Run(p);
        var artifact = TernaryVmBackend.Compile(p, expandedV5: true,
            expandedStaticReclamation: reclaim, enableAdaptivePush: adaptive);
        var vm = new ExpandedVmMachine(artifact.Image, enableAdaptivePush: adaptive);
        if (profile) vm.Heap.AdaptiveMetrics = new();
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(200000));
        Assert.IsNull(vm.Trap);
        Assert.AreEqual(expected.Type == TirType.Char ? (long)char.ConvertToUtf32(expected.Text!, 0) :
            (long)expected.Number, ToInt64(vm.Snapshot().Registers[0]));
        Assert.AreEqual(TernaryVmResultFormat.Raw, artifact.Image.ResultFormat);
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies scalar unicode comparison selection and block transfer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarUnicodeComparisonSelectionAndBlockTransfer()
    {
        foreach (var (a, b) in new[] { (0, 0x10FFFF), (0x1F600, 0xD7FF), (65, 65) })
        {
            var p = Parse("char", $"%a: char = text.const {Literal(a)} %b: char = text.const {Literal(b)} " +
                "%cmp: trit = text.cmp3 %a,%b %z: char = text.const '\\u{0}' " +
                "%r: char = tselect3 %cmp,%a,%z,%b br result(%r) result(%v: char): ret %v");
            Match(p);
        }
    }
    /// <summary>Verifies fresh nul cells and sparse copies use only header frames behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FreshNulCellsAndSparseCopiesUseOnlyHeaderFrames()
    {
        var p = Parse("char", $"%n: ti<27> = const {2 * Page - 3} %i: ti<27> = const {Page} " +
            "%a: buf<char> = mem.alloc %n %b: buf<char> = mem.copy %a %r: char = mem.load %b,%i ret %r");
        var vm = Match(p);
        Assert.AreEqual(2, vm.Heap.ResidentPages);
        for (int id = 0; id < 2; id++)
        {
            Assert.AreEqual((long)Tag, Read(vm, 2, id));
            Assert.AreEqual(0L, Read(vm, Page + 3, id));
        }
        Assert.AreEqual(0, Match(p, true).Heap.LiveCount);
    }
    /// <summary>Verifies exact unicode store load copy and comparison at page boundary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactUnicodeStoreLoadCopyAndComparisonAtPageBoundary()
    {
        foreach (int scalar in Scalars)
        {
            var p = Parse("trit", $"%n: ti<27> = const {Page} %i: ti<27> = const {Page - 3} " +
                $"%a: buf<char> = mem.alloc %n %v: char = text.const {Literal(scalar)} " +
                "mem.store %a,%i,%v %b: buf<char> = mem.copy %a %z: char = text.const '\\u{0}' " +
                "mem.store %a,%i,%z %r: char = mem.load %b,%i %c: trit = text.cmp3 %r,%v ret %c");
            var vm = Match(p);
            Assert.AreEqual(0L, Read(vm, Page));
            Assert.AreEqual((long)scalar, Read(vm, Page, 1));
            Assert.AreEqual(0L, ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(0, Match(p, true).Heap.LiveCount);
        }
    }
    /// <summary>Verifies bounded push pop and fixed header preserve unicode word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundedPushPopAndFixedHeaderPreserveUnicodeWord()
    {
        foreach (int scalar in Scalars)
        {
            var p = Parse("char", $"%n: ti<27> = const {Page - 3} %c: ti<27> = const {Page - 2} " +
                $"%a: buf<char> = mem.alloc.fixed %n,%c %v: char = text.const {Literal(scalar)} " +
                "mem.push.inplace %a,%v %r: char = mem.pop %a ret %r");
            var vm = Match(p);
            Assert.AreEqual(Page - 3L, Read(vm, 0));
            Assert.AreEqual(Page - 2L, Read(vm, 1));
            Assert.AreEqual((long)-Tag, Read(vm, 2));
            Assert.AreEqual((long)scalar, Read(vm, Page));
            Assert.AreEqual(2, vm.Heap.ResidentPages); // Explicit NUL append also writes.
            Assert.AreEqual(0, Match(p, true).Heap.LiveCount);
        }
    }
    /// <summary>Verifies adaptive and fixed factor source push share typed semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveAndFixedFactorSourcePushShareTypedSemantics()
    {
        const string source = """
            func main() -> char {
                var a: [char] = ['A', 'β', '三'];
                var b: [char] = a;
                a.push('😀');
                a[0] = '\u{0}';
                let c: char = a.pop();
                b.push(c);
                return b.pop();
            }
            """;
        var adaptive = TriadCompiler.CompileWithAdaptivePush(source);
        StringAssert.Contains(adaptive.TirText, "mem.push.adaptive");
        StringAssert.Contains(adaptive.TirText, "mem.pop");
        Assert.AreEqual("😀", new TirInterpreter().Run(adaptive.Validated).Text);
        foreach (bool reclaim in new[] { false, true })
        {
            var plain = Match(adaptive.Validated, reclaim, true);
            var profiled = Match(adaptive.Validated, reclaim, true, true);
            Assert.AreEqual(plain.MachineSteps, profiled.MachineSteps);
            Assert.AreEqual(2L, profiled.Heap.AdaptiveMetrics!.GrowthSuccesses);
            Assert.AreEqual(2L, profiled.Heap.AdaptiveMetrics!.Attempts);
            foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
            {
                var fixedFactor = TriadCompiler.CompileWithGrowingPush(source, policy);
                StringAssert.Contains(fixedFactor.TirText, "mem.reserve");
                Match(fixedFactor.Validated, reclaim);
            }
        }
    }
    /// <summary>Verifies reserve and adaptive push preserve aliases and independent copy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReserveAndAdaptivePushPreserveAliasesAndIndependentCopy()
    {
        var p = Parse("char", "%n: ti<27> = const 1 %c: ti<27> = const 2 %i: ti<27> = const 0 " +
            "%a: buf<char> = mem.alloc %n %b: buf<char> = mem.copy %a " +
            "%v: char = text.const 'β' br aliases(%a,%a,%b) " +
            "aliases(%x: buf<char>,%y: buf<char>,%z: buf<char>): " +
            "mem.reserve %x,%c mem.store %x,%i,%v mem.push.adaptive %y,%v " +
            "%r: char = mem.pop %x ret %r");
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = Match(p, reclaim, true);
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(2L, Read(vm, 1));
            Assert.AreEqual(946L, Read(vm, 3));
            Assert.AreEqual(0L, Read(vm, 3, 1));
        }
    }
    /// <summary>Verifies bounds and fixed capacity failure do not publish mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundsAndFixedCapacityFailureDoNotPublishMutation()
    {
        foreach (var (effect, length, adaptive) in new[]
        {
            ("mem.push.inplace %a,%v ret %v", 1, false),
            ("mem.push.adaptive %a,%v ret %v", 1, true),
            ("mem.reserve %a,%two ret %v", 1, false),
            ("%r: char = mem.pop %a ret %r", 0, false),
            ("%r: char = mem.load %a,%two ret %r", 1, false),
            ("mem.store %a,%two,%v ret %v", 1, false)
        })
        {
            var p = Parse("char", $"%n: ti<27> = const {length} %one: ti<27> = const 1 %two: ti<27> = const 2 " +
                "%a: buf<char> = mem.alloc.fixed %n,%one %v: char = text.const 'A' " + effect);
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p)).Code);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                enableAdaptivePush: adaptive).Image, enableAdaptivePush: adaptive);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            Assert.AreEqual((long)length, Read(vm, 0));
            Assert.AreEqual(1L, Read(vm, 1));
            Assert.AreEqual((long)-Tag, Read(vm, 2));
            Assert.AreEqual(0L, Read(vm, 3));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies malformed raw characters trap on load pop and copy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedRawCharactersTrapOnLoadPopAndCopy()
    {
        foreach (int invalid in new[] { -1, 0xD800, 0xDFFF, 0x110000 })
        foreach (string effect in new[]
        {
            "%r: char = mem.load %a,%i ret %r",
            "%r: char = mem.pop %a ret %r",
            "%b: buf<char> = mem.copy %a %r: char = mem.load %b,%i ret %r"
        })
        {
            var p = Parse("char", "%n: ti<27> = const 1 %i: ti<27> = const 0 %a: buf<char> = mem.alloc %n " + effect);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            for (int step = 0; step < 1000 && (vm.Heap.LiveCount == 0 || Read(vm, 2) != Tag); step++) vm.Step();
            Assert.AreEqual((long)Tag, Read(vm, 2));
            vm.Heap.Write(new ExpandedVmHandle(0, 1), 3, FromInt64(invalid));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, vm.Trap);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual((long)invalid, Read(vm, 3));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies string arrays and legacy mutation remain rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StringArraysAndLegacyMutationRemainRejected()
    {
        var strings = Parse("ti<27>", "%n: ti<27> = const 1 %a: buf<string> = mem.alloc %n %r: ti<27> = mem.len %a ret %r");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(strings, expandedV5: true));
        var chars = Parse("char", "%n: ti<27> = const 1 %a: buf<char> = mem.alloc %n %v: char = text.const 'A' " +
            "mem.push.adaptive %a,%v ret %v");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(chars, expandedV5: true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(chars));
    }
}
