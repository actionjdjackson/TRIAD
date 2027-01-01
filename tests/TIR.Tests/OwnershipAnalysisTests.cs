using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains ownership analysis behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class OwnershipAnalysisTests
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
    /// <summary>Verifies sign behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ConstOp Sign(string name) => new(name, TirValue.Create(TirType.Trit, 0));
    /// <summary>Verifies analyze behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="blocks">The blocks the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static OwnershipReport Analyze(params (string Label, TirBlock Block)[] blocks) =>
        OwnershipAnalysis.Analyze(TirValidator.Validate(new TirProgram("entry", TirType.Void,
            blocks.ToDictionary(b => b.Label, b => b.Block))));
    /// <summary>Verifies is set behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario values supplied by this test or contract helper.</param>
        private static void IsSet(IReadOnlySet<string> actual, params string[] expected) =>
        CollectionAssert.AreEquivalent(expected, actual.ToArray());
    /// <summary>Verifies straight line origins last uses and dead definitions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StraightLineOriginsLastUsesAndDeadDefinitions()
    {
        var report = Analyze(("entry", new([], [Text("literal", "A"), Int("n", 1),
            new TextConcatOp("fresh", "literal", "literal"), new TextFormatOp("alias", "fresh"),
            new PrintOp("fresh"), new PrintOp("alias"), new TextFormatOp("unused", "n")], new ReturnVoid())));
        Assert.AreEqual(ReferenceOrigin.PinnedLiteral, report.Values["literal"].Origin);
        Assert.AreEqual(ReferenceOrigin.Scalar, report.Values["n"].Origin);
        Assert.AreEqual(ReferenceOrigin.FreshAllocation, report.Values["fresh"].Origin);
        Assert.AreEqual(ReferenceOrigin.ForwardedReference, report.Values["alias"].Origin);
        CollectionAssert.AreEqual(new[] { "fresh" }, report.AliasInputs["alias"].ToArray());
        var points = report.Blocks["entry"].Instructions;
        IsSet(points[2].LastUses, "literal");
        IsSet(points[3].After, "fresh", "alias", "n");
        IsSet(points[4].LastUses, "fresh");
        IsSet(points[5].LastUses, "alias");
        Assert.AreEqual("unused", points[6].DeadDefinition);
        IsSet(points[6].LastUses, "n");
        IsSet(report.Blocks["entry"].Entry);
    }
    /// <summary>Verifies branch edges keep distinct live sets and duplicate arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BranchEdgesKeepDistinctLiveSetsAndDuplicateArguments()
    {
        var report = Analyze(
            ("entry", new([], [Text("a", "A"), Text("b", "B"), Sign("cond")],
                new Switch3("cond", new("join", "a", "a"), new("join", "b", "a"), new("exit")))),
            ("join", new([new("x", S), new("unused", S)], [new PrintOp("x"), new PrintOp("b")], new ReturnVoid())),
            ("exit", new([], [], new ReturnVoid())));
        var entry = report.Blocks["entry"];
        IsSet(entry.BeforeTerminator, "a", "b", "cond");
        IsSet(entry.Edges[0].RequiredBeforeTransfer, "a", "b");
        IsSet(entry.Edges[0].DirectLiveThrough, "b");
        CollectionAssert.AreEqual(new[] { "a", "a" }, entry.Edges[0].Arguments.ToArray());
        IsSet(entry.Edges[0].EndingNames, "a", "cond");
        IsSet(entry.Edges[2].RequiredBeforeTransfer);
        IsSet(entry.Edges[2].EndingNames, "a", "b", "cond");
        IsSet(report.Blocks["join"].UnusedParameters, "unused");
        IsSet(report.Blocks["join"].Entry, "x", "b");
        Assert.AreEqual(ReferenceOrigin.BlockParameter, report.Values["x"].Origin);
    }
    /// <summary>Verifies loop back edge swaps parameters and keeps dominating value live behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopBackEdgeSwapsParametersAndKeepsDominatingValueLive()
    {
        var report = Analyze(
            ("entry", new([], [Text("a", "A"), Text("b", "B"), Text("suffix", "!"), Sign("cond")], new Branch(new("loop", "a", "b")))),
            ("loop", new([new("x", S), new("y", S)], [new TextConcatOp("next", "x", "suffix"), new PrintOp("next")],
                new Switch3("cond", new("loop", "y", "next"), new("exit", "x"), new("exit", "y")))),
            ("exit", new([new("out", S)], [new PrintOp("out")], new ReturnVoid())));
        var loop = report.Blocks["loop"];
        IsSet(loop.Entry, "x", "y", "suffix", "cond");
        IsSet(loop.Edges[0].DirectLiveThrough, "suffix", "cond");
        IsSet(loop.Edges[0].RequiredBeforeTransfer, "suffix", "cond", "y", "next");
        IsSet(loop.Edges[0].EndingNames, "x", "y", "next");
        IsSet(loop.Instructions[1].LastUses); // next is live on the back edge
        IsSet(loop.Edges[1].RequiredBeforeTransfer, "x");
        IsSet(loop.Edges[1].EndingNames, "x", "y", "next", "suffix", "cond");
    }
    /// <summary>Verifies selection and reference containing buffers are not unique owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SelectionAndReferenceContainingBuffersAreNotUniqueOwners()
    {
        var buffer = TirType.Buffer(S);
        var report = Analyze(("entry", new([], [Int("n", 1), Int("idx", 0), Sign("cond"),
            Text("a", "A"), Text("b", "B"), new Select3Op("selected", S, "cond", "a", "a", "b"),
            new AllocOp("array", buffer, "n"), new StoreOp("array", "idx", "selected"),
            new BufferCopyOp("copy", buffer, "array"), new LoadOp("loaded", S, "copy", "idx"),
            new PrintOp("loaded")], new ReturnVoid())));
        Assert.AreEqual(ReferenceOrigin.Selection, report.Values["selected"].Origin);
        CollectionAssert.AreEqual(new[] { "a", "a", "b" }, report.AliasInputs["selected"].ToArray());
        Assert.AreEqual(ReferenceOrigin.FreshAllocation, report.Values["array"].Origin);
        Assert.AreEqual(buffer, report.Values["copy"].ReferenceType);
        Assert.AreEqual(ReferenceOrigin.LoadedReference, report.Values["loaded"].Origin);
        IsSet(report.Blocks["entry"].Instructions[7].LastUses, "selected");
        IsSet(report.Blocks["entry"].Instructions[9].LastUses, "copy", "idx");
    }
    /// <summary>Verifies returned reference is an escape not an instruction last use behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReturnedReferenceIsAnEscapeNotAnInstructionLastUse()
    {
        var p = TirValidator.Validate(new("entry", S, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [Text("a", "A"), new TextConcatOp("b", "a", "a")], new Return("b"))
        }));
        var report = OwnershipAnalysis.Analyze(p);
        Assert.AreEqual("b", report.Blocks["entry"].ReturnedReference);
        IsSet(report.Blocks["entry"].BeforeTerminator, "b");
        Assert.IsNull(report.Blocks["entry"].Instructions[1].DeadDefinition);
    }
    /// <summary>Verifies frontend loops and interpolation produce analyzable ir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FrontendLoopsAndInterpolationProduceAnalyzableIr()
    {
        var compiled = TriadCompiler.Compile("""
            func main() -> ti<12> {
                var i: ti<12> = 0;
                var s: string = "start";
                while i < 4 {
                    s = "Iteration {i}";
                    print(s.slice(0, 2));
                    i++;
                }
                print(s);
                return i;
            }
            """);
        var report = OwnershipAnalysis.Analyze(compiled.Validated);
        Assert.IsTrue(report.Values.Values.Any(v => v.Origin == ReferenceOrigin.FreshAllocation));
        Assert.IsTrue(report.Values.Values.Any(v => v.Origin == ReferenceOrigin.BlockParameter));
        foreach (var block in report.Blocks.Values)
        {
            foreach (var point in block.Instructions)
            {
                Assert.IsTrue(point.LastUses.IsSubsetOf(point.Before));
                Assert.IsFalse(point.LastUses.Overlaps(point.After));
            }
        }
    }
}
