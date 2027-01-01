using System.Globalization;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains complex tir behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ComplexTirTests
{
    private const string Prefix = "func @f() -> complex { entry: %x: tf<18,9> = fconst 1, 1, evenrank " +
        "%z: complex = cx.make %x, %x ";
    /// <summary>Verifies exact instruction limit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactInstructionLimit()
    {
        var p = TirParser.ParseAndValidate(Prefix + "%a: complex = cx.mul %z, %z, evenrank ret %a }");
        var interpreter = new TirInterpreter();
        Assert.AreEqual("0 + 2i", interpreter.Run(p, 4, 0, 0).DisplayValue());
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => interpreter.Run(p, 3));
    }
    /// <summary>Verifies invalid instructions and unsupported signatures behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidInstructionsAndUnsupportedSignatures()
    {
        foreach (var body in new[] {
            "%a: complexp = cx.make %x, %x", "%a: complex = cx.make %x, %z",
            "%a: complex = cx.mul %x, %z, evenrank", "%a: complex = cx.eq %z, %z",
            "%a: tf<21,6> = cx.real %z", "%a: complex = cx.conj %x",
            "%a: complex = cx.neg %missing", "%a: complex = cx.abs2 %z, evenrank"
        }) Assert.ThrowsExactly<TirValidationException>(() =>
            TirParser.ParseAndValidate(Prefix + body + " ret %z }"), body);
        Assert.IsTrue(TirType.Buffer(TirType.Complex).IsValid);
        Assert.IsFalse(new TirType("complex", 1).IsValid);
        Assert.ThrowsExactly<TirParseException>(() => TirParser.Parse(Prefix + "%a: complex = cx.foo %z ret %z }"));
        Assert.ThrowsExactly<TirValidationException>(() => TirParser.ParseAndValidate("func @f() -> buf<complex> { entry: ret }"));
    }
    /// <summary>Verifies replay cx2 oracle through typed interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplayCx2OracleThroughTypedInterpreter()
    {
        var rows = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "complex-oracle.tsv"));
        Assert.HasCount(172, rows);
        foreach (var row in rows)
        {
            var fields = row.Split('\t');
            var type = fields[0] == "18" ? TirType.Complex : TirType.ComplexP;
            var mode = Enum.Parse<TieMode>(fields[1]);
            var ops = new List<TirInstruction>();
            for (int i = 0; i < 4; i++)
            {
                var pair = fields[2+i].Split(':');
                var input = TernaryFloat.Finite(type.Component.FloatFormat,
                    BigInteger.Parse(pair[0], CultureInfo.InvariantCulture),
                    int.Parse(pair[1], CultureInfo.InvariantCulture));
                ops.Add(new FloatConstOp($"v{i}", type.Component, input.ToExactRational(), mode));
            }
            ops.Add(new ComplexOp("z", type, ComplexKind.Make, "v0", "v1"));
            ops.Add(new ComplexOp("w", type, ComplexKind.Make, "v2", "v3"));
            int index = 6;
            // Executes a local helper step used by the surrounding test scenario.
                        void Check(TernaryFloat v)
            {
                var actual = v.Kind switch
                {
                    FloatKind.PositiveInfinity => "+inf",
                    FloatKind.NegativeInfinity => "-inf",
                    FloatKind.Finite => FormattableString.Invariant($"{v.Significand}:{v.Exponent}"),
                    _ => "nan"
                };
                Assert.AreEqual(fields[index++], actual, row);
            }
            foreach (var kind in new[] { ComplexKind.Add, ComplexKind.Sub, ComplexKind.Mul,
                ComplexKind.Div, ComplexKind.Abs2, ComplexKind.Conj })
            {
                var result = kind == ComplexKind.Abs2 ? type.Component : type;
                var op = new ComplexOp("r", result, kind, "z",
                    kind is ComplexKind.Conj or ComplexKind.Abs2 ? null : "w",
                    kind == ComplexKind.Conj ? TieMode.EvenRank : mode);
                var program = new TirProgram("entry", result, new Dictionary<string,TirBlock>
                    { ["entry"] = new([], [..ops, op], new Return("r")) });
                var value = new TirInterpreter().Run(program);
                if (value.Complex is { } pair) { Check(pair.Real); Check(pair.Imaginary); }
                else Check(value.Float!);
            }
            Assert.AreEqual(fields.Length, index);
        }
    }
}
