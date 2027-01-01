using Triad.Architecture;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array source growth behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArraySourceGrowthTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies modes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static IEnumerable<(Compilation Program, bool Adaptive, int Capacity)> Modes(string source)
    {
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.ThreeHalves), false, 3);
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.Double), false, 4);
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.Triple), false, 6);
        yield return (TriadCompiler.CompileWithAdaptivePush(source), true, 6);
    }
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmArtifact Compile(ValidatedProgram p, bool adaptive) =>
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
        int heapStart = (artifact.Image.Words.Count + Page - 1) / Page * Page;
        int stackLimit = onePage ? heapStart + 2 * Page : ExpandedVmLayout.DefaultStackLimit;
        var vm = new ExpandedVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            stackLimit: stackLimit, profileGrowth: profile, enableAdaptivePush: adaptive,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true);
        if (adaptive && profile) vm.Heap.ManagedStringArrayAdaptiveMetrics = new();
        return vm;
    }
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="onePage">The one page the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(ValidatedProgram p, long value, bool adaptive, bool profile = false,
        bool onePage = false)
    {
        var reference = new TirInterpreter().Run(p);
        Assert.AreEqual(value, reference.Type == TirType.Char
            ? char.ConvertToUtf32(reference.Text!, 0) : (long)reference.Number);
        var vm = Machine(Compile(p, adaptive), adaptive, profile, onePage);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        Assert.AreEqual(value, ToInt64(vm.Snapshot().Registers[0]));
        Assert.IsNull(vm.Trap);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies source modes preserve default and use typed scalar mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceModesPreserveDefaultAndUseTypedScalarMutation()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", ""];
                var copy: [string] = a.push("😀");
                a.push(a.pop);
                copy[0] = "changed";
                let popped: string = a.pop();
                a.push("B");
                return a[0] == "A" && a[1] == "" && a[2] == "B" && copy[2] == "😀" && popped == "😀";
            }
            """;
        var ordinary = TriadCompiler.Compile(source);
        StringAssert.Contains(ordinary.TirText, "mem.concat");
        StringAssert.Contains(ordinary.TirText, "mem.slice");
        Assert.IsFalse(ordinary.TirText.Contains("mem.pop ", StringComparison.Ordinal));
        Assert.IsFalse(ordinary.TirText.Contains("mem.push.adaptive", StringComparison.Ordinal));
        Assert.IsFalse(ordinary.TirText.Contains("mem.push.inplace", StringComparison.Ordinal));
        var expected = new TirInterpreter().Run(ordinary.Validated);
        Assert.AreEqual(1L, (long)expected.Number);
        foreach (var (program, adaptive, _) in Modes(source))
        {
            StringAssert.Contains(program.TirText, "mem.pop ");
            Assert.IsFalse(program.TirText.Contains("mem.concat", StringComparison.Ordinal));
            Assert.IsFalse(program.TirText.Contains("mem.slice", StringComparison.Ordinal));
            if (adaptive)
            {
                StringAssert.Contains(program.TirText, "mem.push.adaptive");
                Assert.IsFalse(program.TirText.Contains("mem.reserve", StringComparison.Ordinal));
            }
            else
            {
                StringAssert.Contains(program.TirText, "mem.reserve");
                StringAssert.Contains(program.TirText, "mem.push.inplace");
            }
            Assert.AreEqual(expected, new TirInterpreter().Run(program.Validated));
            foreach (bool profile in new[] { false, true })
                Match(program.Validated, 1, adaptive, profile);
        }
    }
    /// <summary>Verifies capacity policies and pop reuse are observable in generated tir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapacityPoliciesAndPopReuseAreObservableInGeneratedTir()
    {
        const string source = """
            func main() -> ti<12> {
                var a: [string] = ["A", "B"];
                a.push("C");
                a.pop;
                a.push("D");
                return 0;
            }
            """;
        foreach (var (compilation, adaptive, expectedCapacity) in Modes(source))
        {
            var p = compilation.Program;
            var blocks = p.Blocks.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var pop = blocks.Values.SelectMany(block => block.Instructions).OfType<PopOp>().Single();
            var exit = blocks.Single(pair => pair.Value.Terminator is Return);
            // Observe actual capacity of the receiver rather than deriving
            // it from push counts. No source capacity accessor is added.
            const string result = "%observed_capacity";
            blocks[exit.Key] = exit.Value with {
                Instructions = [.. exit.Value.Instructions, new CapacityOp(result, TirType.Ti(27), pop.Buffer)],
                Terminator = new Return(result)
            };
            var probe = TirValidator.Validate(p with { ReturnType = TirType.Ti(27), Blocks = blocks });
            var vm = Match(probe, expectedCapacity, adaptive, profile: true);
            if (adaptive)
            {
                var metrics = vm.Heap.ManagedStringArrayAdaptiveMetrics!;
                Assert.AreEqual(2L, metrics.Attempts);
                Assert.AreEqual(1L, metrics.GrowthSuccesses);
                Assert.AreEqual(1L, metrics.SpareSuccesses);
                Assert.AreEqual(1L, metrics.Triple);
            }
            else
            {
                StringAssert.Contains(compilation.TirText,
                    $"const {ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity - 1}");
                Assert.AreEqual(1L, vm.GrowthMetrics!.Requests);
                Assert.AreEqual(1L, vm.GrowthMetrics!.Relocations);
            }
        }
    }
    /// <summary>Verifies captured index reads and writes preserve pre mutation parent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapturedIndexReadsAndWritesPreservePreMutationParent()
    {
        foreach (string source in new[] {
            """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                a[0] = a.pop;
                return a[0] == "A";
            }
            """,
            """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                a[1] = a.pop;
                return a[0] == "A";
            }
            """,
            """
            func main() -> bool {
                var a: [string] = ["A", "B", "CC"];
                let captured: string = a[a.pop.count];
                return captured == "CC" && a[1] == "B";
            }
            """,
            """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                let sign: trit = 0;
                a[0] = sign : "X" : a.pop : "Y";
                return a[0] == "A";
            }
            """,
            """
            func index(items: [string]) -> ti<12> { return 0; }
            func main() -> bool {
                var a: [string] = ["A"];
                a[index(a.push("B"))] = "X";
                return a[0] == "A" && a[1] == "B";
            }
            """
        })
        {
            var reference = new TirInterpreter().Run(TriadCompiler.Compile(source).Validated);
            Assert.AreEqual(1L, (long)reference.Number);
            foreach (var (program, adaptive, _) in Modes(source))
            {
                Assert.AreEqual(reference, new TirInterpreter().Run(program.Validated));
                Match(program.Validated, 1, adaptive);
            }
        }
    }
    /// <summary>Verifies empty string and repeated pop push reuse bounded heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyStringAndRepeatedPopPushReuseBoundedHeap()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = [];
                a.push("");
                a.push("😀");
                var i: ti<12> = 0;
                while i < 200 {
                    let last: string = a.pop;
                    a.push(last);
                    i = i + 1;
                }
                let last: string = a.pop;
                let zero: string = a.pop;
                a.push(zero);
                return last == "😀" && a[0] == "";
            }
            """;
        Assert.AreEqual(1L, (long)new TirInterpreter().Run(TriadCompiler.Compile(source).Validated).Number);
        foreach (var (program, adaptive, _) in Modes(source))
        {
            var plain = Match(program.Validated, 1, adaptive, onePage: true);
            var profiled = Match(program.Validated, 1, adaptive, profile: true, onePage: true);
            Assert.AreEqual(Page, profiled.Layout.GuardStart - profiled.Layout.HeapStart);
            Assert.AreEqual(plain.MachineSteps, profiled.MachineSteps);
            Assert.IsLessThanOrEqualTo(100, profiled.GrowthMetrics!.PeakLogicalHeapWords);
            if (adaptive)
            {
                var metrics = profiled.Heap.ManagedStringArrayAdaptiveMetrics!;
                Assert.AreEqual(203L, metrics.Attempts);
                Assert.AreEqual(2L, metrics.GrowthSuccesses);
                Assert.AreEqual(201L, metrics.SpareSuccesses);
            }
            else Assert.AreEqual(2L, profiled.GrowthMetrics!.Relocations);
        }
    }
    /// <summary>Verifies empty pop and capability gates fail closed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyPopAndCapabilityGatesFailClosed()
    {
        const string empty = "func main() -> ti<12> { var a: [string] = []; a.pop; return 0; }";
        foreach (var (program, adaptive, _) in Modes(empty))
        {
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(program.Validated)).Code);
            var vm = Machine(Compile(program.Validated, adaptive), adaptive, false);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            vm.Heap.ValidateAllocationInvariants();
        }

        const string source = "func main() -> ti<12> { var a: [string] = []; a.push(\"x\"); return 0; }";
        var adaptiveProgram = TriadCompiler.CompileWithAdaptivePush(source).Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(adaptiveProgram, false));
        var missingAdaptive = Machine(Compile(adaptiveProgram, true), false, false);
        Assert.AreEqual(TernaryVmStopReason.Trapped, missingAdaptive.Run(100000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, missingAdaptive.Trap);
        missingAdaptive.Heap.ValidateAllocationInvariants();

        var fixedProgram = TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.Double).Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(fixedProgram,
            expandedV5: true, enableStringServices: true, enableStringOwnership: true));
        Match(fixedProgram, 0, false);
    }
    /// <summary>Verifies bulk operations still use existing copy based lowering behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkOperationsStillUseExistingCopyBasedLowering()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                a.push(a);
                let removed: [string] = a.pop(2);
                return a[0] == "A" && removed[1] == "B";
            }
            """;
        var expected = new TirInterpreter().Run(TriadCompiler.Compile(source).Validated);
        Assert.AreEqual(1L, (long)expected.Number);
        foreach (var (program, _, _) in Modes(source))
        {
            StringAssert.Contains(program.TirText, "mem.concat");
            StringAssert.Contains(program.TirText, "mem.slice");
            Assert.IsFalse(program.TirText.Contains("mem.push.inplace", StringComparison.Ordinal));
            Assert.IsFalse(program.TirText.Contains("mem.push.adaptive", StringComparison.Ordinal));
            Assert.IsFalse(program.TirText.Contains("mem.pop ", StringComparison.Ordinal));
            Assert.AreEqual(expected, new TirInterpreter().Run(program.Validated));
        }
    }
}
