using System.Globalization;
using System.Numerics;
using Triad.Float;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains typed entry behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TypedEntryTests
{
    private const long Max = 3_812_798_742_493;
    private static readonly FloatFormat F = new(21, 6);
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Parse(string text) => TirParser.ParseAndValidate(text);
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmImage Image(ValidatedProgram p) =>
        TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(TernaryVmBackend.Compile(p, typedEntry: true).Image));
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Number(Triad.TernaryAlu.TritNumber word)
    {
        BigInteger n = 0;
        for (int i = word.Width - 1; i >= 0; i--) n = n * 3 + word.GetDigit(i);
        return n;
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="payload">The payload the scenario value supplied by this test or contract helper.</param>
    /// <param name="printed">The printed the value produced by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmRunResult Run(TernaryVmImage image, string payload, out string printed)
    {
        using var input = new StringReader(payload);
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        var result = new TernaryVmMachine(image, input, output).Run(100_000);
        printed = output.ToString();
        return result;
    }
    /// <summary>Verifies exit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="payload">The payload the scenario value supplied by this test or contract helper.</param>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
        private static void Exit(TernaryVmImage image, string payload, int status)
    {
        var result = Run(image, payload, out string printed);
        Assert.AreEqual(TernaryVmStopReason.Exited, result.StopReason);
        Assert.AreEqual((long?)status, result.Snapshot.ExitCode);
        Assert.AreEqual("", printed);
        Assert.AreEqual(4096, result.Snapshot.StackPointer);
    }
    /// <summary>Verifies match float behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
        private static void MatchFloat(TernaryFloat expected, TernaryVmRunResult result)
    {
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        var actual = TernaryVmFloatCodec.Decode(result.Result);
        Assert.AreEqual(expected.Kind.ToString(), actual.Kind.ToString());
        Assert.AreEqual(expected.Exponent, actual.Exponent);
        Assert.AreEqual(expected.Significand, Number(actual.Significand));
        Assert.AreEqual(27, result.Result.Width);
    }
    /// <summary>Verifies all integer widths accept endpoints and reject adjacent values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllIntegerWidthsAcceptEndpointsAndRejectAdjacentValues()
    {
        for (int width = 1; width <= 27; width++)
        {
            var p = Parse($"func @f(%x: ti<{width}>) -> ti<{width}> {{entry: ret %x}}");
            var image = Image(p);
            string before = TernaryVmImageCodec.Serialize(image);
            long max = (long)((BigInteger.Pow(3, width) - 1) / 2);
            foreach (long value in new[] { -max, 0, max })
            {
                var result = Run(image, FormattableString.Invariant($"1\n{value}\n"), out _);
                Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
                Assert.AreEqual(new BigInteger(value), Number(result.Result));
            }
            Exit(image, FormattableString.Invariant($"1\n{max + 1}\n"), 14);
            Exit(image, FormattableString.Invariant($"1\n{-max - 1}\n"), 14);
            Assert.AreEqual(before, TernaryVmImageCodec.Serialize(image));
        }
    }
    /// <summary>Verifies full word addition distinguishes input range from arithmetic overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullWordAdditionDistinguishesInputRangeFromArithmeticOverflow()
    {
        var image = Image(Parse("func @f(%a: ti<27>, %b: ti<27>) -> ti<27> {entry: print %a %r: ti<27> = tadd.checked %a, %b ret %r}"));
        foreach ((long a, long b, long expected) in new[] { (Max, -Max, 0L), (Max - 1, 1L, Max), (-Max + 1, -1L, -Max) })
        {
            var result = Run(image, FormattableString.Invariant($"2\n{a}\n{b}\n"), out string printed);
            Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
            Assert.AreEqual(new BigInteger(expected), Number(result.Result));
            Assert.AreEqual(a.ToString(CultureInfo.InvariantCulture) + Environment.NewLine, printed);
        }
        foreach ((long a, long b) in new[] { (Max, 1L), (-Max, -1L) })
        {
            var result = Run(image, FormattableString.Invariant($"2\n{a}\n{b}\n"), out string printed);
            Assert.AreEqual(TernaryVmStopReason.Trapped, result.StopReason);
            Assert.AreEqual((TernaryVmTrap?)TernaryVmTrap.ArithmeticOverflow, result.Snapshot.Trap);
            Assert.AreEqual(a.ToString(CultureInfo.InvariantCulture) + Environment.NewLine, printed);
        }
        Exit(image, FormattableString.Invariant($"2\n0\n{Max + 1}\n"), 14);
        Exit(image, "2\n0\n999999999999999999999999999999999999\n", 14);
    }
    /// <summary>Verifies exact float payload matches logical entry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="token">The token the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("1.5")][DataRow("-0.125")][DataRow("0")][DataRow("-0.0")]
    [DataRow("nan")][DataRow("+inf")][DataRow("-inf")]
    [DataRow("5230176602.5")][DataRow("0.333333333333333333333333333333")]
    public void ExactFloatPayloadMatchesLogicalEntry(string token)
    {
        var p = Parse("func @f(%x: tf<21,6>) -> tf<21,6> {entry: ret %x}");
        var expected = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, [token]));
        var image = Image(p);
        Assert.AreEqual(TernaryVmResultFormat.F27, image.ResultFormat);
        MatchFloat(expected.Float!, Run(image, "1\n" + token + "\n", out _));
    }
    /// <summary>Verifies exact float boundaries and subnormal payloads behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactFloatBoundariesAndSubnormalPayloads()
    {
        var image = Image(Parse("func @f(%x: tf<21,6>) -> tf<21,6> {entry: ret %x}"));
        var max = F.H * BigInteger.Pow(3, 343);
        MatchFloat(TernaryFloat.Finite(F, F.H, F.Emax), Run(image, $"1\n{max}\n", out _));
        Exit(image, $"1\n{max + 1}\n", 14);
        Exit(image, $"1\n{-max - 1}\n", 14);
        // At 220 decimal places the error is far below a quarter of a
        // minimum F27 subnormal (3^-384). Truncate that rational toward zero.
        var digits = (BigInteger.Pow(10, 220) / BigInteger.Pow(3, 384)).ToString(CultureInfo.InvariantCulture).PadLeft(220, '0');
        MatchFloat(TernaryFloat.Finite(F, 1, F.Emin), Run(image, "1\n0." + digits + "\n", out _));
        MatchFloat(TernaryFloat.Finite(F, 0, F.Emin), Run(image, "1\n0." + new string('0', 219) + "1\n", out _));
    }
    /// <summary>Verifies native float arithmetic on same image matches interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NativeFloatArithmeticOnSameImageMatchesInterpreter()
    {
        var p = Parse("func @f(%a: tf<21,6>, %b: tf<21,6>) -> tf<21,6> {entry: %r: tf<21,6> = fadd %a, %b, evenrank ret %r}");
        var artifact = TernaryVmBackend.Compile(p, typedEntry: true);
        StringAssert.Contains(artifact.Assembly, "FADD");
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        var before = TernaryVmImageCodec.Serialize(image);
        foreach (string[] tokens in new string[][] { ["1.5", "2.25"], ["-0.125", "0.125"], ["+inf", "-inf"], ["nan", "1"], ["0.333333333333333", "0.666666666666667"] })
        {
            var expected = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, tokens));
            MatchFloat(expected.Float!, Run(image, "2\n" + string.Join("\n", tokens) + "\n", out _));
        }
        Assert.AreEqual(before, TernaryVmImageCodec.Serialize(image));
    }
    /// <summary>Verifies mixed signature has no four argument cap and rejects unused values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedSignatureHasNoFourArgumentCapAndRejectsUnusedValues()
    {
        var p = TriadCompiler.Compile("func main(a: ti<27>, b: trit, c: bool, d: tf<21,6>, e: ti<27>, f: bool) -> ti<27> { print(c); print(d); return a - e; }").Validated;
        var image = Image(p);
        var result = Run(image, "6\r\n3000000000000\r\n-1\r\ntrue\r\n1.5\r\n2999999999999\r\nfalse", out string printed);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(BigInteger.One, Number(result.Result));
        Assert.AreEqual("true" + Environment.NewLine +
            FloatDisplay.Decimal(FloatEntryConversion.FromRational(F, new Rational(3, 2))) + Environment.NewLine, printed);
        Exit(image, "6\n3\n-1\ntrue\n1.5\n2\n1\n", 16);
        Exit(image, "6\n3\n2\ntrue\n1.5\n2\nfalse\n", 14);
        Exit(image, "6\n3\n-1\ntrue\n1e3\n2\nfalse\n", 16);
        Exit(image, "5\n3\n-1\ntrue\n1.5\n2\n", 15);
        Exit(image, "6\n3\n-1\ntrue\n1.5\n2\n", 16);
    }
    /// <summary>Verifies strict grammar and bounded monitor reject before program output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StrictGrammarAndBoundedMonitorRejectBeforeProgramOutput()
    {
        var image = Image(Parse("func @f(%x: tf<21,6>) -> tf<21,6> {entry: print %x ret %x}"));
        foreach (string token in new[] { "", " 1", "1 ", "1e3", "NaN", "inf", "1.2.3", "+", "１", "1,5" })
            Exit(image, "1\n" + token + "\n", 16);
        Exit(image, "1\n" + new string('1', TernaryVmTypedEntry.MaxNumericTokenChars + 1) + "\n", 17);
        Exit(image, new string('1', TernaryVmTypedEntry.MaxNumericTokenChars + 1) + "\n", 17);
        Exit(image, "0\n", 15);
        Exit(image, "999999999999999999999999999\n", 15);
    }
    /// <summary>Verifies unsupported profiles stay fail closed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedProfilesStayFailClosed()
    {
        foreach (string type in new[] { "ti<28>", "tf<20,7>", "tf<2,2>", "buf<ti<28>>", "buf<tf<20,7>>", "buf<string>" })
        {
            var p = Parse($"func @f(%x: {type}) -> void {{entry: ret}}");
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, typedEntry: true)).Message, "UnsupportedEntryTarget");
        }
        var wide = Parse("func @f(%x: ti<27>) -> ti<27> {entry: ret %x}");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(wide, monitorEntry: true));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(wide, monitorEntry: true, typedEntry: true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(wide));
    }
    /// <summary>Verifies cli compiles and executes typed arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CliCompilesAndExecutesTypedArguments()
    {
        string dir = Path.Combine(Path.GetTempPath(), "triad-typed-entry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string source = Path.Combine(dir, "f.triad"), image = Path.Combine(dir, "f.tvm");
            File.WriteAllText(source, "func main(x: ti<27>) -> ti<27> { return x; }");
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", image, "--typed-entry"]));
            string before = File.ReadAllText(image);
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", image, "--", "3812798742493"]));
            Assert.AreEqual(1, TernaryVmCli.MainEntry(["run", image, "--", "3812798742494"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["run", image, "--", "1\n2"]));
            Assert.AreEqual(before, File.ReadAllText(image));
        }
        finally { Directory.Delete(dir, true); }
    }
}
