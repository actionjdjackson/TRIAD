using System.Globalization;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm result display behavior and validates the documented test or verification contract.</summary>

[TestClass]
[DoNotParallelize]
public sealed class TernaryVmResultDisplayTests
{
    /// <summary>Verifies invoke behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="args">The args the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int Code, string Error) Invoke(params string[] args)
    {
        var previous = Console.Error;
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetError(output);
            int code = TernaryVmCli.MainEntry(args);
            return (code, output.ToString());
        }
        finally { Console.SetError(previous); }
    }
    /// <summary>Verifies compiled float results use decimal display and integer results stay integer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompiledFloatResultsUseDecimalDisplayAndIntegerResultsStayInteger()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vm-display-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            string source = Path.Combine(dir, "main.triad"), image = Path.Combine(dir, "main.tvm");
            foreach (var (expression, expected) in new[] {
                ("1.0 / 3.0", "0.333333333333"), ("-1.0", "-1"), ("-1.5", "-1.49999999986"), ("0.0", "0"),
                ("1.0 / 0.0", "+inf"), ("-1.0 / 0.0", "-inf"), ("0.0 / 0.0", "nan") })
            {
                File.WriteAllText(source, $"func main() -> tf<21,6> {{ return {expression}; }}");
                Assert.AreEqual(0, Invoke("compile", source, "-o", image).Code);
                Assert.AreEqual(TernaryVmResultFormat.F27, TernaryVmImageCodec.Parse(File.ReadAllText(image)).ResultFormat);
                var run = Invoke("run", image);
                Assert.AreEqual(0, run.Code, run.Error);
                StringAssert.Contains(run.Error, $"HALT result={expected} steps=");
            }
            File.WriteAllText(source, "func main() -> ti<12> { let f: tf<21,6> = 3.0; return TruncateToInt<ti<12>>(f); }");
            Assert.AreEqual(0, Invoke("compile", source, "-o", image).Code);
            var loaded = TernaryVmImageCodec.Parse(File.ReadAllText(image));
            Assert.AreEqual(2, loaded.Version);
            Assert.AreEqual(TernaryVmResultFormat.Raw, loaded.ResultFormat);
            StringAssert.Contains(Invoke("run", image).Error, "HALT result=3 steps=");
        }
        finally { CultureInfo.CurrentCulture = previousCulture; Directory.Delete(dir, true); }
    }
    /// <summary>Verifies metadata round trips and malformed metadata is rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MetadataRoundTripsAndMalformedMetadataIsRejected()
    {
        var raw = new TernaryVmAssembler().Assemble("HALT", 2);
        var image = new TernaryVmImage(raw.Words, version: 2, resultFormat: TernaryVmResultFormat.F27);
        string text = TernaryVmImageCodec.Serialize(image);
        var loaded = TernaryVmImageCodec.Parse(text);
        Assert.AreEqual(TernaryVmResultFormat.F27, loaded.ResultFormat);
        Assert.AreEqual(text, TernaryVmImageCodec.Serialize(loaded));
        foreach (var malformed in new[] {
            text.Replace("TRIADVM 2", "TRIADVM 1"),
            text.Replace("result tf<21,6>", "result tf<18,9>"),
            text.Replace("result tf<21,6>", "result raw"),
            text.Replace("result tf<21,6>", "result tf<21,6>\nresult tf<21,6>")
        }) Assert.ThrowsExactly<FormatException>(() => TernaryVmImageCodec.Parse(malformed));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new TernaryVmImage(raw.Words, resultFormat: TernaryVmResultFormat.F27));
        foreach (int version in new[] { 1, 2 })
        {
            var legacy = new TernaryVmImage(raw.Words, version: version);
            Assert.AreEqual(TernaryVmResultFormat.Raw,
                TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(legacy)).ResultFormat);
        }
    }
    /// <summary>Verifies invalid float result reports display error but traps and limits remain execution statuses behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidFloatResultReportsDisplayErrorButTrapsAndLimitsRemainExecutionStatuses()
    {
        string path = Path.Combine(Path.GetTempPath(), "vm-result-" + Guid.NewGuid().ToString("N") + ".tvm");
        try
        {
            foreach (var (assembly, code, message) in new[] {
                ("HALT", 2, "HALT result is not a canonical tf<21,6> word"),
                ("TRAP 2", 1, "TRAP TirInstructionLimit"),
                ("loop: BR loop", 1, "INSTRUCTION LIMIT") })
            {
                var raw = new TernaryVmAssembler().Assemble(assembly, 2);
                File.WriteAllText(path, TernaryVmImageCodec.Serialize(new TernaryVmImage(raw.Words,
                    version: 2, resultFormat: TernaryVmResultFormat.F27)));
                var result = Invoke("run", path, "--max-steps", "10");
                Assert.AreEqual(code, result.Code, result.Error);
                StringAssert.Contains(result.Error, message);
            }
        }
        finally { File.Delete(path); }
    }
}
