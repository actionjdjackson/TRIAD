using Triad.Float;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm float array growth behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmFloatArrayGrowthTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly (string Type, string Alias, int Tag, FloatFormat Format)[] Formats =
        [("tf<18,9>", "float", 30, new(18, 9)), ("tf<21,6>", "floatp", 31, new(21, 6))];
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
    /// <summary>Verifies packed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Packed(TernaryFloat f) => ToInt64(TernaryVmFloatCodec.EncodeReference(f));
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(ValidatedProgram p, bool reclaim = false, bool adaptive = false, bool profile = false)
    {
        var expected = new TirInterpreter().Run(p);
        var artifact = TernaryVmBackend.Compile(p, expandedV5: true, expandedStaticReclamation: reclaim, enableAdaptivePush: adaptive);
        var vm = new ExpandedVmMachine(artifact.Image, profileGrowth: profile, enableAdaptivePush: adaptive);
        if (profile && adaptive) vm.Heap.AdaptiveMetrics = new();
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
        Assert.AreEqual(expected.Float is { } f ? Packed(f) : (long)expected.Number,
            ToInt64(vm.Snapshot().Registers[0]));
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies array capacity syntax uses protected float buffers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArrayCapacitySyntaxUsesProtectedFloatBuffers()
    {
        foreach(string suffix in new[]{"3", "3!"})
        {
            string source = "func main() -> float { var a: float["+suffix+"] = [1.5]; a.push(2.5); return a[1]; }";
            Match(TriadCompiler.Compile(source).Validated,adaptive:true);
        }
        var fixedLength = TriadCompiler.Compile("func main() -> float { var a: float[3=] = []; return a[2]; }");
        Match(fixedLength.Validated);
    }
    /// <summary>Verifies bounded push pop preserve canonical words and sentinels behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundedPushPopPreserveCanonicalWordsAndSentinels()
    {
        foreach (var (type, _, tag, _) in Formats)
        foreach (int length in new[] { 0, Page - 4, Page - 3 })
        foreach (string constant in new[] { "0,1,evenrank", "-7,2,evenrank", "nan", "pinf", "ninf" })
        {
            var p = Parse(type, $"%n: ti<27> = const {length} %c: ti<27> = const {length + 1} " +
                $"%a: buf<{type}> = mem.alloc.fixed %n,%c %v: {type} = fconst {constant} " +
                $"mem.push.inplace %a,%v %r: {type} = mem.pop %a ret %r");
            var vm = Match(p);
            var f = new TirInterpreter().Run(p).Float!;
            Assert.AreEqual((long)length, Read(vm, 0));
            Assert.AreEqual(length + 1L, Read(vm, 1));
            Assert.AreEqual((long)-tag, Read(vm, 2));
            Assert.AreEqual(f.IsZero ? 0L : Packed(f), Read(vm, length + 3));
            Assert.AreEqual(length >= Page - 3 ? 2 : 1, vm.Heap.ResidentPages);
            Assert.AreEqual(0, Match(p, true).Heap.LiveCount);
        }
    }
    /// <summary>Verifies pop untouched zero and overwrite dirty spare before publishing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopUntouchedZeroAndOverwriteDirtySpareBeforePublishing()
    {
        foreach (var (type, _, _, format) in Formats)
        {
            var p = Parse(type, $"%n: ti<27> = const {Page} %a: buf<{type}> = mem.alloc %n " +
                $"%zero: {type} = mem.pop %a %v: {type} = fconst -7,2,evenrank mem.push.inplace %a,%v " +
                $"%old: {type} = mem.pop %a mem.push.inplace %a,%zero %r: {type} = mem.pop %a ret %r");
            var vm = Match(p);
            Assert.AreEqual((long)Page - 1, Read(vm, 0));
            Assert.AreEqual(0L, Read(vm, Page + 2));
            Assert.AreEqual(Packed(TernaryFloat.Finite(format, 0, format.Emin)), ToInt64(vm.Snapshot().Registers[0]));
        }
    }
    /// <summary>Verifies reserve moves only live cells and retains aliases and copy independence behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReserveMovesOnlyLiveCellsAndRetainsAliasesAndCopyIndependence()
    {
        foreach (var (type, _, tag, _) in Formats)
        {
            var p = Parse(type, $"%n: ti<27> = const {Page} %c: ti<27> = const {3 * Page} %i: ti<27> = const 0 " +
                $"%a: buf<{type}> = mem.alloc %n %v: {type} = fconst 7,2,evenrank mem.store %a,%i,%v " +
                $"%b: buf<{type}> = mem.copy %a br join(%a,%a,%b) " +
                $"join(%x: buf<{type}>,%y: buf<{type}>,%copy: buf<{type}>): " +
                $"mem.reserve %x,%c mem.push.inplace %y,%v %new: {type} = mem.load %x,%n " +
                $"%old: {type} = mem.load %copy,%i %r: {type} = fadd %new,%old,evenrank ret %r");
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = Match(p, reclaim, profile: true);
                Assert.AreEqual(2, vm.Heap.LiveCount);
                Assert.AreEqual(Page + 1L, Read(vm, 0));
                Assert.AreEqual(3L * Page, Read(vm, 1));
                Assert.AreEqual((long)tag, Read(vm, 2));
                Assert.AreEqual((long)Page, Read(vm, 0, 1));
                Assert.AreEqual((long)Page, Read(vm, 1, 1));
                Assert.AreEqual(Read(vm, 3, 1), Read(vm, Page + 3));
                Assert.AreEqual(0L, Read(vm, Page + 4));
                Assert.AreEqual(1L, vm.GrowthMetrics!.Relocations);
            }
        }
    }
    /// <summary>Verifies source float growth modes and nested pop agree with interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceFloatGrowthModesAndNestedPopAgreeWithInterpreter()
    {
        foreach (var (_, alias, _, _) in Formats)
        {
            string source = $$"""
                func main() -> {{alias}} {
                    var a: [{{alias}}] = [1.5, 0.0];
                    a.push(-3.0);
                    a.push(a.pop);
                    a.push(2.0);
                    return a[0] + a[1] + a[2] + a[3];
                }
                """;
            var ordinary = TriadCompiler.Compile(source);
            StringAssert.Contains(ordinary.TirText, "mem.concat");
            var adaptive = TriadCompiler.CompileWithAdaptivePush(source);
            StringAssert.Contains(adaptive.TirText, "mem.push.adaptive");
            StringAssert.Contains(adaptive.TirText, "mem.pop");
            var reference = new TirInterpreter().Run(ordinary.Validated);
            Assert.AreEqual(reference, new TirInterpreter().Run(adaptive.Validated));
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(adaptive.Validated, expandedV5: true));
            var disabled = new ExpandedVmMachine(TernaryVmBackend.Compile(adaptive.Validated,
                expandedV5: true, enableAdaptivePush: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Trapped, disabled.Run(100000));
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, disabled.Trap);
            foreach (bool reclaim in new[] { false, true })
            {
                var plain = Match(adaptive.Validated, reclaim, adaptive: true);
                var profiled = Match(adaptive.Validated, reclaim, adaptive: true, profile: true);
                Assert.AreEqual(plain.MachineSteps, profiled.MachineSteps);
                Assert.AreEqual(plain.Heap.LiveWords, profiled.Heap.LiveWords);
                var m = profiled.Heap.AdaptiveMetrics!;
                Assert.AreEqual(3L, m.Attempts);
                Assert.AreEqual(1L, m.GrowthSuccesses);
                Assert.AreEqual(2L, m.SpareSuccesses);
                Assert.AreEqual(0L, m.Failures);
                foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
                {
                    var fixedFactor = TriadCompiler.CompileWithGrowingPush(source, policy);
                    StringAssert.Contains(fixedFactor.TirText, "mem.reserve");
                    Assert.AreEqual(reference, new TirInterpreter().Run(fixedFactor.Validated));
                    Match(fixedFactor.Validated, reclaim, profile: true);
                }
            }
        }
    }
    /// <summary>Verifies fixed capacity failure and empty pop do not change length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedCapacityFailureAndEmptyPopDoNotChangeLength()
    {
        foreach (var (type, _, tag, _) in Formats)
        foreach (var (effect, length, adaptive) in new[] {
            ("mem.push.inplace %a,%v ret %v", 1, false),
            ("mem.push.adaptive %a,%v ret %v", 1, true),
            ("mem.reserve %a,%two ret %v", 1, false),
            ($"%r: {type} = mem.pop %a ret %r", 0, false) })
        {
            var p = Parse(type, $"%n: ti<27> = const {length} %c: ti<27> = const 1 %two: ti<27> = const 2 " +
                $"%a: buf<{type}> = mem.alloc.fixed %n,%c %v: {type} = fconst 0,1,evenrank " + effect);
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p)).Code);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                enableAdaptivePush: adaptive).Image, enableAdaptivePush: adaptive);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            Assert.AreEqual((long)length, Read(vm, 0));
            Assert.AreEqual(1L, Read(vm, 1));
            Assert.AreEqual((long)-tag, Read(vm, 2));
            Assert.AreEqual(0L, Read(vm, 3));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies malformed pop does not publish shorter length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedPopDoesNotPublishShorterLength()
    {
        foreach (var (type, _, tag, _) in Formats)
        {
            var p = Parse(type, $"%n: ti<27> = const 1 %a: buf<{type}> = mem.alloc %n %r: {type} = mem.pop %a ret %r");
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            for (int step = 0; step < 1000 && (vm.Heap.LiveCount == 0 || Read(vm, 2) != tag); step++) vm.Step();
            Assert.AreEqual((long)tag, Read(vm, 2));
            vm.Heap.Write(new ExpandedVmHandle(0, 1), 3, FromInt64(1));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, vm.Trap);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(1L, Read(vm, 3));
        }
    }
}
