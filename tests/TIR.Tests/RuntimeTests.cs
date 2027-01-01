using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using System.Numerics;

namespace Tir.Tests;
/// <summary>Contains runtime behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class RuntimeTests
{
    /// <summary>Verifies self loop binds arguments simultaneously and refreshes instructions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SelfLoopBindsArgumentsSimultaneouslyAndRefreshesInstructions()
    {
        var ti = TirType.Ti(4);
        var p = new TirProgram("entry", ti, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [new ConstOp("%zero", TirValue.Create(ti, 0)),
                new ConstOp("%one", TirValue.Create(ti, 1)), new ConstOp("%two", TirValue.Create(ti, 2)),
                new ConstOp("%three", TirValue.Create(ti, 3))], new Branch(new("loop", "%one", "%two", "%zero"))),
            ["loop"] = new([new("%x", ti), new("%y", ti), new("%i", ti)],
                [new AddOp("%next", ti, "%i", "%one"), new Cmp3Op("%cmp", "%next", "%three")],
                new Switch3("%cmp", new("loop", "%y", "%x", "%next"), new("exit", "%y"), new("exit", "%x"))),
            ["exit"] = new([new("%answer", ti)], [], new Return("%answer"))
        });
        Assert.AreEqual(new BigInteger(2), new TirInterpreter().Run(p).Number);
    }
    /// <summary>Verifies empty block infinite loop is bounded behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyBlockInfiniteLoopIsBounded()
    {
        var p = new TirProgram("entry", TirType.Trit, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [], new Branch(new("loop"))),
            ["loop"] = new([], [], new Branch(new("loop")))
        });
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, 10));
    }
    /// <summary>Verifies instruction and terminator budget has exact boundary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InstructionAndTerminatorBudgetHasExactBoundary()
    {
        var p = new TirProgram("entry", TirType.Trit, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [new ConstOp("%x", TirValue.Create(TirType.Trit, 1))], new Return("%x"))
        });
        var interpreter = new TirInterpreter();
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => interpreter.Run(p, 1));
        Assert.AreEqual(BigInteger.One, interpreter.Run(p, 2).Number);
        Assert.AreEqual(BigInteger.One, interpreter.Run(p, long.MaxValue).Number);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => interpreter.Run(p, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => interpreter.Run(p, -1));
    }
    /// <summary>Verifies checked addition uses exact big integers at both bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CheckedAdditionUsesExactBigIntegersAtBothBounds()
    {
        foreach (int width in new[] { 1, 2, 12, 64, 256 })
        {
            var ti = TirType.Ti(width);
            var max = (BigInteger.Pow(3, width) - 1) / 2;
            // Executes a local helper step used by the surrounding test scenario.
                        TirProgram Add(BigInteger a, BigInteger b) => new("entry", ti, new Dictionary<string, TirBlock>
            {
                ["entry"] = new([], [new ConstOp("%a", TirValue.Create(ti, a)),
                    new ConstOp("%b", TirValue.Create(ti, b)), new AddOp("%sum", ti, "%a", "%b")], new Return("%sum"))
            });
            var interpreter = new TirInterpreter();
            Assert.AreEqual(max, interpreter.Run(Add(max, 0)).Number);
            Assert.AreEqual(-max, interpreter.Run(Add(-max, 0)).Number);
            Assert.AreEqual(BigInteger.Zero, interpreter.Run(Add(max, -max)).Number);
            Assert.ThrowsExactly<OverflowException>(() => interpreter.Run(Add(max, 1)));
            Assert.ThrowsExactly<OverflowException>(() => interpreter.Run(Add(-max, -1)));
            Assert.ThrowsExactly<OverflowException>(() => TirValue.Create(ti, max + 1));
            Assert.ThrowsExactly<OverflowException>(() => TirValue.Create(ti, -max - 1));
        }
    }
    /// <summary>Verifies small width addition exhaustively matches mathematics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SmallWidthAdditionExhaustivelyMatchesMathematics()
    {
        var ti = TirType.Ti(2); // [-4, 4]
        for (int a = -4; a <= 4; a++)
        for (int b = -4; b <= 4; b++)
        {
            var p = new TirProgram("entry", ti, new Dictionary<string, TirBlock>
            {
                ["entry"] = new([], [new ConstOp("%a", TirValue.Create(ti, a)),
                    new ConstOp("%b", TirValue.Create(ti, b)), new AddOp("%sum", ti, "%a", "%b")], new Return("%sum"))
            });
            if (Math.Abs(a + b) <= 4)
                Assert.AreEqual(new BigInteger(a + b), new TirInterpreter().Run(p).Number);
            else Assert.ThrowsExactly<OverflowException>(() => new TirInterpreter().Run(p));
        }
    }
    /// <summary>Verifies validated snapshot owns all collections and can be reused behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ValidatedSnapshotOwnsAllCollectionsAndCanBeReused()
    {
        var ti = TirType.Ti(4);
        var instructions = new List<TirInstruction> { new ConstOp("%x", TirValue.Create(ti, 3)) };
        var args = new List<string> { "%x" };
        var parameters = new List<BlockParameter> { new("%p", ti) };
        var blocks = new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], instructions, new Branch(new("exit", args))),
            ["exit"] = new(parameters, [], new Return("%p"))
        };
        var validated = TirValidator.Validate(new("entry", ti, blocks));
        instructions.Clear(); args[0] = "%missing"; parameters.Clear(); blocks.Clear();
        var interpreter = new TirInterpreter();
        for (int i = 0; i < 3; i++) Assert.AreEqual(new BigInteger(3), interpreter.Run(validated).Number);
        var loop = TirValidator.Validate(Examples.Sum(10));
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => interpreter.Run(loop, 5));
        Assert.AreEqual(new BigInteger(55), interpreter.Run(loop).Number);
    }
}
