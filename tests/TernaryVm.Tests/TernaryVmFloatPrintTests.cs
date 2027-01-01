using System.Globalization;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm float print behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmFloatPrintTests
{
    /// <summary>Verifies float and integer output match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatAndIntegerOutputMatchInterpreter()
    {
        var p = TriadCompiler.Compile("""
            // Float output, with mixed numeric types.
            func main() -> tf<21,6> {
                let x: tf<21,6> = 1.0 / /* divisor */ 3.0;
                let z: tf<21,6> = 0.0;
                let one: tf<21,6> = 1.0;
                /* Ignore tokens: // " } 
                   and a second line. */
                print(x); print(-one); print(z);
                print(one / z); print(-one / z); print(z / z);
                let n: ti<12> = 7; print(n); // ordinary integer
                return x;
            }
            """);
        Assert.IsFalse(p.TirText.Contains("text.format", StringComparison.Ordinal));
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        using var actual = new StringWriter(CultureInfo.InvariantCulture);
        _ = new TirInterpreter().Run(p.Validated, output: expected);
        var artifact = TernaryVmBackend.Compile(p.Validated);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        Assert.AreEqual(2, image.Version);
        var run = new TernaryVmMachine(image, output: actual).Run(100000);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        CollectionAssert.AreEqual(new[] {"0.333333333333", "-1", "0", "+inf", "-inf", "nan", "7"},
            actual.ToString().Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries));
        Assert.AreEqual("0.333333333333", TernaryVmFloatCodec.FormatDecimal(run.Result));
    }
    /// <summary>Verifies invalid float word traps without output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidFloatWordTrapsWithoutOutput()
    {
        var image = new TernaryVmAssembler().Assemble("SYS 4\nHALT");
        Assert.AreEqual(2, image.Version);
        using var output = new StringWriter();
        var run = new TernaryVmMachine(image, output: output).Run(10);
        Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, run.Snapshot.Trap);
        Assert.AreEqual(0, run.Snapshot.ProgramCounter);
        Assert.AreEqual("", output.ToString());
    }
    /// <summary>Verifies block comments preserve lines and literal text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BlockCommentsPreserveLinesAndLiteralText()
    {
        var p = TriadCompiler.Compile("""
            func main() -> string {
                /* comment */
                return "// /* literal */"
            }
            """);
        Assert.AreEqual("// /* literal */", new TirInterpreter().Run(p.Validated).Text);
        var error = Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(
            "func main() -> ti<12> {\n/* first\nsecond */\n$\n}", "comments.triad"));
        StringAssert.Contains(error.Message, "comments.triad(4,1)");
        error = Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(
            "func main() -> void {\n  /* never closed", "comments.triad"));
        StringAssert.Contains(error.Message, "comments.triad(2,3): Unterminated block comment.");
    }
}
