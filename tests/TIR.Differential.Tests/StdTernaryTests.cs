using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using stdTernary;
using Triad.Tir;
using static Tir.Tests.CorrectnessSupport;

namespace Tir.Tests;
/// <summary>Contains std ternary behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class StdTernaryTests
{
    /// <summary>Verifies int t matches tir and mathematical reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("add")] [DataRow("sub")] [DataRow("mul")] [DataRow("div")]
    [DataRow("rem")] [DataRow("neg")] [DataRow("cmp")]
    public void IntTMatchesTirAndMathematicalReference(string op)
    {
        const uint seed = 0x53544404;
        var random = new Generator(seed);
        var max = Bound(32);
        BigInteger[] edges = [-max, -max + 1, -100, -3, -1, 0, 1, 3, 100, max - 1, max];
        List<(BigInteger A, BigInteger B)> pairs = [];
        foreach (var a in edges) foreach (var b in edges) pairs.Add((a, b));
        for (int i = 0; i < 1000; i++) pairs.Add((random.Number(32), random.Number(32)));
        List<string> failures = [];
        foreach (var (a, b) in pairs)
        {
            var expected = Reference(op, a, b, 32);
            var tir = Execute(op, 32, a, b);
            var external = Capture(() =>
            {
                var x = new IntT((long)a); var y = new IntT((long)b);
                return op switch
                {
                    "add" => (x + y).ToInt64(), "sub" => (x - y).ToInt64(),
                    "mul" => (x * y).ToInt64(), "div" => (x / y).ToInt64(),
                    "rem" => (x % y).ToInt64(), "neg" => (-x).ToInt64(),
                    "cmp" => Math.Sign(x.CompareTo(y)), _ => throw new ArgumentException(op)
                };
            });
            if (expected != tir || expected != external)
                failures.Add($"seed={seed}, op={op}, a={a}, b={b}, reference={expected}, TIR={tir}, stdTernary={external}");
        }
        Assert.IsEmpty(failures, string.Join(Environment.NewLine, failures));
    }
    /// <summary>Verifies int t conversions match ti32 bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IntTConversionsMatchTi32Bounds()
    {
        long max = (long)Bound(32);
        foreach (long n in new[] { long.MinValue, -max - 1, -max, -1, 0, 1, max, max + 1, long.MaxValue })
        {
            var expected = Reference("convert", n, 0, 32);
            Assert.AreEqual(expected, Capture(() => new IntT(n).ToInt64()), $"stdTernary value={n}");
            var target = TirType.Ti(32);
            var program = new TirProgram("entry", target, new Dictionary<string, TirBlock>
            {
                ["entry"] = new([], [new ConstOp("%n", new(TirType.Ti(64), n)),
                    new ConvertOp("%r", target, "%n")], new Return("%r"))
            });
            Assert.AreEqual(expected, Capture(() => new TirInterpreter().Run(program).Number), $"TIR value={n}");
        }
    }
}
