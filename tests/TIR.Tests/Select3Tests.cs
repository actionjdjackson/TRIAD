using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains select3 behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class Select3Tests
{
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="condition">The condition the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram P(TirType type, int condition) => new("entry", type, new Dictionary<string, TirBlock>
    {
        ["entry"] = new([], [new ConstOp("%c", new(TirType.Trit, condition)),
            new ConstOp("%n", new(type, -type.MaxValue)), new ConstOp("%z", new(type, 0)),
            new ConstOp("%p", new(type, type.MaxValue)), new Select3Op("%r", type, "%c", "%n", "%z", "%p")], new Return("%r"))
    });
    /// <summary>Verifies edit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram Edit(TirProgram p, int index, TirInstruction op)
    {
        var instructions = p.Blocks["entry"].Instructions.ToArray(); instructions[index] = op;
        return p with { Blocks = new Dictionary<string, TirBlock> { ["entry"] = p.Blocks["entry"] with { Instructions = instructions } } };
    }
    /// <summary>Verifies bad behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
        private static void Bad(string code, TirProgram p) => Assert.AreEqual(code,
        Assert.ThrowsExactly<TirValidationException>(() => new TirInterpreter().Run(p)).Code);
    /// <summary>Verifies every condition and supported type preserves exact value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EveryConditionAndSupportedTypePreservesExactValue()
    {
        TirType[] types = [TirType.Trit, .. Enumerable.Range(1, 256).Select(TirType.Ti)];
        foreach (var type in types)
        for (int condition = -1; condition <= 1; condition++)
        {
            var p = P(type, condition);
            Assert.AreEqual(new TirValue(type, condition * type.MaxValue), new TirInterpreter().Run(p));
            // Equivalent switch3 with branch arguments into a merge block.
            var blocks = p.Blocks.ToDictionary();
            blocks["entry"] = new([], p.Blocks["entry"].Instructions.Take(4).ToArray(),
                new Switch3("%c", new("merge", "%n"), new("merge", "%z"), new("merge", "%p")));
            blocks["merge"] = new([new("%merged", type)], [], new Return("%merged"));
            Assert.AreEqual(new TirInterpreter().Run(p with { Blocks = blocks }), new TirInterpreter().Run(p));
        }
    }
    /// <summary>Verifies checks all names even for unselected choices behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ChecksAllNamesEvenForUnselectedChoices()
    {
        var type = TirType.Ti(3); var p = P(type, 0);
        foreach (var op in new[] {
            new Select3Op("%r", type, "%missing", "%n", "%z", "%p"),
            new Select3Op("%r", type, "%c", "%missing", "%z", "%p"),
            new Select3Op("%r", type, "%c", "%n", "%missing", "%p"),
            new Select3Op("%r", type, "%c", "%n", "%z", "%missing") })
            Bad("UndefinedValue", Edit(p, 4, op));
        Bad("UseBeforeDefinition", Edit(p, 4, new Select3Op("%r", type, "%c", "%r", "%z", "%p")));
        Bad("DuplicateDefinition", Edit(p, 4, new Select3Op("%n", type, "%c", "%n", "%z", "%p")));
        Bad("InvalidType", Edit(p, 4, new Select3Op("%r", null!, "%c", "%n", "%z", "%p")));
        Bad("InvalidType", Edit(p, 4, new Select3Op("%r", new("tlogic", 1), "%c", "%n", "%z", "%p")));
        Bad("ReturnTypeMismatch", p with { ReturnType = TirType.Trit });
    }
    /// <summary>Verifies exact signatures including trit versus ti one behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactSignaturesIncludingTritVersusTiOne()
    {
        var type = TirType.Ti(1); var p = P(type, 0);
        Bad("TypeMismatch", Edit(p, 0, new ConstOp("%c", new(type, 0))));
        foreach (int index in new[] { 1, 2, 3 })
        foreach (var wrongType in new[] { TirType.Trit, TirType.Ti(2) })
            Bad("TypeMismatch", Edit(p, index, new ConstOp(p.Blocks["entry"].Instructions[index].Dest!, new(wrongType, 0))));
        Bad("TypeMismatch", Edit(p, 4, new Select3Op("%r", TirType.Ti(2), "%c", "%n", "%z", "%p")));
    }
    /// <summary>Verifies unselected producer still traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnselectedProducerStillTraps()
    {
        var p = P(TirType.Ti(3), 0);
        // The selected value is %z, but %p must still be computed first.
        p = Edit(p, 3, new DivOp("%p", TirType.Ti(3), "%n", "%z"));
        Assert.ThrowsExactly<DivideByZeroException>(() => new TirInterpreter().Run(p));
    }
    /// <summary>Verifies non dominating alternative is rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NonDominatingAlternativeIsRejected()
    {
        const string text = """
            func @bad() -> ti<3> {
            entry:
              %c: trit = const 0
              %z: ti<3> = const 0
              switch3 %c, left, right, right
            left:
              %onlyLeft: ti<3> = const 1
              br merge
            right:
              br merge
            merge:
              %r: ti<3> = tselect3 %c, %onlyLeft, %z, %z
              ret %r
            }
            """;
        Assert.AreEqual("DominanceViolation", Assert.ThrowsExactly<TirValidationException>(() => TirParser.ParseAndValidate(text)).Code);
    }
    /// <summary>Verifies malformed syntax behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="operands">The operands the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("%c, %n, %z")]
    [DataRow("%c %n, %z, %p")]
    [DataRow("%c, %n, %z, %p, %n")]
    [DataRow("%c, %n, %z, 1")]
    public void MalformedSyntax(string operands) => Assert.ThrowsExactly<TirParseException>(() =>
        TirParser.Parse($"func @f() -> trit {{entry: %r: trit = tselect3 {operands} ret %r}}"));
    /// <summary>Verifies counts one step and allows aliased choices behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CountsOneStepAndAllowsAliasedChoices()
    {
        var p = P(TirType.Trit, 1);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, 5));
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p, 6).Number);
        p = Edit(p, 4, new Select3Op("%r", TirType.Trit, "%c", "%c", "%c", "%c"));
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
    }
    /// <summary>Verifies parsed example executes all three outcomes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ParsedExampleExecutesAllThreeOutcomes()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", "select3.tir"));
        foreach (var (left, expected) in new[] { (7, -20), (10, 0), (12, 30) })
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(TirParser.ParseAndValidate(
                text.Replace("const 7", $"const {left}"))).Number);
    }
    /// <summary>Verifies selection refreshes on loop visits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SelectionRefreshesOnLoopVisits()
    {
        const string text = """
            func @loop() -> ti<3> {
            entry:
              %zero: ti<3> = const 0
              %one: ti<3> = const 1
              %start: ti<3> = const -1
              br loop(%start)
            loop(%i: ti<3>):
              %c: trit = tcmp3 %i, %zero
              %selected: ti<3> = tselect3 %c, %start, %zero, %one
              %next: ti<3> = tadd.checked %i, %one
              switch3 %c, loop(%next), loop(%next), exit(%selected)
            exit(%answer: ti<3>):
              ret %answer
            }
            """;
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(TirParser.ParseAndValidate(text)).Number);
    }
}
