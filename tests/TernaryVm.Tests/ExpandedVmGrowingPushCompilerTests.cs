using System.Numerics;
using System.Text.RegularExpressions;
using Triad.Tir.Text;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm growing push compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmGrowingPushCompilerTests
{
    /// <summary>Verifies explicit compiler policies agree behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExplicitCompilerPoliciesAgree()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = []; a.push(4); a.push(7); a.push(9);  return a[0] + a[1] + a[2]; }";
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            StringAssert.Contains(compilation.TirText, "mem.reserve");
            StringAssert.Contains(compilation.TirText, "mem.push.inplace");
            Assert.AreEqual(new BigInteger(20), new TirInterpreter().Run(compilation.Validated).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                    expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual(20L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            }
        }
    }
    /// <summary>Verifies ordinary compilation retains legacy lowering behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OrdinaryCompilationRetainsLegacyLowering()
    {
        var compilation = TriadCompiler.Compile("func main() -> ti<12> { var a: [ti<12>] = [1]; a.push(2); return a[1]; }");
        StringAssert.Contains(compilation.TirText, "mem.concat");
        Assert.IsFalse(compilation.TirText.Contains("mem.reserve", StringComparison.Ordinal));
    }
    /// <summary>Verifies experimental scalar pop uses in place lowering behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExperimentalScalarPopUsesInPlaceLowering()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = [1,2,3]; let x: ti<12> = a.pop; return x * 10 + a[1]; }";
        var ordinary = TriadCompiler.Compile(source);
        StringAssert.Contains(ordinary.TirText, "mem.slice");
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            StringAssert.Contains(compilation.TirText, "mem.pop");
            Assert.IsFalse(compilation.TirText.Contains("mem.slice", StringComparison.Ordinal));
        }
        CheckProgram(source, 32, verifyVm: true);
    }
    /// <summary>Verifies scalar pop retains grown capacity and reuses vacated slot behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarPopRetainsGrownCapacityAndReusesVacatedSlot()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); a.push(4); let x: ti<12> = a.pop; a.push(9); return x * 10 + a[3]; }";
        foreach (var (policy, capacity) in new[] { (ArrayGrowthPolicy.ThreeHalves, 5L), (ArrayGrowthPolicy.Double, 4L), (ArrayGrowthPolicy.Triple, 9L) })
        {
            var p = TriadCompiler.CompileWithGrowingPush(source, policy).Validated;
            Assert.AreEqual(new BigInteger(49), new TirInterpreter().Run(p).Number);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: false).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(49L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            var h = new ExpandedVmHandle(1, 1);
            Assert.AreEqual(4L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
            Assert.AreEqual(capacity, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(i == 3 ? 9L : i + 1L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, i + 3)));
        }
    }
    /// <summary>Verifies scalar pop underflow preserves empty array capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarPopUnderflowPreservesEmptyArrayCapacity()
    {
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        foreach (bool drain in new[] { false, true })
        {
            string source = "func main() -> ti<12> { var a: [ti<12>] = []; " +
                (drain ? "a.push(7); let x: ti<12> = a.pop; " : "") + "return a.pop; }";
            var p = TriadCompiler.CompileWithGrowingPush(source, policy).Validated;
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                    expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
                Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
                if (!reclaim)
                {
                    var h = new ExpandedVmHandle(1, 1);
                    Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
                    Assert.AreEqual(drain ? 1L : 0L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
                }
            }
        }
    }
    /// <summary>Verifies assignment copies remain independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AssignmentCopiesRemainIndependent()
    {
        CheckSemantics("var a: [ti<12>] = [1,2]; var b: [ti<12>] = a; a.push(3); b.push(9); return a[2] + b[2] * 10;", 93);
    }
    /// <summary>Verifies assigned push result remains independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AssignedPushResultRemainsIndependent()
    {
        CheckSemantics("var a: [ti<12>] = [1,2]; var b: [ti<12>] = a.push(3); a.push(4); b.push(9); return a[3] + b[3] * 10;", 94);
    }
    /// <summary>Verifies repeated growth preserves independent snapshots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedGrowthPreservesIndependentSnapshots()
    {
        CheckSemantics("var a: [ti<12>] = []; a.push(1); a.push(2); var b: [ti<12>] = a; a.push(3); a.push(4); a.push(5); b.push(8); return a[4] + b[2] * 10 + b[0];", 86);
    }
    /// <summary>Verifies push argument reads receiver before mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PushArgumentReadsReceiverBeforeMutation()
    {
        CheckSemantics("var a: [ti<12>] = [2,3]; a.push(a[0] + a[1]); a.push(a[2] + a[0]); return a[2] * 10 + a[3];", 57);
    }
    /// <summary>Verifies push inside loop preserves control flow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PushInsideLoopPreservesControlFlow()
    {
        CheckSemantics("var a: [ti<12>] = []; var i: ti<12> = 0; while (i < 5) { a.push(i + 1); i = i + 1; } return a[0] + a[4] * 10;", 51);
    }
    /// <summary>Verifies push inside conditional preserves selected branch behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PushInsideConditionalPreservesSelectedBranch()
    {
        CheckSemantics("var a: [ti<12>] = [1]; var n: ti<12> = 2; if (n > 1) { a.push(7); } else { a.push(9); } a.push(4); return a[1] * 10 + a[2];", 74);
    }
    /// <summary>Verifies nested pop argument executes exactly once behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedPopArgumentExecutesExactlyOnce()
    {
        CheckProgram("func main() -> ti<12> { var a: [ti<12>] = [1,2,3]; a.push(a.pop); return a[0] * 100 + a[1] * 10 + a[2]; }", 123, verifyVm: true);
    }
    /// <summary>Verifies nested array push preserves evaluation order in interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedArrayPushPreservesEvaluationOrderInInterpreter()
    {
        CheckProgram("func main() -> ti<12> { var a: [ti<12>] = [1,2]; a.push(a.push(3)); return a[2] * 100 + a[3] * 10 + a[5]; }", 313, verifyVm: false);
    }
    /// <summary>Verifies function parameter and return copies remain independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FunctionParameterAndReturnCopiesRemainIndependent()
    {
        CheckProgram("func extend(input: [ti<12>]) -> [ti<12>] { var local: [ti<12>] = input; local.push(7); return local; } func main() -> ti<12> { var a: [ti<12>] = [1,2]; var b: [ti<12>] = extend(a); a.push(9); b.push(4); return a[2] * 100 + b[2] * 10 + b[3]; }", 974, verifyVm: false);
    }
    /// <summary>Verifies scalar function argument preserves growth semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarFunctionArgumentPreservesGrowthSemantics()
    {
        CheckProgram("func twice(x: ti<12>) -> ti<12> { return x + x; } func main() -> ti<12> { var a: [ti<12>] = [3]; a.push(twice(a[0])); return a[0] * 10 + a[1]; }", 36, verifyVm: true);
    }
    /// <summary>Verifies compiler growth rounds odd capacity and reuses spare slots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompilerGrowthRoundsOddCapacityAndReusesSpareSlots()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); a.push(4); return a[3]; }";
        foreach (var (policy, expected) in new[] { (ArrayGrowthPolicy.ThreeHalves, 5L), (ArrayGrowthPolicy.Double, 4L), (ArrayGrowthPolicy.Triple, 9L) })
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                expandedV5: true, expandedStaticReclamation: false).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(4L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            var handle = new ExpandedVmHandle(1, 1);
            Assert.AreEqual(4L, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 0)));
            Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Heap.Read(handle, 1)));
        }
    }
    /// <summary>Verifies compiler growth arithmetic clamps without allocating huge arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompilerGrowthArithmeticClampsWithoutAllocatingHugeArrays()
    {
        const string source = "func main() -> ti<27> { var a: [ti<27>] = []; a.push(1); return a[0]; }";
        long maximum = ExpandedVmMemoryProfile.LogicalWords - 3;
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            foreach (long capacity in new long[] { 0, 1, 5, 729, 200000000, maximum - 1, maximum })
            {
                // Substitute synthetic full-buffer metadata, then return the actual
                // compiler-generated reservation operand instead of allocating it.
                string text = Regex.Replace(compilation.TirText,
                    @"mem\.(?:len|capacity)\s+%[\w.]+", $"const {capacity}");
                Assert.AreNotEqual(compilation.TirText, text);
                var reserve = new Regex(@"mem\.reserve\s+%[\w.]+,\s*(%[\w.]+)\s*\r?\n\s*br\s+[^\r\n]+");
                Assert.HasCount(1, reserve.Matches(text));
                text = reserve.Replace(text, "ret $1");
                var program = TirParser.ParseAndValidate(text);
                long scaled = policy switch
                {
                    ArrayGrowthPolicy.ThreeHalves => (capacity * 3 + 1) / 2,
                    ArrayGrowthPolicy.Double => capacity * 2,
                    ArrayGrowthPolicy.Triple => capacity * 3,
                    _ => throw new ArgumentOutOfRangeException(nameof(policy))
                };
                long expected = Math.Min(maximum, Math.Max(1, scaled));
                Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(program).Number);
                foreach (bool reclaim in new[] { false, true })
                {
                    var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(program,
                        expandedV5: true, expandedStaticReclamation: reclaim).Image);
                    Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                    Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
                }
            }
        }
    }
    /// <summary>Verifies imported and transitive functions use selected growth policy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedAndTransitiveFunctionsUseSelectedGrowthPolicy()
    {
        const string source = "import Outer; func main() -> ti<12> { return Outer.value(); }";
        var modules = new Dictionary<string,string>
        {
            ["Outer"] = "import Inner; public func value() -> ti<12> { return Inner.value(); }",
            ["Inner"] = "public func value() -> ti<12> { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); a.push(4); return a[3]; }"
        };
        var ordinary = TriadCompiler.Compile(source, "Main.triad", name => modules[name]);
        StringAssert.Contains(ordinary.TirText, "mem.concat");
        Assert.IsFalse(ordinary.TirText.Contains("mem.reserve", StringComparison.Ordinal));
        Assert.AreEqual(new BigInteger(4), new TirInterpreter().Run(ordinary.Validated).Number);
        foreach (var (policy, capacity) in new[] { (ArrayGrowthPolicy.ThreeHalves, 5L), (ArrayGrowthPolicy.Double, 4L), (ArrayGrowthPolicy.Triple, 9L) })
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy, "Main.triad", name => modules[name]);
            StringAssert.Contains(compilation.TirText, "mem.reserve");
            StringAssert.Contains(compilation.TirText, "mem.push.inplace");
            Assert.AreEqual(new BigInteger(4), new TirInterpreter().Run(compilation.Validated).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                    expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual(4L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
                if (!reclaim)
                    Assert.AreEqual(capacity, TernaryVmInteger.ToInt64(vm.Heap.Read(new ExpandedVmHandle(1, 1), 1)));
            }
        }
    }
    /// <summary>Verifies imported array copies remain independent in interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedArrayCopiesRemainIndependentInInterpreter()
    {
        const string source = "import Lib; func main() -> ti<12> { var a: [ti<12>] = [1,2]; var b: [ti<12>] = Lib.extend(a); a.push(9); b.push(4); return a[2] * 100 + b[2] * 10 + b[3]; }";
        const string module = "public func extend(input: [ti<12>]) -> [ti<12>] { var local: [ti<12>] = input; local.push(7); return local; }";
        var ordinary = TriadCompiler.Compile(source, "Main.triad", _ => module);
        Assert.AreEqual(new BigInteger(974), new TirInterpreter().Run(ordinary.Validated).Number);
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy, "Main.triad", _ => module);
            Assert.AreEqual(new BigInteger(974), new TirInterpreter().Run(compilation.Validated).Number);
        }
    }
    /// <summary>Verifies file compilation supports experimental policy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FileCompilationSupportsExperimentalPolicy()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string entry = Path.Combine(directory, "Main.triad");
            File.WriteAllText(entry, "import Lib; func main() -> ti<12> { return Lib.value(); }");
            File.WriteAllText(Path.Combine(directory, "Lib.triad"), "public func value() -> ti<12> { var a: [ti<12>] = [1]; a.push(2); return a[1]; }");
            StringAssert.Contains(TriadCompiler.CompileFile(entry).TirText, "mem.concat");
            foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
            {
                var compilation = TriadCompiler.CompileFileWithGrowingPush(entry, policy);
                StringAssert.Contains(compilation.TirText, "mem.reserve");
                Assert.AreEqual(new BigInteger(2), new TirInterpreter().Run(compilation.Validated).Number);
            }
        }
        finally { Directory.Delete(directory, true); }
    }
    /// <summary>Verifies invalid policy is rejected before resolving modules behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidPolicyIsRejectedBeforeResolvingModules()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TriadCompiler.CompileWithGrowingPush(
            "import Lib; func main() -> ti<12> { return 0; }", (ArrayGrowthPolicy)99, "Main.triad",
            _ => throw new InvalidOperationException("Resolver must not run.")));
    }
    /// <summary>Verifies growing push across every supported integer width behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowingPushAcrossEverySupportedIntegerWidth()
    {
        for (int width = 1; width <= 27; width++)
        {
            string source = $"func main() -> ti<{width}> {{ var a: [ti<{width}>] = []; a.push(-1); a.push(0); a.push(1); a.push(-1); return a[3]; }}";
            CheckProgram(source, -1, verifyVm: true);
        }
    }
    /// <summary>Verifies growing push reclaims loop local arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowingPushReclaimsLoopLocalArrays()
    {
        const string source = "func main() -> ti<12> { var i: ti<12> = 0; var sum: ti<12> = 0; while (i < 8) { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); sum = sum + a[2]; i = i + 1; } return sum; }";
        CheckProgram(source, 24, verifyVm: true);
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                expandedV5: true, expandedStaticReclamation: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(0, vm.Heap.LiveCount);
        }
    }
    /// <summary>Verifies pop original preserves independent copy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopOriginalPreservesIndependentCopy()
    {
        CheckSemantics("var a: [ti<12>] = [1,2,3]; var b: [ti<12>] = a; let x: ti<12> = a.pop; return x * 100 + a[1] * 10 + b[2];", 323);
    }
    /// <summary>Verifies pop copy preserves original behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopCopyPreservesOriginal()
    {
        CheckSemantics("var a: [ti<12>] = [1,2,3]; var b: [ti<12>] = a; let x: ti<12> = b.pop; return x * 100 + b[1] * 10 + a[2];", 323);
    }
    /// <summary>Verifies multiple pops preserve evaluation order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MultiplePopsPreserveEvaluationOrder()
    {
        CheckSemantics("var a: [ti<12>] = [1,2,3]; let x: ti<12> = a.pop * 10 + a.pop; return x * 10 + a[0];", 321);
    }
    /// <summary>Verifies pop as scalar function argument executes once behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopAsScalarFunctionArgumentExecutesOnce()
    {
        CheckProgram("func twice(x: ti<12>) -> ti<12> { return x + x; } func main() -> ti<12> { var a: [ti<12>] = [1,2,3]; let x: ti<12> = twice(a.pop); return x * 100 + a.pop * 10 + a[0]; }", 621, verifyVm: true);
    }
    /// <summary>Verifies pop inside conditional mutates only selected array behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopInsideConditionalMutatesOnlySelectedArray()
    {
        CheckSemantics("var a: [ti<12>] = [1,2,3]; var b: [ti<12>] = [4,5,6]; var n: ti<12> = 2; var x: ti<12> = 0; if (n > 1) { x = a.pop; } else { x = b.pop; } return x * 100 + a[1] * 10 + b[2];", 326);
    }
    /// <summary>Verifies imported scalar pop preserves local copy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedScalarPopPreservesLocalCopy()
    {
        const string source = "import Lib; func main() -> ti<12> { return Lib.value(); }";
        const string module = "public func value() -> ti<12> { var a: [ti<12>] = [1,2,3]; var b: [ti<12>] = a; let x: ti<12> = a.pop; return x * 100 + a[1] * 10 + b[2]; }";
        var ordinary = TriadCompiler.Compile(source, "Main.triad", _ => module);
        Assert.AreEqual(new BigInteger(323), new TirInterpreter().Run(ordinary.Validated).Number);
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy, "Main.triad", _ => module);
            StringAssert.Contains(compilation.TirText, "mem.pop");
            Assert.AreEqual(new BigInteger(323), new TirInterpreter().Run(compilation.Validated).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                    expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual(323L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            }
        }
    }
    /// <summary>Verifies repeated stack mutation retains capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedStackMutationRetainsCapacity()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); a.push(4); var i: ti<12> = 0; var sum: ti<12> = 0; while (i < 32) { sum = sum + a.pop; a.push(4); i = i + 1; } return sum + a[3]; }";
        CheckProgram(source, 132, verifyVm: true);
        foreach (var (policy, capacity) in new[] { (ArrayGrowthPolicy.ThreeHalves, 5L), (ArrayGrowthPolicy.Double, 4L), (ArrayGrowthPolicy.Triple, 9L) })
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            Assert.HasCount(1, Regex.Matches(compilation.TirText, @"\bmem\.alloc\s"));
            Assert.HasCount(1, Regex.Matches(compilation.TirText, @"\bmem\.copy\s"));
            var p = compilation.Validated;
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: false).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            var h = new ExpandedVmHandle(1, 1);
            // The literal and its value-copy both survive with reclamation disabled.
            var literal = new ExpandedVmHandle(0, 1);
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(literal, 0)));
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(literal, 1)));
            Assert.AreEqual(12L, TernaryVmInteger.ToInt64(vm.Heap.Read(literal, 2)));
            Assert.AreEqual(capacity + 6L, (long)vm.Heap.LiveWords);
            Assert.AreEqual(4L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
            Assert.AreEqual(capacity, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(i + 1L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, i + 3)));
        }
    }
    /// <summary>Verifies drain and refill retains original handle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DrainAndRefillRetainsOriginalHandle()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); a.push(4); let x: ti<12> = a.pop + a.pop + a.pop + a.pop; a.push(9); a.push(8); a.push(7); a.push(6); return x * 10 + a[3]; }";
        CheckProgram(source, 106, verifyVm: true);
        foreach (var (policy, capacity) in new[] { (ArrayGrowthPolicy.ThreeHalves, 5L), (ArrayGrowthPolicy.Double, 4L), (ArrayGrowthPolicy.Triple, 9L) })
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            Assert.HasCount(1, Regex.Matches(compilation.TirText, @"\bmem\.alloc\s"));
            Assert.HasCount(1, Regex.Matches(compilation.TirText, @"\bmem\.copy\s"));
            var p = compilation.Validated;
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: false).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            var h = new ExpandedVmHandle(1, 1);
            // The literal and its value-copy both survive with reclamation disabled.
            var literal = new ExpandedVmHandle(0, 1);
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(literal, 0)));
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(literal, 1)));
            Assert.AreEqual(12L, TernaryVmInteger.ToInt64(vm.Heap.Read(literal, 2)));
            Assert.AreEqual(capacity + 6L, (long)vm.Heap.LiveWords);
            Assert.AreEqual(4L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
            Assert.AreEqual(capacity, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(9L - i, TernaryVmInteger.ToInt64(vm.Heap.Read(h, i + 3)));
        }
    }
    /// <summary>Verifies loop local stacks are reclaimed after final pop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopLocalStacksAreReclaimedAfterFinalPop()
    {
        const string source = "func main() -> ti<12> { var i: ti<12> = 0; var sum: ti<12> = 0; while (i < 8) { var a: [ti<12>] = []; a.push(1); a.push(2); a.push(3); sum = sum + a.pop; i = i + 1; } return sum; }";
        CheckProgram(source, 24, verifyVm: true);
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var p = TriadCompiler.CompileWithGrowingPush(source, policy).Validated;
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(0, vm.Heap.LiveCount);
            Assert.AreEqual(0, vm.Heap.LiveWords);
        }
    }
    /// <summary>Verifies page aligned stack oscillates across payload boundary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PageAlignedStackOscillatesAcrossPayloadBoundary()
    {
        // The first heap allocation starts at the page-aligned heap base.
        string body = "%n: ti<27> = const 726 %c: ti<27> = const 729 " +
            "%a: buf<ti<27>> = mem.alloc.capacity %n,%c %v: ti<27> = const 42 ";
        for (int i = 0; i < 8; i++)
            body += $"mem.push.inplace %a,%v %r{i}: ti<27> = mem.pop %a ";
        var p = TirParser.ParseAndValidate($"func @f() -> ti<27> {{ entry: {body} ret %r7 }}");
        Assert.AreEqual(new BigInteger(42), new TirInterpreter().Run(p).Number);
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p,
                expandedV5: true, expandedStaticReclamation: reclaim).Image);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(42L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(reclaim ? 0 : 1, vm.Heap.LiveCount);
            Assert.AreEqual(reclaim ? 0 : 2, vm.Heap.ResidentPages);
            if (!reclaim)
            {
                var h = new ExpandedVmHandle(0, 1);
                Assert.AreEqual(726L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
                Assert.AreEqual(729L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 1)));
                Assert.AreEqual(732, vm.Heap.LiveWords);
            }
        }
    }
    /// <summary>Verifies multi page stack matches independent reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MultiPageStackMatchesIndependentReference()
    {
        const string source = "func main() -> ti<27> { var a: [ti<27>] = []; " +
            "var i: ti<27> = 0; var sum: ti<27> = 0; " +
            "while (i < 1500) { a.push(i + 1); i = i + 1; } " +
            "while (i > 700) { sum = sum + a.pop; i = i - 1; } " +
            "while (i < 760) { a.push(2 * i); sum = sum + a.pop; a.push(i + 1); i = i + 1; } " +
            "return sum + a[0] + a[759]; }";
        var reference = new Stack<long>();
        for (int i = 0; i < 1500; i++) reference.Push(i + 1);
        long expected = 0;
        while (reference.Count > 700) expected += reference.Pop();
        for (int i = 700; i < 760; i++)
        {
            reference.Push(2 * i);
            expected += reference.Pop();
            reference.Push(i + 1);
        }
        expected += reference.Last() + reference.Peek();
        // The legacy copy-based interpreter needs a larger cumulative cell budget.
        var ordinary = TriadCompiler.Compile(source);
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(ordinary.Validated,
            maxInstructions: 2000000, maxCells: 10000000, maxAllocations: 20000).Number);
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var p = TriadCompiler.CompileWithGrowingPush(source, policy).Validated;
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(p,
                maxInstructions: 2000000).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p,
                    expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(2000000));
                Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
                if (!reclaim)
                {
                    var h = new ExpandedVmHandle(1, 1);
                    Assert.AreEqual(2, vm.Heap.LiveCount);
                    Assert.AreEqual(760L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, 0)));
                    for (int i = 0; i < 760; i++)
                        Assert.AreEqual(i + 1L, TernaryVmInteger.ToInt64(vm.Heap.Read(h, i + 3)));
                }
            }
        }
    }
    /// <summary>Verifies check semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckSemantics(string body, long expected)
    {
        CheckProgram($"func main() -> ti<12> {{ {body} }}", expected, verifyVm: true);
    }
    /// <summary>Verifies check program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="verifyVm">The verify vm the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckProgram(string source, long expected, bool verifyVm)
    {
        var ordinary = TriadCompiler.Compile(source);
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(ordinary.Validated).Number);
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(compilation.Validated).Number);
            if (!verifyVm) continue;
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                    expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            }
        }
    }
}
