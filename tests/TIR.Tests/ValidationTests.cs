using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using System.Numerics;

namespace Tir.Tests;

[TestClass]
public sealed class ValidationTests
{
    private static readonly TirType Ti = TirType.Ti(4);
    private static ConstOp C(string name, int value = 0) => new(name, TirValue.Create(Ti, value));
    private static TirProgram P(params (string, TirBlock)[] blocks) => new("entry", Ti,
        blocks.ToDictionary(x => x.Item1, x => x.Item2));
    private static TirBlock B(TirTerminator term, params TirInstruction[] ops) => new([], ops, term);
    private static void Bad(string code, TirProgram program)
    {
        var error = Assert.ThrowsExactly<TirValidationException>(() => new TirInterpreter().Run(program));
        Assert.AreEqual(code, error.Code, error.Message);
    }

    [TestMethod]
    [DataRow(2, -1)] [DataRow(5, 0)] [DataRow(9, 1)]
    public void DiamondMerges(int input, int expected) =>
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(Examples.Diamond(input)).Number);

    [TestMethod]
    [DataRow(0)] [DataRow(1)] [DataRow(2)] [DataRow(10)] [DataRow(100)]
    public void LoopMatchesIndependentFormula(int n) =>
        Assert.AreEqual(new BigInteger(n) * (n + 1) / 2, new TirInterpreter().Run(Examples.Sum(n)).Number);

    [TestMethod]
    public void UndefinedNamesInOperationsReturnsAndEdges()
    {
        Bad("UndefinedValue", P(("entry", B(new Return("%r"), new AddOp("%r", Ti, "%missing", "%missing")))));
        Bad("UndefinedValue", P(("entry", B(new Return("%missing")))));
        Bad("UndefinedValue", P(("entry", B(new Branch(new("exit", "%missing")))),
            ("exit", new([new("%p", Ti)], [], new Return("%p")))));
        Bad("UndefinedValue", P(("entry", B(new Switch3("%missing", new("exit"), new("exit"), new("exit")), C("%x"))),
            ("exit", B(new Return("%x")))));
    }

    [TestMethod]
    public void DuplicateDefinitionsIncludeParametersAndDifferentBlocks()
    {
        Bad("DuplicateDefinition", P(("entry", B(new Return("%x"), C("%x"), C("%x")))));
        Bad("DuplicateDefinition", P(("entry", B(new Branch(new("exit", "%x")), C("%x"))),
            ("exit", new([new("%x", Ti)], [], new Return("%x")))));
        Bad("DuplicateDefinition", P(("entry", B(new Branch(new("exit")), C("%x"))),
            ("exit", B(new Return("%x"), C("%x")))));
        Bad("DuplicateDefinition", P(("entry", B(new Branch(new("exit", "%x", "%x")), C("%x"))),
            ("exit", new([new("%p", Ti), new("%p", Ti)], [], new Return("%p")))));
        Bad("DuplicateDefinition", P(("entry", B(new Branch(new("exit", "%x")), C("%x"))),
            ("exit", new([new("%p", Ti)], [C("%p")], new Return("%p")))));
    }

    [TestMethod]
    public void SameBlockForwardAndSelfReferencesAreRejected()
    {
        Bad("UseBeforeDefinition", P(("entry", B(new Return("%sum"), new AddOp("%sum", Ti, "%x", "%x"), C("%x")))));
        Bad("UseBeforeDefinition", P(("entry", B(new Return("%x"), new AddOp("%x", Ti, "%x", "%x")))));
    }

    [TestMethod]
    public void BranchLocalDefinitionCannotLeakAcrossMerge()
    {
        var p = Examples.Diamond(2);
        var blocks = p.Blocks.ToDictionary();
        blocks["merge"] = new([], [], new Return("%less"));
        foreach (var label in new[] { "less", "equal", "greater" })
            blocks[label] = blocks[label] with { Terminator = new Branch(new("merge")) };
        Bad("DominanceViolation", p with { Blocks = blocks });
    }

    [TestMethod]
    public void LoopBodyDefinitionCannotBeReadOnFirstHeaderVisit()
    {
        var p = Examples.Sum(3);
        var blocks = p.Blocks.ToDictionary();
        blocks["loop"] = blocks["loop"] with { Instructions = [new Cmp3Op("%cmp", "%nextI", "%n")] };
        Bad("DominanceViolation", p with { Blocks = blocks });
    }

    [TestMethod]
    public void ForwardTextualBlockOrderDoesNotAffectDominance() =>
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(P(
            ("exit", B(new Return("%x"))), ("entry", B(new Branch(new("exit")), C("%x", 1))))).Number);

    [TestMethod]
    public void AllSwitchEdgesAreCheckedEvenWhenUntaken()
    {
        var p = Examples.Diamond(2);
        var blocks = p.Blocks.ToDictionary();
        var s = (Switch3)blocks["entry"].Terminator;
        blocks["entry"] = blocks["entry"] with { Terminator = s with { Greater = new("absent") } };
        Bad("UnknownTarget", p with { Blocks = blocks });
        blocks["entry"] = blocks["entry"] with { Terminator = s with { Greater = new("greater", "%sum") } };
        Bad("BranchArgumentCount", p with { Blocks = blocks });
        blocks = p.Blocks.ToDictionary();
        blocks["greater"] = blocks["greater"] with { Terminator = new Branch(new("merge", "%cmp")) };
        Bad("BranchArgumentType", p with { Blocks = blocks });
    }

    [TestMethod]
    public void BranchArgumentCountsAndTypes()
    {
        foreach (var args in new[] { Array.Empty<string>(), new[] { "%x", "%x" } })
            Bad("BranchArgumentCount", P(("entry", B(new Branch(new("exit", args)), C("%x"))),
                ("exit", new([new("%p", Ti)], [], new Return("%p")))));
        Bad("BranchArgumentType", P(("entry", B(new Branch(new("exit", "%x")), C("%x"))),
            ("exit", new([new("%p", TirType.Ti(5))], [C("%answer")], new Return("%answer")))));
        Bad("UnknownTarget", P(("entry", B(new Branch(new("absent"))))));
    }

    [TestMethod]
    public void InstructionAndReturnSignatures()
    {
        Bad("TypeMismatch", P(("entry", B(new Return("%r"), C("%x"),
            new ConstOp("%y", TirValue.Create(TirType.Ti(5), 0)), new AddOp("%r", Ti, "%x", "%y")))));
        Bad("TypeMismatch", P(("entry", B(new Return("%x"), C("%x"),
            new ConstOp("%y", TirValue.Create(TirType.Trit, 0)), new Cmp3Op("%c", "%x", "%y")))));
        Bad("ReturnTypeMismatch", P(("entry", B(new Return("%c"), C("%x"), new Cmp3Op("%c", "%x", "%x")))));
    }

    [TestMethod]
    public void TritAndTiOneAreDistinct()
    {
        Assert.AreNotEqual(TirType.Trit, TirType.Ti(1));
        var p = new TirProgram("entry", TirType.Ti(1), new Dictionary<string, TirBlock>
        {
            ["entry"] = B(new Switch3("%x", new("exit"), new("exit"), new("exit")),
                new ConstOp("%x", TirValue.Create(TirType.Ti(1), 0))),
            ["exit"] = B(new Return("%x"))
        });
        Bad("TypeMismatch", p);
        Bad("TypeMismatch", new("entry", TirType.Trit, new Dictionary<string, TirBlock>
        {
            ["entry"] = B(new Return("%r"), new ConstOp("%x", TirValue.Create(TirType.Trit, 0)),
                new AddOp("%r", TirType.Trit, "%x", "%x"))
        }));
        Bad("BranchArgumentType", p with { Blocks = new Dictionary<string, TirBlock>
        {
            ["entry"] = B(new Branch(new("exit", "%x")), new ConstOp("%x", TirValue.Create(TirType.Ti(1), 0))),
            ["exit"] = new([new("%p", TirType.Trit)], [], new Return("%p"))
        }});
    }

    [TestMethod]
    public void EntryAndReachabilityRules()
    {
        Bad("InvalidEntry", P());
        Bad("InvalidEntry", P(("other", B(new Return("%x"), C("%x")))));
        Bad("UnsupportedEntryType", P(("entry", new([new("%x", TirType.Buffer(Ti))], [], new Return("%x")))));
        Bad("EntryPredecessor", P(("entry", B(new Branch(new("entry"))))));
        Bad("UnreachableBlock", P(("entry", B(new Return("%x"), C("%x"))), ("dead", B(new Return("%x")))));
    }

    [TestMethod]
    public void MalformedTypesConstantsAndNodes()
    {
        foreach (var type in new[] { new TirType("ti", 0), new TirType("ti", 257), new TirType("trit", 2), new TirType("tlogic", 1), null! })
            Bad("InvalidType", P(("entry", B(new Return("%x"), new ConstOp("%x", new(type, 0))))));
        Bad("ConstantOutOfRange", P(("entry", B(new Return("%x"), new ConstOp("%x", new(Ti, 41))))));
        Bad("InvalidType", P(("entry", B(new Return("%x"), C("%x")))) with { ReturnType = null! });
        Bad("MalformedProgram", null!);
        Bad("InvalidEntry", new("entry", Ti, null!));
        Bad("MalformedProgram", P(("entry", null!)));
        Bad("MalformedProgram", P(("entry", new(null!, [], new Return("%x")))));
        Bad("MalformedProgram", P(("entry", new([], null!, new Return("%x")))));
        Bad("MalformedProgram", P(("entry", new([null!], [], new Return("%x")))));
        Bad("MalformedProgram", P(("entry", B(new Return("%x"), (TirInstruction)null!))));
        Bad("MalformedProgram", P(("entry", B(new Branch(null!)))));
        Bad("MalformedProgram", P(("entry", B(new Branch(new("exit", (IReadOnlyList<string>)null!))))));
        Bad("InvalidTerminator", P(("entry", B(null!, C("%x")))));
        Bad("InvalidTerminator", P(("entry", B(new UnknownTerminator()))));
        Bad("UnknownInstruction", P(("entry", B(new Return("%x"), new UnknownOp("%x")))));
        Bad("InvalidName", P(("entry", B(new Return("%x"), C(" ")))));
        Bad("InvalidName", P(("entry", B(new Return(null!)))));
        Bad("InvalidName", P(("entry", B(new Branch(new(""))))));
    }

    [TestMethod]
    public void ValidationPrecedesAnyRuntimeArithmetic()
    {
        Bad("UndefinedValue", P(("entry", B(new Return("%missing"), C("%max", 40), C("%one", 1),
            new AddOp("%overflow", Ti, "%max", "%one")))));
    }
    private sealed record UnknownOp(string Dest) : TirInstruction(Dest);
    private sealed record UnknownTerminator : TirTerminator;
}
