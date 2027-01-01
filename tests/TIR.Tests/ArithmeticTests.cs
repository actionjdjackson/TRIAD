using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains arithmetic behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ArithmeticTests
{
    /// <summary>Verifies binary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="left">The left the scenario value supplied by this test or contract helper.</param>
    /// <param name="right">The right the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirInstruction Binary(string op, TirType type, string left = "%a", string right = "%b") => op switch
    {
        "sub" => new SubOp("%r", type, left, right),
        "mul" => new MulOp("%r", type, left, right),
        "div" => new DivOp("%r", type, left, right),
        "rem" => new RemOp("%r", type, left, right),
        _ => throw new ArgumentException(op)
    };
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="inputs">The inputs the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram Program(TirType result, TirInstruction op, params TirInstruction[] inputs) =>
        new("entry", result, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [.. inputs, op], new Return("%r"))
        });
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ConstOp C(string name, TirType type, BigInteger value) => new(name, TirValue.Create(type, value));
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string op, TirType type, BigInteger a, BigInteger b) =>
        new TirInterpreter().Run(Program(type, Binary(op, type), C("%a", type, a), C("%b", type, b)));
    /// <summary>Verifies bad behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
        private static void Bad(string code, TirProgram program) => Assert.AreEqual(code,
        Assert.ThrowsExactly<TirValidationException>(() => new TirInterpreter().Run(program)).Code);
    /// <summary>Verifies new arithmetic works across loop visits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(0)] [DataRow(1)] [DataRow(5)] [DataRow(10)] [DataRow(20)]
    public void NewArithmeticWorksAcrossLoopVisits(int n)
    {
        BigInteger expected = 1;
        for (int i = 2; i <= n; i++) expected *= i;
        Assert.AreEqual(expected, new TirInterpreter().Run(Examples.Factorial(n)).Number);
    }
    /// <summary>Verifies exhaustive small width against independent integer reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("sub")] [DataRow("mul")] [DataRow("div")] [DataRow("rem")]
    public void ExhaustiveSmallWidthAgainstIndependentIntegerReference(string op)
    {
        var type = TirType.Ti(3);
        for (int a = -13; a <= 13; a++)
        for (int b = -13; b <= 13; b++)
        {
            if ((op == "div" || op == "rem") && b == 0)
            {
                Assert.ThrowsExactly<DivideByZeroException>(() => Run(op, type, a, b));
                continue;
            }
            int expected = op switch { "sub" => a - b, "mul" => a * b, "div" => a / b, _ => a % b };
            if (Math.Abs(expected) > 13)
                Assert.ThrowsExactly<OverflowException>(() => Run(op, type, a, b));
            else
                Assert.AreEqual(new BigInteger(expected), Run(op, type, a, b).Number, $"{op}({a}, {b})");
            if (op == "div")
            {
                var q = Run("div", type, a, b).Number;
                var r = Run("rem", type, a, b).Number;
                Assert.AreEqual(new BigInteger(a), q * b + r);
                Assert.IsTrue(BigInteger.Abs(r) < Math.Abs(b));
                Assert.IsTrue(r.IsZero || r.Sign == Math.Sign(a));
            }
        }
    }
    /// <summary>Verifies full width boundaries and symmetric negative range behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(1)] [DataRow(12)] [DataRow(64)] [DataRow(256)]
    public void FullWidthBoundariesAndSymmetricNegativeRange(int width)
    {
        var type = TirType.Ti(width);
        var max = (BigInteger.Pow(3, width) - 1) / 2;
        Assert.AreEqual(max, Run("sub", type, max, 0).Number);
        Assert.AreEqual(-max, Run("sub", type, -max, 0).Number);
        Assert.ThrowsExactly<OverflowException>(() => Run("sub", type, max, -1));
        Assert.ThrowsExactly<OverflowException>(() => Run("sub", type, -max, 1));
        Assert.AreEqual(max, Run("mul", type, -max, -1).Number);
        Assert.AreEqual(-max, Run("mul", type, max, -1).Number);
        if (width > 1)
        {
            Assert.ThrowsExactly<OverflowException>(() => Run("mul", type, max, 2));
            Assert.ThrowsExactly<OverflowException>(() => Run("mul", type, -max, 2));
        }
        // Balanced ternary has no binary-style min/-1 overflow.
        Assert.AreEqual(max, Run("div", type, -max, -1).Number);
        Assert.AreEqual(BigInteger.Zero, Run("rem", type, -max, -1).Number);
        foreach (var number in new[] { -max, BigInteger.Zero, max })
        {
            var p = Program(type, new NegOp("%r", type, "%a"), C("%a", type, number));
            Assert.AreEqual(-number, new TirInterpreter().Run(p).Number);
        }
    }
    /// <summary>Verifies explicit conversions preserve values and check destination bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitConversionsPreserveValuesAndCheckDestinationBounds()
    {
        TirType[] types = [TirType.Trit, TirType.Ti(1), TirType.Ti(2), TirType.Ti(12), TirType.Ti(256)];
        foreach (var source in types)
        foreach (var target in types)
        foreach (var number in new[] { -source.MaxValue, -BigInteger.One, BigInteger.Zero, BigInteger.One, source.MaxValue })
        {
            var p = Program(target, new ConvertOp("%r", target, "%a"), C("%a", source, number));
            if (BigInteger.Abs(number) > target.MaxValue)
                Assert.ThrowsExactly<OverflowException>(() => new TirInterpreter().Run(p));
            else Assert.AreEqual(new TirValue(target, number), new TirInterpreter().Run(p));
        }
    }
    /// <summary>Verifies binary signatures and ssa rules behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("sub")] [DataRow("mul")] [DataRow("div")] [DataRow("rem")]
    public void BinarySignaturesAndSsaRules(string op)
    {
        var type = TirType.Ti(3);
        Bad("UndefinedValue", Program(type, Binary(op, type), C("%a", type, 1)));
        Bad("TypeMismatch", Program(type, Binary(op, type), C("%a", type, 1), C("%b", TirType.Ti(4), 1)));
        Bad("TypeMismatch", Program(TirType.Trit, Binary(op, TirType.Trit), C("%a", TirType.Trit, 1), C("%b", TirType.Trit, 1)));
        Bad("InvalidType", Program(type, Binary(op, new("ti", 0)), C("%a", type, 1), C("%b", type, 1)));
        Bad("UseBeforeDefinition", Program(type, Binary(op, type, "%r"), C("%b", type, 1)));
        Bad("DuplicateDefinition", Program(type, Binary(op, type), C("%a", type, 1), C("%b", type, 1), C("%r", type, 0)));
        Bad("ReturnTypeMismatch", Program(TirType.Ti(4), Binary(op, type), C("%a", type, 1), C("%b", type, 1)));
    }
    /// <summary>Verifies unary signatures and ssa rules behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnarySignaturesAndSsaRules()
    {
        var type = TirType.Ti(3);
        Bad("TypeMismatch", Program(type, new NegOp("%r", type, "%a"), C("%a", TirType.Ti(4), 1)));
        Bad("TypeMismatch", Program(TirType.Trit, new NegOp("%r", TirType.Trit, "%a"), C("%a", TirType.Trit, 1)));
        foreach (var op in new TirInstruction[] { new NegOp("%r", type, "%a"), new ConvertOp("%r", type, "%a") })
        {
            Bad("UndefinedValue", Program(type, op));
            Bad("DuplicateDefinition", Program(type, op, C("%a", type, 1), C("%r", type, 0)));
        }
        Bad("UseBeforeDefinition", Program(type, new NegOp("%r", type, "%r")));
        Bad("UseBeforeDefinition", Program(type, new ConvertOp("%r", type, "%r")));
        Bad("InvalidType", Program(type, new ConvertOp("%r", new("tlogic", 1), "%a"), C("%a", type, 1)));
        Bad("InvalidType", Program(type, new ConvertOp("%r", null!, "%a"), C("%a", type, 1)));
        Bad("InvalidType", Program(type, new NegOp("%r", null!, "%a"), C("%a", type, 1)));
        Bad("InvalidType", Program(type, new ConvertOp("%r", type, "%a"), new ConstOp("%a", new(new("tlogic", 1), 0))));
    }
    /// <summary>Verifies conversion result can drive switch and new ops consume budget behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConversionResultCanDriveSwitchAndNewOpsConsumeBudget()
    {
        var ti = TirType.Ti(3);
        var p = Program(TirType.Trit, new ConvertOp("%r", TirType.Trit, "%a"), C("%a", ti, -1));
        var blocks = p.Blocks.ToDictionary();
        blocks["entry"] = blocks["entry"] with { Terminator = new Switch3("%r", new("exit"), new("exit"), new("exit")) };
        blocks["exit"] = new([], [], new Return("%r"));
        Assert.AreEqual(-BigInteger.One, new TirInterpreter().Run(p with { Blocks = blocks }).Number);
        foreach (var op in new TirInstruction[] { Binary("sub", ti), Binary("mul", ti), Binary("div", ti), Binary("rem", ti),
            new NegOp("%r", ti, "%a"), new ConvertOp("%r", ti, "%a") })
        {
            var program = Program(ti, op, C("%a", ti, 1), C("%b", ti, 1));
            Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(program, 3));
            new TirInterpreter().Run(program, 4);
        }
    }
}
