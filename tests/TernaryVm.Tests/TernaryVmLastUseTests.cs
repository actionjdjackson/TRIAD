using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm last use behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmLastUseTests
{
    private static readonly TirType S = TirType.String;
    private static readonly TirType I = TirType.Ti(12);
    /// <summary>Verifies text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TextConstOp Text(string name, string value) => new(name, TirValue.FromText(S, value));
    /// <summary>Verifies int behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ConstOp Int(string name, int value) => new(name, TirValue.Create(I, value));
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="blocks">The blocks the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Program(params (string Label, TirBlock Block)[] blocks) =>
        TirValidator.Validate(new TirProgram("entry", TirType.Void, blocks.ToDictionary(b => b.Label, b => b.Block)));
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Number(Triad.TernaryAlu.TritNumber word)
    {
        long value = 0;
        for (int i = word.Width - 1; i >= 0; i--) value = checked(value * 3 + word.GetDigit(i));
        return value;
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="early">The early the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="optimized">The optimized the scenario value supplied by this test or contract helper.</param>
    /// <param name="moving">The moving the scenario value supplied by this test or contract helper.</param>
    /// <param name="edges">The edges the scenario value supplied by this test or contract helper.</param>
    /// <param name="reuse">The reuse the scenario value supplied by this test or contract helper.</param>
    /// <param name="reuseReferences">The reuse references the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmMachine Run(ValidatedProgram program, bool early, string expected, long budget = 100_000, bool optimized = false, bool moving = false, bool edges = false, bool reuse = false, bool reuseReferences = false)
    {
        using var actual = new StringWriter();
        var artifact = TernaryVmBackend.Compile(program, budget, ownershipSlots: true, lastUseReclamation: early, optimizeOwnership: optimized, moveOwnership: moving, optimizeEdges: edges, reuseScalarSlots: reuse, reuseReferenceSlots: reuseReferences);
        var vm = new TernaryVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)), output: actual);
        TernaryVmRunResult result;
        int slices = 0;
        do { result = vm.Run(113); }
        while (result.StopReason == TernaryVmStopReason.VmInstructionLimit && ++slices < 10000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(expected, actual.ToString());
        Assert.AreEqual(4096, result.Snapshot.StackPointer);
        var d = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(d.PinnedWords, d.LiveWords);
        return vm;
    }
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (TernaryVmMachine Baseline, TernaryVmMachine Early) Compare(ValidatedProgram program)
    {
        using var expected = new StringWriter();
        var expectedResult = new TirInterpreter().Run(program, output: expected);
        var baseline = Run(program, false, expected.ToString());
        var early = Run(program, true, expected.ToString());
        var optimized = Run(program, false, expected.ToString(), optimized: true);
        var moved = Run(program, false, expected.ToString(), moving: true);
        var edgeOptimized = Run(program, false, expected.ToString(), edges: true);
        var reused = Run(program, false, expected.ToString(), reuse: true);
        var compact = Run(program, false, expected.ToString(), reuseReferences: true);
        if (expectedResult.Type != TirType.Void)
        {
            Assert.AreEqual((long)expectedResult.Number, Number(baseline.Snapshot().Registers[0]));
            Assert.AreEqual((long)expectedResult.Number, Number(early.Snapshot().Registers[0]));
            Assert.AreEqual((long)expectedResult.Number, Number(optimized.Snapshot().Registers[0]));
            Assert.AreEqual((long)expectedResult.Number, Number(moved.Snapshot().Registers[0]));
            Assert.AreEqual((long)expectedResult.Number, Number(edgeOptimized.Snapshot().Registers[0]));
            Assert.AreEqual((long)expectedResult.Number, Number(reused.Snapshot().Registers[0]));
            Assert.AreEqual((long)expectedResult.Number, Number(compact.Snapshot().Registers[0]));
        }
        var b = baseline.ManagedHeapDiagnostics!.Value;
        var e = early.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(b.Allocations, e.Allocations);
        Assert.AreEqual(b.Reclamations, e.Reclamations);
        Assert.AreEqual(b.PinnedWords, e.PinnedWords);
        var o = optimized.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(e.Allocations, o.Allocations);
        Assert.AreEqual(e.Reclamations, o.Reclamations);
        Assert.AreEqual(e.PinnedWords, o.PinnedWords);
        Assert.AreEqual(e.PeakLiveWords, o.PeakLiveWords);
        Assert.IsLessThanOrEqualTo(early.Snapshot().MachineSteps, optimized.Snapshot().MachineSteps);
        var m = moved.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(o.Allocations, m.Allocations);
        Assert.AreEqual(o.Reclamations, m.Reclamations);
        Assert.AreEqual(o.PeakLiveWords, m.PeakLiveWords);
        Assert.IsLessThanOrEqualTo(optimized.Snapshot().MachineSteps, moved.Snapshot().MachineSteps);
        var p = edgeOptimized.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(m.Allocations, p.Allocations);
        Assert.AreEqual(m.Reclamations, p.Reclamations);
        Assert.AreEqual(m.PinnedWords, p.PinnedWords);
        Assert.AreEqual(m.PeakLiveWords, p.PeakLiveWords);
        Assert.IsLessThanOrEqualTo(moved.Snapshot().MachineSteps, edgeOptimized.Snapshot().MachineSteps);
        var q = reused.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(p.Allocations, q.Allocations);
        Assert.AreEqual(p.Reclamations, q.Reclamations);
        Assert.AreEqual(p.PinnedWords, q.PinnedWords);
        Assert.AreEqual(p.PeakLiveWords, q.PeakLiveWords);
        Assert.AreEqual(edgeOptimized.Snapshot().MachineSteps, reused.Snapshot().MachineSteps);
        Assert.IsLessThanOrEqualTo(TernaryVmBackend.Compile(program, optimizeEdges: true).StackWords,
            TernaryVmBackend.Compile(program, reuseScalarSlots: true).StackWords);
        var c = compact.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(q.Allocations, c.Allocations);
        Assert.AreEqual(q.Reclamations, c.Reclamations);
        Assert.AreEqual(q.PinnedWords, c.PinnedWords);
        Assert.AreEqual(q.PeakLiveWords, c.PeakLiveWords);
        Assert.IsLessThanOrEqualTo(reused.Snapshot().MachineSteps, compact.Snapshot().MachineSteps);
        Assert.IsLessThanOrEqualTo(TernaryVmBackend.Compile(program, reuseScalarSlots: true).StackWords,
            TernaryVmBackend.Compile(program, reuseReferenceSlots: true).StackWords);
        return (baseline, early);
    }
    /// <summary>Verifies sequential reference temporaries reuse one pair behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SequentialReferenceTemporariesReuseOnePair()
    {
        var ops = new List<TirInstruction> { Text("literal", "abc") };
        for (int i = 0; i < 12; i++)
        {
            ops.Add(new TextConcatOp($"v{i}", "literal", "literal"));
            ops.Add(new PrintOp($"v{i}"));
        }
        var program = Program(("entry", new([], ops, new ReturnVoid())));
        _ = Compare(program);
        var baseline = TernaryVmBackend.Compile(program, reuseScalarSlots: true);
        var compact = TernaryVmBackend.Compile(program, reuseReferenceSlots: true);
        Assert.AreEqual(27, baseline.StackWords);
        Assert.AreEqual(5, compact.StackWords);
        Assert.AreEqual(compact.Assembly, TernaryVmBackend.Compile(program, reuseReferenceSlots: true).Assembly);
        Assert.IsLessThan(baseline.Image.Words.Count, compact.Image.Words.Count);
    }
    /// <summary>Verifies local pairs reuse across blocks without clobbering live through owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LocalPairsReuseAcrossBlocksWithoutClobberingLiveThroughOwners()
    {
        var program = Program(
            ("entry", new([], [Text("literal", "A"), new TextConcatOp("keep", "literal", "literal"),
                new TextConcatOp("a", "literal", "literal"), new PrintOp("a")], new Branch(new("next")))),
            ("next", new([], [new TextConcatOp("b", "literal", "literal"),
                new TextFormatOp("alias", "b"), new PrintOp("alias"),
                new TextConcatOp("dead", "literal", "literal"), new PrintOp("keep")], new ReturnVoid())));
        _ = Compare(program);
        var baseline = TernaryVmBackend.Compile(program, reuseScalarSlots: true);
        var compact = TernaryVmBackend.Compile(program, reuseReferenceSlots: true);
        // keep and literal each have dedicated pairs; b and alias interfere
        // at the forwarding instruction, so the shared local region needs two pairs.
        Assert.AreEqual(13, baseline.StackWords);
        Assert.AreEqual(9, compact.StackWords);
    }
    /// <summary>Verifies independent temporaries and dead definitions reduce peak heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentTemporariesAndDeadDefinitionsReducePeakHeap()
    {
        var program = Program(("entry", new([], [Text("literal", "abcdefghijklmno"),
            new TextConcatOp("a", "literal", "literal"), new PrintOp("a"),
            new TextConcatOp("b", "literal", "literal"), new TextFormatOp("alias", "b"), new PrintOp("alias"),
            new TextConcatOp("dead", "literal", "literal"),
            new TextConcatOp("c", "literal", "literal"), new PrintOp("c")], new ReturnVoid())));
        var (baseline, early) = Compare(program);
        var b = baseline.ManagedHeapDiagnostics!.Value;
        var e = early.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(4L, e.Reclamations);
        Assert.IsLessThan(b.PeakLiveWords, e.PeakLiveWords);
    }
    /// <summary>Verifies loop swaps duplicate aliases and keeps dominating reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopSwapsDuplicateAliasesAndKeepsDominatingReference()
    {
        var program = Program(
            ("entry", new([], [Text("a", "A"), Text("b", "B"), new TextConcatOp("aa", "a", "a"),
                new TextConcatOp("bb", "b", "b"), new TextConcatOp("suffix", "a", "b"),
                Int("zero", 0), Int("one", 1), Int("two", 2)], new Branch(new("loop", "aa", "bb", "zero")))),
            ("loop", new([new("x", S), new("y", S), new("n", I)], [new PrintOp("x"), new PrintOp("y"),
                new PrintOp("suffix"), new AddOp("next", I, "n", "one"), new Cmp3Op("sign", "next", "two")],
                new Switch3("sign", new("loop", "y", "x", "next"), new("exit", "y", "y"), new("exit", "x", "x")))),
            ("exit", new([new("u", S), new("unused", S)], [new TextFormatOp("alias", "u"), new PrintOp("alias")], new ReturnVoid())));
        var (_, early) = Compare(program);
        Assert.AreEqual(3L, early.ManagedHeapDiagnostics!.Value.Reclamations);
    }
    /// <summary>Verifies branch specific release preserves selected and direct live through behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="sign">The sign the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(-1)]
    [DataRow(0)]
    [DataRow(1)]
    public void BranchSpecificReleasePreservesSelectedAndDirectLiveThrough(int sign)
    {
        var program = Program(
            ("entry", new([], [Text("a", "A"), Text("b", "B"), new TextConcatOp("aa", "a", "a"),
                new TextConcatOp("bb", "b", "b"), new ConstOp("cond", TirValue.Create(TirType.Trit, sign))],
                new Switch3("cond", new("join", "aa", "aa"), new("join", "bb", "aa"), new("exit")))),
            ("join", new([new("x", S), new("unused", S)], [new PrintOp("x"), new PrintOp("bb")], new ReturnVoid())),
            ("exit", new([], [], new ReturnVoid())));
        var (_, early) = Compare(program);
        Assert.AreEqual(2L, early.ManagedHeapDiagnostics!.Value.Reclamations);
    }
    /// <summary>Verifies pinned literal cache survives loop and buffer copies remain independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PinnedLiteralCacheSurvivesLoopAndBufferCopiesRemainIndependent()
    {
        var program = TriadCompiler.Compile("""
            func main() -> ti<12> {
                var i: ti<12> = 0;
                while i < 200 {
                    let text: string = "Iteration {i}";
                    print(text.slice(0, 9));
                    var a: [ti<12>] = [1, 2, 3];
                    var b: [ti<12>] = a;
                    b[0] = 9;
                    print(a); print(b);
                    i = i + 1;
                }
                return i;
            }
            """).Validated;
        var (baseline, early) = Compare(program);
        Assert.IsLessThan(baseline.ManagedHeapDiagnostics!.Value.PeakLiveWords,
            early.ManagedHeapDiagnostics!.Value.PeakLiveWords);
    }
    /// <summary>Verifies known empty fresh homes and exit cleanup reduce code and steps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void KnownEmptyFreshHomesAndExitCleanupReduceCodeAndSteps()
    {
        var program = TriadCompiler.Compile("""
            func main() -> ti<12> {
                var i: ti<12> = 0;
                while i < 200 {
                    let text: string = "Iteration {i}";
                    print(text.slice(0, 9));
                    i = i + 1;
                }
                return i;
            }
            """).Validated;
        using var expected = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var early = Run(program, true, expected.ToString());
        var optimized = Run(program, false, expected.ToString(), optimized: true);
        var a = TernaryVmBackend.Compile(program, lastUseReclamation: true);
        var b = TernaryVmBackend.Compile(program, optimizeOwnership: true);
        Assert.IsLessThan(a.Image.Words.Count, b.Image.Words.Count);
        Assert.AreEqual(a.StackWords, b.StackWords);
        Assert.IsLessThan(early.Snapshot().MachineSteps, optimized.Snapshot().MachineSteps);
        Assert.AreEqual(early.ManagedHeapDiagnostics!.Value.PeakLiveWords, optimized.ManagedHeapDiagnostics!.Value.PeakLiveWords);
        Assert.AreEqual(600L, optimized.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.AreEqual(200L, Number(optimized.Snapshot().Registers[0]));
    }
    /// <summary>Verifies dead forwarded owners move but live aliases and literal caches remain behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeadForwardedOwnersMoveButLiveAliasesAndLiteralCachesRemain()
    {
        var program = Program(("entry", new([], [Text("literal", "abc"),
            new TextFormatOp("fromLiteral", "literal"), new PrintOp("fromLiteral"),
            new TextConcatOp("a", "literal", "literal"),
            new TextFormatOp("b", "a"), new PrintOp("a"),
            new TextFormatOp("c", "b"), new PrintOp("c"),
            new TextFormatOp("dead", "literal"), new PrintOp("literal")], new ReturnVoid())));
        using var expected = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var baseline = Run(program, false, expected.ToString(), optimized: true);
        var moved = Run(program, false, expected.ToString(), moving: true);
        Assert.AreEqual(1L, moved.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.AreEqual(baseline.ManagedHeapDiagnostics!.Value.PeakLiveWords, moved.ManagedHeapDiagnostics!.Value.PeakLiveWords);
        Assert.IsLessThan(baseline.Snapshot().MachineSteps, moved.Snapshot().MachineSteps);
        Assert.IsLessThan(TernaryVmBackend.Compile(program, optimizeOwnership: true).Image.Words.Count,
            TernaryVmBackend.Compile(program, moveOwnership: true).Image.Words.Count);
    }
    /// <summary>Verifies pure reference permutation and identity reduce edge work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PureReferencePermutationAndIdentityReduceEdgeWork()
    {
        var program = Program(
            ("entry", new([], [Text("a", "A"), Text("b", "B"), Text("c", "C"),
                new TextConcatOp("aa", "a", "a"), new TextConcatOp("bb", "b", "b"),
                new TextConcatOp("cc", "c", "c"), Int("zero", 0), Int("one", 1), Int("limit", 200)],
                new Branch(new("loop", "aa", "bb", "cc", "zero")))),
            ("loop", new([new("x", S), new("y", S), new("z", S), new("n", I)],
                [new PrintOp("x"), new PrintOp("y"), new PrintOp("z"),
                 new AddOp("next", I, "n", "one"), new Cmp3Op("sign", "next", "limit")],
                new Switch3("sign", new("loop", "y", "x", "z", "next"), new("exit"), new("exit")))),
            ("exit", new([], [], new ReturnVoid())));
        _ = Compare(program);
        using var expected = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var baseline = Run(program, false, expected.ToString(), moving: true);
        var optimized = Run(program, false, expected.ToString(), edges: true);
        Assert.AreEqual(3L, optimized.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.IsLessThan(baseline.Snapshot().MachineSteps, optimized.Snapshot().MachineSteps);
        var a = TernaryVmBackend.Compile(program, moveOwnership: true);
        var b = TernaryVmBackend.Compile(program, optimizeEdges: true);
        Assert.IsLessThan(a.Image.Words.Count, b.Image.Words.Count);
        Assert.AreEqual(a.StackWords, b.StackWords);
    }
    /// <summary>Verifies identity on mixed duplicate edge preserves additional owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityOnMixedDuplicateEdgePreservesAdditionalOwner()
    {
        var program = Program(
            ("entry", new([], [Text("a", "A"), Text("b", "B"), new TextConcatOp("aa", "a", "a"),
                new TextConcatOp("bb", "b", "b"), Int("zero", 0), Int("one", 1), Int("limit", 4)],
                new Branch(new("loop", "aa", "bb", "zero")))),
            ("loop", new([new("x", S), new("y", S), new("n", I)], [new PrintOp("x"), new PrintOp("y"),
                new AddOp("next", I, "n", "one"), new Cmp3Op("sign", "next", "limit")],
                new Switch3("sign", new("loop", "x", "x", "next"), new("exit"), new("exit")))),
            ("exit", new([], [], new ReturnVoid())));
        _ = Compare(program);
        using var expected = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var baseline = Run(program, false, expected.ToString(), moving: true);
        var optimized = Run(program, false, expected.ToString(), edges: true);
        Assert.AreEqual(2L, optimized.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.IsLessThan(baseline.Snapshot().MachineSteps, optimized.Snapshot().MachineSteps);
    }
    /// <summary>Verifies three cycle buffer permutation preserves aliased storage behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ThreeCycleBufferPermutationPreservesAliasedStorage()
    {
        var buffer = TirType.Buffer(I);
        var program = Program(
            ("entry", new([], [Int("zero", 0), Int("one", 1), Int("limit", 6),
                new AllocOp("a", buffer, "one"), new AllocOp("b", buffer, "one"),
                new StoreOp("b", "zero", "limit")],
                new Branch(new("loop", "a", "a", "b", "zero")))),
            ("loop", new([new("x", buffer), new("y", buffer), new("z", buffer), new("n", I)],
                [new StoreOp("x", "zero", "n"), new PrintOp("x"), new PrintOp("y"), new PrintOp("z"),
                 new AddOp("next", I, "n", "one"), new Cmp3Op("sign", "next", "limit")],
                new Switch3("sign", new("loop", "y", "z", "x", "next"), new("exit"), new("exit")))),
            ("exit", new([], [], new ReturnVoid())));
        _ = Compare(program);
        using var expected = new StringWriter();
        _ = new TirInterpreter().Run(program, output: expected);
        var baseline = Run(program, false, expected.ToString(), moving: true);
        var optimized = Run(program, false, expected.ToString(), edges: true);
        Assert.AreEqual(2L, optimized.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.IsLessThan(baseline.Snapshot().MachineSteps, optimized.Snapshot().MachineSteps);
    }
    /// <summary>Verifies cli budget alias rejects duplicates and preserves existing output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CliBudgetAliasRejectsDuplicatesAndPreservesExistingOutput()
    {
        string dir = Path.Combine(Path.GetTempPath(), "triad-last-use-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string source = Path.Combine(dir, "main.triad"), image = Path.Combine(dir, "main.tvm");
            File.WriteAllText(source, "func main() -> ti<12> { print(\"a\" + \"b\"); return 0; }");
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--tir-budget", "1", "--last-use-reclamation"]));
            using var output = new StringWriter();
            var result = new TernaryVmMachine(TernaryVmImageCodec.Parse(File.ReadAllText(image)), output: output).Run(10000);
            Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, result.Snapshot.Trap);
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--tir-max-steps", "1000", "--last-use-reclamation"]));
            string original = File.ReadAllText(image);
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--tir-budget", "1000", "--last-use-reclamation"]));
            Assert.AreEqual(original, File.ReadAllText(image));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--tir-budget", "1000", "--optimize-ownership"]));
            string optimizedImage = File.ReadAllText(image);
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--optimize-ownership", "--optimize-ownership"]));
            Assert.AreEqual(optimizedImage, File.ReadAllText(image));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--move-ownership"]));
            string movedImage = File.ReadAllText(image);
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--move-ownership", "--move-ownership"]));
            Assert.AreEqual(movedImage, File.ReadAllText(image));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--optimize-edges"]));
            string edgeImage = File.ReadAllText(image);
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--optimize-edges", "--optimize-edges"]));
            Assert.AreEqual(edgeImage, File.ReadAllText(image));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--reuse-scalar-slots"]));
            string reusedImage = File.ReadAllText(image);
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--reuse-scalar-slots", "--reuse-scalar-slots"]));
            Assert.AreEqual(reusedImage, File.ReadAllText(image));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--reuse-reference-slots"]));
            string compactImage = File.ReadAllText(image);
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--reuse-reference-slots", "--reuse-reference-slots"]));
            Assert.AreEqual(compactImage, File.ReadAllText(image));
            File.WriteAllText(image, original);
            foreach (string[] args in new string[][] { ["--tir-budget"], ["--tir-budget", "0"],
                ["--tir-budget", "1000", "--tir-max-steps", "1000"], ["--last-use-reclamation", "--last-use-reclamation"] })
            {
                Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", source, "-o", image, .. args]));
                Assert.AreEqual(original, File.ReadAllText(image));
            }
        }
        finally { Directory.Delete(dir, true); }
    }
}
