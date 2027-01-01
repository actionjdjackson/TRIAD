using System.Globalization;
using System.Numerics;
using Triad.Float;
using Triad.Language;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains format aware float behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class FormatAwareFloatTests
{
    private static readonly FloatFormat P = new(21, 6), R = new(18, 9);
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Number(TritNumber word)
    {
        BigInteger n = 0;
        for (int i = word.Width - 1; i >= 0; i--) n = n * 3 + word.GetDigit(i);
        return n;
    }
    /// <summary>Verifies packed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Packed(TernaryFloat f) => f.Exponent * BigInteger.Pow(3, f.Format.P) + f.Significand;
    /// <summary>Verifies f behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryFloat F(FloatFormat f, long n, long d = 1) => FloatRounder.Round(new(n, d), f, TieMode.EvenRank);
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="asm">The asm the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmImage Image(string asm) => TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(new TernaryVmAssembler().Assemble(asm)));
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="run">The run the scenario value supplied by this test or contract helper.</param>
        private static void Match(TernaryFloat expected, TernaryVmRunResult run)
    {
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(Packed(expected), Number(run.Result));
        var decoded = TernaryVmFloatCodec.Decode(run.Result, expected.Format == R ? 1 : 0);
        Assert.AreEqual(expected.Kind.ToString(), decoded.Kind.ToString());
        Assert.AreEqual(expected.Exponent, decoded.Exponent);
        Assert.AreEqual(expected.Significand, Number(decoded.Significand));
    }
    /// <summary>Verifies new instructions are version gated and legacy words unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NewInstructionsAreVersionGatedAndLegacyWordsUnchanged()
    {
        foreach (var function in Enum.GetValues<TernaryVmFloatFunction>().Where(f => (int)f <= 11))
        {
            bool binary = function is TernaryVmFloatFunction.Add or TernaryVmFloatFunction.Subtract or
                TernaryVmFloatFunction.Multiply or TernaryVmFloatFunction.Divide or TernaryVmFloatFunction.Compare;
            var old = new TernaryVmInstruction(TernaryVmOpcode.Float,
                function == TernaryVmFloatFunction.Check ? 0 : 1, 2, binary ? 3 : 0, FloatFunction: function);
            var legacy = TernaryVmInstructionCodec.Encode(old);
            var range = old with { FloatFormatId = 1 };
            var encoded = TernaryVmInstructionCodec.Encode(range);
            Assert.AreEqual(legacy.ToString()[..14] + "+" + legacy.ToString()[15..], encoded.ToString());
            Assert.AreEqual(old, TernaryVmInstructionCodec.Decode(legacy, 4));
            Assert.AreEqual(range, TernaryVmInstructionCodec.Decode(encoded, 4));
            foreach (int version in new[] { 1, 2, 3 })
                Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(encoded, version));
            if (function != TernaryVmFloatFunction.ConvertFormat)
                Assert.AreEqual(old, TernaryVmInstructionCodec.Decode(legacy, 2));
            else Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(legacy, 3));
            string reserved = encoded.ToString()[..14] + "-" + encoded.ToString()[15..];
            Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(TritNumber.Parse(reserved), 4));
        }
        Assert.AreEqual(2, new TernaryVmAssembler().Assemble("FLI r0, 1, EvenRank\nHALT").Version);
        Assert.AreEqual(4, Image("FLI.R r0, 1, EvenRank\nHALT").Version);
        Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble("FADD.R r0, r1, r2, EvenRank", 3));
        Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble("FCVT r0, r1, EvenRank", 3));
    }
    /// <summary>Verifies range canonical words and boundaries match reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RangeCanonicalWordsAndBoundariesMatchReference()
    {
        foreach (var f in new[] { P, R })
        foreach (var value in new[] { F(f, 0), F(f, 1, 3), F(f, -1), TernaryFloat.Finite(f, 1, f.Emin),
            TernaryFloat.Finite(f, -f.H, f.Emax), TernaryFloat.PositiveInfinity(f), TernaryFloat.NegativeInfinity(f), TernaryFloat.NaN(f) })
        {
            int id = f == R ? 1 : 0;
            var word = TernaryVmFloatCodec.EncodeReference(value);
            Assert.AreEqual(Packed(value), Number(word));
            var decoded = TernaryVmFloatCodec.Decode(word, id);
            Assert.AreEqual(word, TernaryVmFloatCodec.Encode(decoded, id));
            Assert.AreEqual(value.Significand, Number(decoded.Significand));
            Assert.AreEqual(value.Exponent, decoded.Exponent);
        }
        Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmFloatCodec.Decode(TritNumber.Parse(new string('0', 27)), 1));
        Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmFloatCodec.Decode(TritNumber.Parse(new string('+', 9) + new string('0', 17) + "+"), 1));
    }
    /// <summary>Verifies range arithmetic matches reference with both tie policies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RangeArithmeticMatchesReferenceWithBothTiePolicies()
    {
        var values = new[] { F(R, 0), F(R, 1, 3), F(R, -7, 2), F(R, 2), TernaryFloat.NaN(R),
            TernaryFloat.PositiveInfinity(R), TernaryFloat.NegativeInfinity(R) };
        foreach (var a in values) foreach (var b in values)
        foreach (var mode in Enum.GetValues<TieMode>())
        foreach (string op in new[] { "FADD", "FSUB", "FMUL", "FDIV" })
        {
            var expected = op switch
            {
                "FADD" => FloatArithmetic.Add(a, b, mode), "FSUB" => FloatArithmetic.Subtract(a, b, mode),
                "FMUL" => FloatArithmetic.Multiply(a, b, mode), _ => FloatArithmetic.Divide(a, b, mode)
            };
            Match(expected, new TernaryVmMachine(Image($"LI r1, {Packed(a)}\nLI r2, {Packed(b)}\n{op}.R r0, r1, r2, {mode}\nHALT")).Run(1000));
        }
    }
    /// <summary>Verifies range arithmetic overflow and gradual underflow match reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RangeArithmeticOverflowAndGradualUnderflowMatchReference()
    {
        var max = TernaryFloat.Finite(R, R.H, R.Emax);
        var tiny = TernaryFloat.Finite(R, 1, R.Emin);
        var two = F(R, 2);
        foreach (var mode in Enum.GetValues<TieMode>())
        {
            Match(FloatArithmetic.Multiply(max, two, mode), new TernaryVmMachine(Image($"LI r1, {Packed(max)}\nLI r2, {Packed(two)}\nFMUL.R r0, r1, r2, {mode}\nHALT")).Run(1000));
            Match(FloatArithmetic.Divide(tiny, two, mode), new TernaryVmMachine(Image($"LI r1, {Packed(tiny)}\nLI r2, {Packed(two)}\nFDIV.R r0, r1, r2, {mode}\nHALT")).Run(1000));
        }
    }
    /// <summary>Verifies explicit conversions match rational reference in both directions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitConversionsMatchRationalReferenceInBothDirections()
    {
        foreach (var (source, target) in new[] { (P, R), (R, P) })
        foreach (var v in new[] { F(source, 0), F(source, 1, 3), F(source, -7, 2),
            TernaryFloat.Finite(source, source.H, 500 > source.Emax ? source.Emax : 500),
            TernaryFloat.Finite(source, 1, source.Emin), TernaryFloat.NaN(source),
            TernaryFloat.PositiveInfinity(source), TernaryFloat.NegativeInfinity(source) })
        foreach (var mode in Enum.GetValues<TieMode>())
        {
            var expected = v.Kind switch
            {
                FloatKind.NaN => TernaryFloat.NaN(target), FloatKind.PositiveInfinity => TernaryFloat.PositiveInfinity(target),
                FloatKind.NegativeInfinity => TernaryFloat.NegativeInfinity(target),
                _ => FloatRounder.Round(v.ToExactRational(), target, mode)
            };
            Match(expected, new TernaryVmMachine(Image($"LI r0, {Packed(v)}\nFCVT{(target == R ? ".R" : "")} r0, r0, {mode}\nHALT")).Run(1000));
        }
    }
    /// <summary>Verifies range entry accepts exact maximum and subnormal rejects out of range before output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RangeEntryAcceptsExactMaximumAndSubnormalRejectsOutOfRangeBeforeOutput()
    {
        var p = TirParser.ParseAndValidate("func @f(%x: tf<18,9>) -> tf<18,9> {entry: print %x ret %x}");
        var image = TernaryVmBackend.Compile(p, typedEntry: true).Image;
        var max = R.H * BigInteger.Pow(3, R.Emax - R.P + 1);
        var tinyDenominator = BigInteger.Pow(3, -R.Emin + R.P - 1);
        const int places = 4750;
        string tiny = "0." + (BigInteger.Pow(10, places) / tinyDenominator).ToString(CultureInfo.InvariantCulture).PadLeft(places, '0');
        foreach (var (token, value) in new[] {
            (max.ToString(CultureInfo.InvariantCulture), TernaryFloat.Finite(R, R.H, R.Emax)),
            (tiny, TernaryFloat.Finite(R, 1, R.Emin)),
            ("0." + new string('0', places - 1) + "1", F(R, 0)) })
        {
            using var input = new StringReader("1\n" + token + "\n");
            using var output = new StringWriter(CultureInfo.InvariantCulture);
            Match(value, new TernaryVmMachine(image, input, output).Run(100_000));
            Assert.AreEqual(FloatDisplay.Decimal(value) + Environment.NewLine, output.ToString());
        }
        foreach (var n in new[] { max + 1, -max - 1 })
        {
            using var input = new StringReader("1\n" + n.ToString(CultureInfo.InvariantCulture) + "\n");
            using var output = new StringWriter(CultureInfo.InvariantCulture);
            var run = new TernaryVmMachine(image, input, output).Run(100_000);
            Assert.AreEqual(TernaryVmStopReason.Exited, run.StopReason);
            Assert.AreEqual((long?)14, run.Snapshot.ExitCode);
            Assert.AreEqual("", output.ToString());
        }
    }
    /// <summary>Verifies range comparisons classification and integer conversions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RangeComparisonsClassificationAndIntegerConversions()
    {
        var p = TriadCompiler.Compile("""
            func main(a: float, b: float, n: ti<27>) -> ti<27> {
                print(a < b); print(IsNaN(a)); print(IsFinite(a));
                print(tf<18,9>(n)); return TruncateToInt<ti<27>>(b);
            }
            """).Validated;
        var image = TernaryVmBackend.Compile(p, typedEntry: true).Image;
        foreach (string[] tokens in new string[][] { ["1", "2", "7"], ["nan", "-3.75", "-42"], ["+inf", "0", "0"] })
        {
            using var expectedOutput = new StringWriter(CultureInfo.InvariantCulture);
            var expected = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, tokens), output: expectedOutput);
            using var input = new StringReader("3\n" + string.Join("\n", tokens) + "\n");
            using var output = new StringWriter(CultureInfo.InvariantCulture);
            var run = new TernaryVmMachine(image, input, output).Run(100_000);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual(expected.Number, Number(run.Result));
            Assert.AreEqual(expectedOutput.ToString(), output.ToString());
        }
    }
    /// <summary>Verifies mixed typed entry compiles both formats and conversion in one image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedTypedEntryCompilesBothFormatsAndConversionInOneImage()
    {
        var p = TirParser.ParseAndValidate("func @f(%a: tf<21,6>, %b: tf<18,9>) -> tf<18,9> {entry: %x: tf<18,9> = fconvert %a, evenrank %r: tf<18,9> = fadd %x, %b, evenrank print %a print %r ret %r}");
        var compiled = TernaryVmBackend.Compile(p, typedEntry: true);
        Assert.AreEqual(4, compiled.Image.Version);
        Assert.AreEqual(TernaryVmResultFormat.F27Range, compiled.Image.ResultFormat);
        StringAssert.Contains(compiled.Assembly, "FCVT.R");
        StringAssert.Contains(compiled.Assembly, "FADD.R");
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(compiled.Image));
        foreach (string[] args in new string[][] { ["1", "2"], ["1.5", "-0.125"], ["nan", "+inf"] })
        {
            using var expectedOutput = new StringWriter(CultureInfo.InvariantCulture);
            var expected = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, args), output: expectedOutput);
            using var input = new StringReader("2\n" + string.Join("\n", args) + "\n");
            using var output = new StringWriter(CultureInfo.InvariantCulture);
            Match(expected.Float!, new TernaryVmMachine(image, input, output).Run(100_000));
            Assert.AreEqual(expectedOutput.ToString(), output.ToString());
        }
    }
    /// <summary>Verifies range arrays and canonical default cells match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void RangeArraysAndCanonicalDefaultCellsMatchInterpreter(string profile)
    {
        var p = TriadCompiler.Compile("""
            func main(a: [float], b: [tf<21,6>]) -> float {
                var copy: [float] = a;
                copy[0] = 2.0;
                print(a); print(copy); print(b);
                return copy[0] + a[0];
            }
            """).Validated;
        var compiled = TernaryVmBackend.Compile(p, typedEntry: true, managedMemory: profile == "managed",
            ownershipSlots: profile == "owned", optimizeOwnership: profile == "optimized", compactBuffer: profile is "compact" or "packed");
        Assert.AreEqual(4, compiled.Image.Version);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(compiled.Image));
        foreach (string[] tokens in new string[][] { ["[1,0,3]", "[1,2]"], ["[1.5,\"nan\",\"+inf\"]", "[]"] })
        {
            using var expectedOutput = new StringWriter(CultureInfo.InvariantCulture);
            var expected = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, tokens), output: expectedOutput);
            using var reader = new StringReader("2\n" + string.Join("\n", tokens) + "\n");
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            var machine = new TernaryVmMachine(image, reader, writer, usePackedAllocator: profile == "packed");
            Match(expected.Float!, machine.Run(500_000));
            Assert.AreEqual(expectedOutput.ToString(), writer.ToString());
        }
        var alloc = TirParser.ParseAndValidate("func @f() -> tf<18,9> {entry: %n: ti<12> = const 2 %i: ti<12> = const 1 %b: buf<tf<18,9>> = mem.alloc %n %r: tf<18,9> = mem.load %b, %i ret %r}");
        var zeroImage = TernaryVmBackend.Compile(alloc, managedMemory: profile == "managed", ownershipSlots: profile == "owned",
            optimizeOwnership: profile == "optimized", compactBuffer: profile is "compact" or "packed").Image;
        Match(F(R, 0), new TernaryVmMachine(zeroImage, usePackedAllocator: profile == "packed").Run(100_000));
    }
}
