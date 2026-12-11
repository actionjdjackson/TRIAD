using System.Numerics;
using Triad.Float;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;

[TestClass]
public sealed class TernaryVmFloatBackendTests
{
    private static readonly TirType F = TirType.Tf(21, 6);
    private static FloatConstOp Constant(string name, long n, long d = 1) => new(name, F, new(n, d), TieMode.EvenRank);
    private static ValidatedProgram Program(TirType result, params TirInstruction[] ops) =>
        TirValidator.Validate(new TirProgram("entry", result, new Dictionary<string, TirBlock>
        { ["entry"] = new([], ops, new Return(ops[^1].Dest!)) }));

    private static TernaryVmArtifact Compare(ValidatedProgram program, long budget = 1000)
    {
        TirValue? expected = null;
        TernaryVmTrap? trap = null;
        try { expected = new TirInterpreter().Run(program, budget); }
        catch (InvalidFloatConversionException) { trap = TernaryVmTrap.InvalidFloatConversion; }
        catch (OverflowException) { trap = TernaryVmTrap.ArithmeticOverflow; }
        catch (ExecutionLimitExceededException) { trap = TernaryVmTrap.TirInstructionLimit; }
        var artifact = TernaryVmBackend.Compile(program, budget);
        Assert.AreEqual(2, artifact.Image.Version);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        var actual = new TernaryVmMachine(image).Run(200_000);
        Assert.AreEqual(trap, actual.Snapshot.Trap);
        Assert.AreEqual(trap is null ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, actual.StopReason);
        if (trap is null)
        {
            if (expected!.Value.Type.IsFloat)
            {
                var f = TernaryVmFloatCodec.Decode(actual.Result);
                Assert.AreEqual(expected.Value.Float!.Kind.ToString(), f.Kind.ToString());
                Assert.AreEqual(expected.Value.Float.Exponent, f.Exponent);
                Assert.AreEqual(expected.Value.Float.Significand, Number(f.Significand));
            }
            else Assert.AreEqual(expected.Value.Number, Number(actual.Result));
            Assert.AreEqual(4096, actual.Snapshot.StackPointer);
        }
        return artifact;
    }

    private static BigInteger Number(Triad.TernaryAlu.TritNumber n)
    {
        BigInteger v = 0;
        for (int i = n.Width - 1; i >= 0; i--) v = v * 3 + n.GetDigit(i);
        return v;
    }

    [TestMethod]
    public void ArithmeticPredicatesAndClassesMatchInterpreter()
    {
        TirInstruction Value(string name, int index) => index switch
        {
            0 => Constant(name, 0), 1 => Constant(name, 1, 3), 2 => Constant(name, -7, 2),
            3 => new FloatSpecialOp(name, F, FloatKind.NaN),
            4 => new FloatSpecialOp(name, F, FloatKind.PositiveInfinity),
            _ => new FloatSpecialOp(name, F, FloatKind.NegativeInfinity)
        };
        for (int a = 0; a < 6; a++)
        {
            Compare(Program(F, Value("r", a)));
            foreach (var c in Enum.GetValues<FloatClass>())
                Compare(Program(TirType.Bool, Value("a", a), new FloatClassOp("r", c, "a")));
            for (int b = 0; b < 6; b++)
            {
                foreach (var mode in Enum.GetValues<TieMode>())
                foreach (var op in Enum.GetValues<FloatBinaryKind>())
                    Compare(Program(F, Value("a", a), Value("b", b), new FloatBinaryOp("r", F, op, "a", "b", mode)));
                foreach (var p in Enum.GetValues<FloatPredicate>())
                    Compare(Program(TirType.Bool, Value("a", a), Value("b", b), new FloatCompareOp("r", p, "a", "b")));
            }
        }
    }

    [TestMethod]
    public void ConversionsRoundingAndNarrowOverflowMatchInterpreter()
    {
        foreach (var mode in Enum.GetValues<TieMode>())
        foreach (long n in new long[] { -3_812_798_742_493, -5_230_176_602, -1, 0, 1, 5_230_176_602, 3_812_798_742_493 })
            Compare(Program(F, new ConstOp("i", TirValue.Create(TirType.Ti(27), n)),
                new FloatConvertOp("r", F, FloatConversion.FromInteger, "i", mode)));
        foreach (int width in new[] { 1, 12, 27 })
        foreach (long n in new long[] { -8_000_000_000_000, -7, 0, 7, 8_000_000_000_000 })
            Compare(Program(TirType.Ti(width), Constant("a", n, 2),
                new FloatConvertOp("r", TirType.Ti(width), FloatConversion.ToInteger, "a", TieMode.TowardZero)));
        foreach (var kind in new[] { FloatKind.NaN, FloatKind.PositiveInfinity, FloatKind.NegativeInfinity })
            Compare(Program(TirType.Ti(27), new FloatSpecialOp("a", F, kind),
                new FloatConvertOp("r", TirType.Ti(27), FloatConversion.ToInteger, "a", TieMode.TowardZero)));
        Compare(Program(F, Constant("a", 1, 3), new FloatConvertOp("r", F, FloatConversion.Format, "a", TieMode.TowardZero)));
        foreach (var mode in Enum.GetValues<TieMode>())
            Compare(Program(F, new FloatConstOp("r", F, new(10_460_353_205, 2), mode)));
    }

    [TestMethod]
    public void SourceLoopsBranchesAndBudgetMatchInterpreter()
    {
        const string source = """
            func main() -> tf<21,6> {
                var a: tf<21,6> = 1.0 / 3.0;
                var b: tf<21,6> = 2.0 / 3.0;
                for (var i: ti<12> = 0; i < 12; i++) {
                    let old: tf<21,6> = a;
                    a = b;
                    b = old + 1.0;
                }
                if a > b { return a; }
                return b;
            }
            """;
        var program = TriadCompiler.Compile(source).Validated;
        Compare(program);
        Compare(program, 15);
        for (int c = -1; c <= 1; c++)
            Compare(Program(F, new ConstOp("c", TirValue.Create(TirType.Trit, c)),
                Constant("a", 1, 3), Constant("b", 0), new FloatSpecialOp("n", F, FloatKind.NaN),
                new Select3Op("r", F, "c", "a", "b", "n")));
    }

    [TestMethod]
    public void BoundaryConstantsSubnormalsAndArithmeticMatchInterpreter()
    {
        var format = F.FloatFormat;
        Rational[] values = [
            new(1, BigInteger.Pow(3, 384)), // Minimum subnormal.
            new(1, 2 * BigInteger.Pow(3, 384)), // Tie at underflow to zero.
            new(format.L, BigInteger.Pow(3, 384)), // Minimum normal.
            new(format.H * BigInteger.Pow(3, 343), 1), // Maximum finite.
            new(BigInteger.Pow(3, 365), 1) // Overflow to infinity.
        ];
        foreach (var value in values)
        foreach (var mode in Enum.GetValues<TieMode>())
        {
            var a = new FloatConstOp("a", F, value, mode);
            Compare(Program(F, a));
            Compare(Program(F, a, Constant("two", 2),
                new FloatBinaryOp("r", F, FloatBinaryKind.Multiply, "a", "two", mode)));
            Compare(Program(TirType.Bool, a, new FloatClassOp("r", FloatClass.Subnormal, "a")));
        }
        var source = TriadCompiler.Compile("""
            @rounding(evenRank)
            func main() -> ti<12> {
                let third: tf<21,6> = 1.0 / 3.0;
                return TruncateToInt<ti<12>>(third + third + third);
            }
            """).Validated;
        Compare(source);
    }

    [TestMethod]
    public void OtherFormatsAreRejectedIncludingConversionInputs()
    {
        var other = TirType.Tf(18, 9);
        var program = Program(TirType.Ti(12), new FloatConstOp("f", other, new(1, 3), TieMode.EvenRank),
            new FloatConvertOp("r", TirType.Ti(12), FloatConversion.ToInteger, "f", TieMode.TowardZero));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program));
    }
}
