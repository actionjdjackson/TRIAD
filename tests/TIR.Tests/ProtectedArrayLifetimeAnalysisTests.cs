using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains protected array lifetime analysis behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ProtectedArrayLifetimeAnalysisTests
{
    private static readonly TirType I = TirType.Ti(27);
    private static readonly TirType B = new("buf", 0, I);
    /// <summary>Verifies one behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ConstOp One() => new("n", TirValue.Create(I, 1));
    /// <summary>Verifies analyze behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="blocks">The blocks the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static IReadOnlyDictionary<string, ProtectedArrayLifetime> Analyze(params (string Label, TirBlock Block)[] blocks) =>
        ProtectedArrayLifetimeAnalysis.Analyze(TirValidator.Validate(new TirProgram("entry", TirType.Void,
            blocks.ToDictionary(b => b.Label, b => b.Block))));
    /// <summary>Verifies local copies and unused allocations have independent release points behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LocalCopiesAndUnusedAllocationsHaveIndependentReleasePoints()
    {
        var r = Analyze(("entry", new([], [One(), new AllocOp("a", B, "n"),
            new BufferCopyOp("b", B, "a"), new LengthOp("len", I, "b"),
            new AllocOp("unused", B, "n")], new ReturnVoid())));
        Assert.AreEqual<int?>(2, r["a"].ReleaseAfterInstruction);
        Assert.AreEqual<int?>(3, r["b"].ReleaseAfterInstruction);
        Assert.AreEqual<int?>(4, r["unused"].ReleaseAfterInstruction);
    }
    /// <summary>Verifies transferred and dominating references are retained behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TransferredAndDominatingReferencesAreRetained()
    {
        var r = Analyze(("entry", new([], [One(), new AllocOp("a", B, "n"), new AllocOp("b", B, "n")],
                new Branch(new("next", "a", "a")))),
            ("next", new([new("x", B), new("y", B)], [new LengthOp("len", I, "x"),
                new LengthOp("len2", I, "b")], new ReturnVoid())));
        Assert.IsNull(r["a"].ReleaseAfterInstruction);
        Assert.IsNull(r["b"].ReleaseAfterInstruction);
        Assert.IsFalse(r.ContainsKey("x"));
        Assert.IsFalse(r.ContainsKey("y"));
    }
    /// <summary>Verifies loop local allocation is eligible but carried allocation is not behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopLocalAllocationIsEligibleButCarriedAllocationIsNot()
    {
        var r = Analyze(("entry", new([], [One(), new AllocOp("a", B, "n")], new Branch(new("loop", "a")))),
            ("loop", new([new("x", B)], [new AllocOp("local", B, "n"), new LengthOp("len", I, "local"),
                new Cmp3Op("c", "n", "len")], new Switch3("c", new("exit"), new("exit"), new("loop", "x")))),
            ("exit", new([], [], new ReturnVoid())));
        Assert.IsNull(r["a"].ReleaseAfterInstruction);
        Assert.AreEqual<int?>(1, r["local"].ReleaseAfterInstruction);
    }
    /// <summary>Verifies direct growing array across blocks has release at last use behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DirectGrowingArrayAcrossBlocksHasReleaseAtLastUse()
    {
        var r = Analyze(("entry", new([], [One(), new AllocOp("a", B, "n")], new Branch(new("grow")))),
            ("grow", new([], [new ReserveOp("a", "n")], new Branch(new("read")))),
            ("read", new([], [new LengthOp("len", I, "a")], new ReturnVoid())));
        Assert.AreEqual("entry", r["a"].Block);
        Assert.AreEqual("read", r["a"].ReleaseBlock);
        Assert.AreEqual<int?>(0, r["a"].ReleaseAfterInstruction);
    }
    /// <summary>Verifies growing array live across backedge is retained behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowingArrayLiveAcrossBackedgeIsRetained()
    {
        var r = Analyze(("entry", new([], [One(), new AllocOp("a", B, "n")], new Branch(new("loop")))),
            ("loop", new([], [new ReserveOp("a", "n"), new LengthOp("len", I, "a"),
                new Cmp3Op("c", "n", "len")], new Switch3("c", new("exit"), new("exit"), new("loop")))),
            ("exit", new([], [], new ReturnVoid())));
        Assert.IsNull(r["a"].ReleaseAfterInstruction);
    }
    /// <summary>Verifies growing array transferred through block parameter is retained behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowingArrayTransferredThroughBlockParameterIsRetained()
    {
        var r = Analyze(("entry", new([], [One(), new AllocOp("a", B, "n"), new ReserveOp("a", "n")],
                new Branch(new("read", "a")))),
            ("read", new([new("x", B)], [new LengthOp("len", I, "x")], new ReturnVoid())));
        Assert.IsNull(r["a"].ReleaseAfterInstruction);
    }
}
