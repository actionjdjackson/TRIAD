using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm ownership slot behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmOwnershipSlotTests
{
    /// <summary>Verifies run source behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmMachine RunSource(string source, long budget = 100_000)
    {
        var program = TriadCompiler.Compile(source).Validated;
        using var expected = new StringWriter(); using var actual = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var artifact = TernaryVmBackend.Compile(program, budget, ownershipSlots: true);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        var vm = new TernaryVmMachine(image, output: actual);
        TernaryVmRunResult result;
        int slices = 0;
        do { result = vm.Run(101); }
        while (result.StopReason == TernaryVmStopReason.VmInstructionLimit && ++slices < 10000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.AreEqual(4096, result.Snapshot.StackPointer);
        var d = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(d.PinnedWords, d.LiveWords);
        return vm;
    }
    /// <summary>Verifies repeated definitions reclaim overwritten slots across suspensions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedDefinitionsReclaimOverwrittenSlotsAcrossSuspensions()
    {
        var vm = RunSource("""
            func main() -> ti<12> {
                var i: ti<12> = 0;
                while i < 2000 {
                    let text: string = "Iteration {i}";
                    print(text.slice(0, 9));
                    i = i + 1;
                }
                return i;
            }
            """);
        var d = vm.ManagedHeapDiagnostics!.Value;
        Assert.IsGreaterThan(2000L, d.Reclamations);
        Assert.IsLessThan(256, d.PeakLiveWords);
    }
    /// <summary>Verifies buffer copy and string aliases preserve value semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BufferCopyAndStringAliasesPreserveValueSemantics()
    {
        var vm = RunSource("""
            func main() -> ti<12> {
                let s: string = "ab" + "😀";
                let alias: string = s;
                print(alias); print(s);
                var a: [ti<12>] = [1, 2, 3];
                var b: [ti<12>] = a;
                b[0] = 9;
                print(a); print(b);
                return 0;
            }
            """);
        Assert.IsGreaterThan(0L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
    }
    /// <summary>Verifies parallel edges swap and duplicate managed references behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ParallelEdgesSwapAndDuplicateManagedReferences()
    {
        var s = TirType.String; var i = TirType.Ti(12);
        // Executes a local helper step used by the surrounding test scenario.
                TextConstOp Text(string name, string value) => new(name, TirValue.FromText(s, value));
        // Executes a local helper step used by the surrounding test scenario.
                ConstOp Int(string name, int value) => new(name, TirValue.Create(i, value));
        // Two iterations: swap x/y on the first edge, then duplicate y on exit.
        var program = TirValidator.Validate(new TirProgram("entry", TirType.Void, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [Text("a", "A"), Text("b", "B"), new TextConcatOp("aa", "a", "a"),
                new TextConcatOp("bb", "b", "b"), Int("zero", 0), Int("one", 1), Int("two", 2)],
                new Branch(new("loop", "aa", "bb", "zero"))),
            ["loop"] = new([new("x", s), new("y", s), new("n", i)], [new PrintOp("x"), new PrintOp("y"),
                new AddOp("next", i, "n", "one"), new Cmp3Op("sign", "next", "two")],
                new Switch3("sign", new("loop", "y", "x", "next"), new("exit", "y", "y"), new("exit", "x", "x"))),
            ["exit"] = new([new("u", s), new("v", s)], [new TextFormatOp("alias", "u"),
                new PrintOp("alias"), new PrintOp("v")], new ReturnVoid())
        }));
        using var expected = new StringWriter(); using var actual = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var vm = new TernaryVmMachine(TernaryVmBackend.Compile(program, ownershipSlots: true).Image, output: actual);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000).StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        var d = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(2L, d.Reclamations);
        Assert.AreEqual(d.PinnedWords, d.LiveWords);
    }
    /// <summary>Verifies slot replacement rejects stale generation before releasing old owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SlotReplacementRejectsStaleGenerationBeforeReleasingOldOwner()
    {
        // Pair at SP+0 owns allocation A. B is freed then its address reused.
        // Replacing A with B's stale generation must leave A and replacement B live.
        var assembly = """
            ADJSP -16
            LI r0, 4080
            LI r5, 2194
            SYS 13
            LI r0, 4
            LI r5, 2188
            SYS 13
            LI r4, 0
            LI r1, 0
            LI r5, 2195
            SYS 13
            LI r0, 4
            LI r5, 2188
            SYS 13
            MOV r6, r2
            LI r5, 2190
            SYS 13
            LI r0, 4
            LI r5, 2188
            SYS 13
            MOV r2, r6
            LI r4, 0
            LI r1, 0
            LI r5, 2195
            SYS 13
            HALT
            """;
        var vm = new TernaryVmMachine(new TernaryVmAssembler().Assemble(assembly));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, vm.Run(1000).Snapshot.Trap);
        var d = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(8, d.LiveWords);
        Assert.AreEqual(1L, d.Reclamations);
    }
    /// <summary>Verifies legacy and explicit managed modes keep existing code generation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LegacyAndExplicitManagedModesKeepExistingCodeGeneration()
    {
        var program = TriadCompiler.Compile("func main() -> ti<12> { print(\"a\" + \"b\"); return 0; }").Validated;
        var legacy = TernaryVmBackend.Compile(program);
        var managed = TernaryVmBackend.Compile(program, managedMemory: true);
        var owned = TernaryVmBackend.Compile(program, ownershipSlots: true);
        Assert.IsFalse(legacy.Assembly.Contains("2195", StringComparison.Ordinal));
        Assert.IsFalse(managed.Assembly.Contains("2195", StringComparison.Ordinal));
        StringAssert.Contains(owned.Assembly, "LI r5, 2195");
        Assert.IsGreaterThan(managed.StackWords, owned.StackWords);
    }
}
