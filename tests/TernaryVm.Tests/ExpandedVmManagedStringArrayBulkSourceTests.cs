using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array bulk source behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayBulkSourceTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies modes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <param name="file">The file the scenario value supplied by this test or contract helper.</param>
    /// <param name="resolver">The resolver the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static IEnumerable<(Compilation Program, bool Adaptive, int Policy)> Modes(string source,
        bool bulk = true, string file = "<input>", Func<string,string>? resolver = null)
    {
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.ThreeHalves, bulk, file, resolver), false, 1);
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.Double, bulk, file, resolver), false, 2);
        yield return (TriadCompiler.CompileWithGrowingPush(source, ArrayGrowthPolicy.Triple, bulk, file, resolver), false, 3);
        yield return (TriadCompiler.CompileWithAdaptivePush(source, bulk, file, resolver), true, -1);
    }
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmArtifact Compile(ValidatedProgram p, bool adaptive, bool bulk = true, bool lastUse = false) =>
        TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, expandedStringLastUse: lastUse, enableAdaptivePush: adaptive, enableStringArrayBulkMutation: bulk);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="onePage">The one page the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, bool adaptive, bool bulk = true,
        bool profile = false, bool onePage = false)
    {
        int heapStart = (artifact.Image.Words.Count + Page - 1) / Page * Page;
        return new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            stackLimit: onePage ? heapStart + 2 * Page : ExpandedVmLayout.DefaultStackLimit,
            profileGrowth: profile, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableAdaptivePush: adaptive, enableStringArrayBulkMutation: bulk);
    }
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="onePage">The one page the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(ValidatedProgram p, long expected, bool adaptive,
        bool bulk = true, bool profile = false, bool onePage = false, bool lastUse = false)
    {
        Assert.AreEqual(expected, (long)new TirInterpreter().Run(p).Number);
        var vm = Machine(Compile(p, adaptive, bulk, lastUse), adaptive, bulk, profile, onePage);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        Assert.AreEqual(expected, ToInt64(vm.Snapshot().Registers[0]));
        Assert.IsNull(vm.Trap);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies compare source behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void CompareSource(string source, long expected)
    {
        var ordinary = TriadCompiler.Compile(source);
        Match(ordinary.Validated, expected, false, bulk: false);
        foreach (var (p, adaptive, _) in Modes(source, bulk: false))
            Match(p.Validated, expected, adaptive, bulk: false);
        foreach (var (p, adaptive, _) in Modes(source))
        {
            Match(p.Validated, expected, adaptive);
            Match(p.Validated, expected, adaptive, lastUse: true);
        }
    }
    /// <summary>Verifies bulk option is explicit and previous compiler modes remain exact controls behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkOptionIsExplicitAndPreviousCompilerModesRemainExactControls()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                a.push(a);
                let tail: [string] = a.pop(2);
                return a[0] == "A" && tail[1] == "B";
            }
            """;
        var ordinary = TriadCompiler.Compile(source);
        StringAssert.Contains(ordinary.TirText, "mem.concat");
        StringAssert.Contains(ordinary.TirText, "mem.slice");
        Match(ordinary.Validated, 1, false, bulk: false);
        foreach (var (legacy, adaptive, policy) in Modes(source, bulk: false))
        {
            var original = adaptive ? TriadCompiler.CompileWithAdaptivePush(source)
                : TriadCompiler.CompileWithGrowingPush(source, (ArrayGrowthPolicy)(policy - 1));
            Assert.AreEqual(original.TirText, legacy.TirText);
            StringAssert.Contains(legacy.TirText, "mem.concat");
            StringAssert.Contains(legacy.TirText, "mem.slice");
            Assert.IsFalse(legacy.TirText.Contains("mem.push.many", StringComparison.Ordinal));
            Assert.IsFalse(legacy.TirText.Contains("mem.pop.many", StringComparison.Ordinal));
            Match(legacy.Validated, 1, adaptive, bulk: false);
        }
        foreach (var (program, adaptive, policy) in Modes(source))
        {
            var ops = program.Program.Blocks.Values.SelectMany(b => b.Instructions).ToArray();
            Assert.AreEqual(policy, ops.OfType<PushManyOp>().Single().Policy);
            Assert.HasCount(1, ops.OfType<PopManyOp>().ToArray());
            Assert.IsFalse(ops.Any(op => op is BufferConcatOp or BufferSliceOp));
            // Both declarations retain their existing array-value copy boundary.
            Assert.HasCount(2, ops.OfType<BufferCopyOp>().ToArray());
            Match(program.Validated, 1, adaptive);
            Match(program.Validated, 1, adaptive, profile: true);
        }
    }
    /// <summary>Verifies scalar growth and non string bulk tir are unaffected by option behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarGrowthAndNonStringBulkTirAreUnaffectedByOption()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A"];
                a.push("B");
                let last: string = a.pop;
                var numbers: [ti<12>] = [1,2];
                numbers.push(numbers);
                let tail: [ti<12>] = numbers.pop(2);
                return a[0] == "A" && last == "B" && tail[1] == 2;
            }
            """;
        foreach (var pair in Modes(source, bulk: false).Zip(Modes(source)))
        {
            Assert.AreEqual(pair.First.Program.TirText, pair.Second.Program.TirText);
            // Interpreter-only check: the new flag must not broaden native
            // VM support for existing non-string bulk operations.
            Assert.AreEqual(1L, (long)new TirInterpreter().Run(pair.Second.Program.Validated).Number);
        }
    }
    /// <summary>Verifies self append nested pop empty and full pop preserve values and copies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SelfAppendNestedPopEmptyAndFullPopPreserveValuesAndCopies()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", "", "😀"];
                var saved: [string] = a.push(a);
                a.push(a.pop(2));
                let empty: [string] = a.pop(0);
                a.push(empty);
                let suffix: [string] = a.pop(a.count);
                a.push(["fresh"]);
                saved[0] = "changed";
                return (a[0] == "fresh" && saved[3] == "A" && saved[5] == "😀"
                    && suffix[0] == "A" && suffix[1] == "" && suffix[2] == "😀"
                    && suffix[3] == "A" && suffix[4] == "" && suffix[5] == "😀");
            }
            """;
        CompareSource(source, 1);
        CompareSource("""
            func main() -> bool {
                var a: [string] = ["A"];
                let tail: [string] = a.pop(a.push(a).count);
                a.push(["B"]);
                return a[0] == "B" && tail[0] == "A" && tail[1] == "A";
            }
            """, 1);
    }
    /// <summary>Verifies captured indexed parents survive bulk mutation and lazy branches behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapturedIndexedParentsSurviveBulkMutationAndLazyBranches()
    {
        foreach (string source in new[] {
            """
            func main() -> bool {
                var a: [string] = ["A", "B", "CC"];
                let seen: string = a[a.pop(1)[0].count];
                return seen == "CC" && a[1] == "B";
            }
            """,
            """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                a[1] = a.pop(1)[0];
                return a[0] == "A";
            }
            """,
            """
            func index(items: [string]) -> ti<12> { return 0; }
            func main() -> bool {
                var a: [string] = ["A"];
                a[index(a.push(a))] = "X";
                return a[0] == "A" && a[1] == "A";
            }
            """,
            """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                let sign: trit = 0;
                a[1] = sign : "X" : a.pop(1)[0] : "Y";
                return a[0] == "A";
            }
            """
        })
            CompareSource(source, 1);
    }
    /// <summary>Verifies capacity retained across pop and reappend in all policies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapacityRetainedAcrossPopAndReappendInAllPolicies()
    {
        const string source = """
            func main() -> ti<12> {
                var a: [string] = ["A", "B"];
                a.push(["C"]);
                a.pop(1);
                a.push([]);
                a.push(["D"]);
                return 0;
            }
            """;
        foreach (var (program, adaptive, policy) in Modes(source))
        {
            var p = program.Program;
            var blocks = p.Blocks.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var pop = blocks.Values.SelectMany(b => b.Instructions).OfType<PopManyOp>().Single();
            var exit = blocks.Single(pair => pair.Value.Terminator is Return);
            const string result = "%observed_capacity";
            blocks[exit.Key] = exit.Value with {
                Instructions = [.. exit.Value.Instructions, new CapacityOp(result, TirType.Ti(27), pop.Buffer)],
                Terminator = new Return(result)
            };
            var probe = TirValidator.Validate(p with { ReturnType = TirType.Ti(27), Blocks = blocks });
            long expected = policy == 1 ? 3 : policy == 2 ? 4 : 6;
            Match(probe, expected, adaptive, profile: true);
        }
    }
    /// <summary>Verifies computed word counts and signed bounds use bulk pop service behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ComputedWordCountsAndSignedBoundsUseBulkPopService()
    {
        const string computed = """
            func main() -> bool {
                var a: [string] = ["A", "B", "C"];
                var n: ti<27> = 1;
                n = n + 1;
                let tail: [string] = a.pop(n);
                return a[0] == "A" && tail[0] == "B" && tail[1] == "C";
            }
            """;
        Assert.AreEqual(1L, (long)new TirInterpreter().Run(TriadCompiler.Compile(computed).Validated).Number);
        foreach (var (p, adaptive, _) in Modes(computed))
            Match(p.Validated, 1, adaptive);

        foreach (long count in new[] { -1L, 3L, MaximumForWidth(27), -MaximumForWidth(27) })
        {
            string source = "func main() -> ti<12> { var a: [string] = [\"A\",\"B\"]; " +
                $"let n: ti<27> = {count}; a.pop(n); return 0; }}";
            foreach (var (p, adaptive, _) in Modes(source))
            {
                Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                    () => new TirInterpreter().Run(p.Validated)).Code);
                var vm = Machine(Compile(p.Validated, adaptive), adaptive);
                Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
                Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
                vm.Heap.ValidateAllocationInvariants();
            }
        }
    }
    /// <summary>Verifies repeating bulk source loop reclaims all homes within one page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatingBulkSourceLoopReclaimsAllHomesWithinOnePage()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", ""];
                var i: ti<12> = 0;
                while i < 100 {
                    a.push(a);
                    let tail: [string] = a.pop(2);
                    a[1] = tail[1];
                    i = i + 1;
                }
                return a[0] == "A" && a[1] == "";
            }
            """;
        foreach (var (program, adaptive, _) in Modes(source))
        {
            var plain = Match(program.Validated, 1, adaptive, onePage: true);
            var profiled = Match(program.Validated, 1, adaptive, profile: true, onePage: true);
            Assert.AreEqual(Page, profiled.Layout.GuardStart - profiled.Layout.HeapStart);
            Assert.AreEqual(plain.MachineSteps, profiled.MachineSteps);
            Assert.IsLessThanOrEqualTo(150, profiled.GrowthMetrics!.PeakLogicalHeapWords);
        }
    }
    /// <summary>Verifies imported functions and file overloads use selected bulk mode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedFunctionsAndFileOverloadsUseSelectedBulkMode()
    {
        const string source = "import Outer; func main() -> bool { return Outer.value(); }";
        var modules = new Dictionary<string,string>
        {
            ["Outer"] = "import Inner; public func value() -> bool { return Inner.value(); }",
            ["Inner"] = """
                public func value() -> bool {
                    var a: [string] = ["A", "😀"];
                    a.push(a);
                    let tail: [string] = a.pop(2);
                    return a[0] == "A" && tail[1] == "😀";
                }
                """
        };
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string entry = Path.Combine(directory, "Main.triad");
            File.WriteAllText(entry, source);
            foreach (var (name, module) in modules)
                File.WriteAllText(Path.Combine(directory, name + ".triad"), module);
            foreach (var (p, adaptive, policy) in Modes(source, file: entry, resolver: name => modules[name]))
            {
                var fromFile = adaptive ? TriadCompiler.CompileFileWithAdaptivePush(entry, true)
                    : TriadCompiler.CompileFileWithGrowingPush(entry, (ArrayGrowthPolicy)(policy - 1), true);
                Assert.AreEqual(p.TirText, fromFile.TirText);
                Assert.AreEqual(policy, p.Program.Blocks.Values.SelectMany(b => b.Instructions)
                    .OfType<PushManyOp>().Single().Policy);
                Match(fromFile.Validated, 1, adaptive);
            }
        }
        finally { Directory.Delete(directory, true); }
    }
    /// <summary>Verifies source option requires matching backend and guest capabilities behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceOptionRequiresMatchingBackendAndGuestCapabilities()
    {
        const string source = "func main() -> ti<12> { var a: [string] = [\"A\"]; a.push(a); return 0; }";
        foreach (var (p, adaptive, _) in Modes(source))
        {
            Assert.ThrowsExactly<NotSupportedException>(() => Compile(p.Validated, adaptive, bulk: false));
            var vm = Machine(Compile(p.Validated, adaptive), adaptive, bulk: false);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, vm.Trap);
            vm.Heap.ValidateAllocationInvariants();
        }
        var adaptiveProgram = TriadCompiler.CompileWithAdaptivePush(source, true).Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(adaptiveProgram, false));
        var missingAdaptive = Machine(Compile(adaptiveProgram, true), false);
        Assert.AreEqual(TernaryVmStopReason.Trapped, missingAdaptive.Run(100000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, missingAdaptive.Trap);
        missingAdaptive.Heap.ValidateAllocationInvariants();
    }
}
