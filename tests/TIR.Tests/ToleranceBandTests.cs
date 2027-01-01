using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains tolerance band behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ToleranceBandTests
{
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram P(int width, BigInteger a, BigInteger b, BigInteger t)
    {
        var type = TirType.Ti(width);
        return new("entry", TirType.Trit, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [new ConstOp("%a", new(type, a)), new ConstOp("%b", new(type, b)),
                new ConstOp("%t", new(type, t)), new CmpBandOp("%r", "%a", "%b", "%t")], new Return("%r"))
        });
    }
    /// <summary>Verifies replace behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="instruction">The instruction the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram Replace(TirProgram p, TirInstruction instruction)
    {
        var block = p.Blocks["entry"];
        return p with { Blocks = new Dictionary<string, TirBlock> { ["entry"] = block with
            { Instructions = [.. block.Instructions.Take(3), instruction] } } };
    }
    /// <summary>Verifies bad behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
        private static void Bad(string code, TirProgram p) => Assert.AreEqual(code,
        Assert.ThrowsExactly<TirValidationException>(() => TirValidator.Validate(p)).Code);
    /// <summary>Verifies every small triple matches inclusive rule behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EverySmallTripleMatchesInclusiveRule()
    {
        for (int a = -13; a <= 13; a++)
        for (int b = -13; b <= 13; b++)
        for (int t = 0; t <= 13; t++)
        {
            int expected = a < b - t ? -1 : a > b + t ? 1 : 0;
            Assert.AreEqual(new TirValue(TirType.Trit, expected), new TirInterpreter().Run(P(3, a, b, t)), $"a={a}, b={b}, t={t}");
        }
    }
    /// <summary>Verifies extreme differences and zero tolerance across all widths behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExtremeDifferencesAndZeroToleranceAcrossAllWidths()
    {
        for (int width = 1; width <= 256; width++)
        {
            var max = CorrectnessSupport.Bound(width);
            foreach (int sign in new[] { -1, 1 })
            {
                Assert.AreEqual(new BigInteger(sign), new TirInterpreter().Run(P(width, sign * max, -sign * max, max)).Number);
                Assert.AreEqual(BigInteger.Zero, new TirInterpreter().Run(P(width, sign * max, 0, max)).Number);
                Assert.AreEqual(new BigInteger(sign), new TirInterpreter().Run(P(width, sign * max, 0, 0)).Number);
            }
            Assert.AreEqual(BigInteger.Zero, new TirInterpreter().Run(P(width, max, max, 0)).Number);
        }
    }
    /// <summary>Verifies negative tolerance is runtime trap and untaken code does not trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NegativeToleranceIsRuntimeTrapAndUntakenCodeDoesNotTrap()
    {
        var p = P(3, 0, 0, -1);
        var validated = TirValidator.Validate(p);
        Assert.ThrowsExactly<InvalidToleranceException>(() => new TirInterpreter().Run(validated));
        var blocks = p.Blocks.ToDictionary();
        blocks["entry"] = new([], [new ConstOp("%c", new(TirType.Trit, 0))],
            new Switch3("%c", new("bad"), new("good"), new("bad")));
        blocks["bad"] = p.Blocks["entry"];
        blocks["good"] = new([], [], new Return("%c"));
        Assert.AreEqual(BigInteger.Zero, new TirInterpreter().Run(p with { Blocks = blocks }).Number);
    }
    /// <summary>Verifies all operands are subject to ssa and type checks behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllOperandsAreSubjectToSsaAndTypeChecks()
    {
        var p = P(3, 0, 0, 0);
        foreach (var op in new[] { new CmpBandOp("%r", "%missing", "%b", "%t"),
            new CmpBandOp("%r", "%a", "%missing", "%t"), new CmpBandOp("%r", "%a", "%b", "%missing") })
            Bad("UndefinedValue", Replace(p, op));
        Bad("UseBeforeDefinition", Replace(p, new CmpBandOp("%r", "%a", "%b", "%r")));
        Bad("DuplicateDefinition", Replace(p, new CmpBandOp("%a", "%a", "%b", "%t")));
        Bad("ReturnTypeMismatch", p with { ReturnType = TirType.Ti(3) });
        for (int operand = 0; operand < 3; operand++)
        foreach (var type in new[] { TirType.Ti(4), TirType.Trit })
        {
            var ops = p.Blocks["entry"].Instructions.ToArray();
            ops[operand] = new ConstOp(ops[operand].Dest!, new(type, 0));
            Bad("TypeMismatch", p with { Blocks = new Dictionary<string, TirBlock>
                { ["entry"] = p.Blocks["entry"] with { Instructions = ops } } });
        }
        var allTrits = p.Blocks["entry"].Instructions.Select(op => op is ConstOp c
            ? (TirInstruction)new ConstOp(c.Dest!, new(TirType.Trit, 0)) : op).ToArray();
        Bad("TypeMismatch", p with { Blocks = new Dictionary<string, TirBlock>
            { ["entry"] = p.Blocks["entry"] with { Instructions = allTrits } } });
    }
    /// <summary>Verifies malformed text is rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="instruction">The instruction the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("%r: ti<3> = tcmp.band %a, %b, %t")]
    [DataRow("%r: trit = tcmp.band %a, %b")]
    [DataRow("%r: trit = tcmp.band %a %b, %t")]
    [DataRow("%r: trit = tcmp.band %a, %b, %t, %a")]
    public void MalformedTextIsRejected(string instruction) => Assert.ThrowsExactly<TirParseException>(() =>
        TirParser.Parse($"func @f() -> trit {{entry: {instruction} ret %r}}"));
    /// <summary>Verifies budget counts one instruction and result can branch behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BudgetCountsOneInstructionAndResultCanBranch()
    {
        var p = P(3, 3, 0, 2);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, 4));
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p, 5).Number);
        var blocks = p.Blocks.ToDictionary();
        blocks["entry"] = blocks["entry"] with { Terminator = new Switch3("%r", new("exit"), new("exit"), new("exit")) };
        blocks["exit"] = new([], [], new Return("%r"));
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p with { Blocks = blocks }).Number);
    }
    /// <summary>Verifies compact example matches expanded reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactExampleMatchesExpandedReference()
    {
        // Executes a local helper step used by the surrounding test scenario.
                string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", file));
        var compact = Read("reaction-direction.tir");
        var expanded = Read("reaction-direction-expanded.tir");
        for (int a = -5; a <= 5; a++)
        for (int b = -5; b <= 5; b++)
        for (int t = 0; t <= 5; t++)
        {
            // Executes a local helper step used by the surrounding test scenario.
                        TirValue Run(string text) => new TirInterpreter().Run(TirParser.ParseAndValidate(text
                .Replace("const 103", $"const {a}").Replace("const 100", $"const {b}").Replace("const 2", $"const {t}")));
            Assert.AreEqual(Run(expanded), Run(compact), $"a={a}, b={b}, t={t}");
        }
    }
}
