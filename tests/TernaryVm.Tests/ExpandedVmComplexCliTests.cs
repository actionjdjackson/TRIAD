using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex cli behavior and validates the documented test or verification contract.</summary>

[TestClass]
[DoNotParallelize]
public sealed class ExpandedVmComplexCliTests
{
    /// <summary>Verifies compiles and runs complex array source and tir with explicit identity capability behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CompilesAndRunsComplexArraySourceAndTirWithExplicitIdentityCapability()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vm-cx6e2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var saved = Console.Error;
        using var diagnostics = new StringWriter();
        try
        {
            Console.SetError(diagnostics);
            string input = Path.Combine(dir, "pairs.triad");
            string tir = Path.Combine(dir, "pairs.tir");
            string output = Path.Combine(dir, "pairs.tvm");
            foreach (string type in new[] { "complex", "complexp" })
            {
                string source = $"var a: [{type}] = [3 + 4i, 1 - 2i]; a.push(5 + 6i); return a.pop() - a[0]";
                File.WriteAllText(input, source);
                File.WriteAllText(tir, Triad.Language.TriadCompiler.Compile(source).TirText);
                foreach (string path in new[] { input, tir })
                {
                    File.WriteAllText(output, "unchanged");
                    Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", path, "-o", output, "--expanded-v6"]));
                    Assert.AreEqual("unchanged", File.ReadAllText(output));
                    Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", path, "-o", output, "--expanded-v5", "--string-array-identities"]));
                    Assert.AreEqual("unchanged", File.ReadAllText(output));
                    Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", path, "-o", output, "--expanded-v6", "--string-array-identities"]));
                    Assert.AreEqual(6, TernaryVmImageCodec.Parse(File.ReadAllText(output)).Version);
                    Assert.AreNotEqual(0, TernaryVmCli.MainEntry(["run", output]));
                    diagnostics.GetStringBuilder().Clear();
                    Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", output, "--string-array-identities"]));
                    StringAssert.Contains(diagnostics.ToString(), "HALT result=2 + 2i steps=");
                }
            }
        }
        finally { Console.SetError(saved); Directory.Delete(dir, true); }
    }
    /// <summary>Verifies complex metadata round trips and strictly checks both words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ComplexMetadataRoundTripsAndStrictlyChecksBothWords()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vm-complex-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var saved = Console.Error;
        try
        {
            string sourcePath = Path.Combine(dir, "pair.asm");
            string imagePath = Path.Combine(dir, "pair.tvm");
            foreach (var (format, suffix, metadata) in new[] {
                (TernaryVmResultFormat.ComplexP, "", "complexp"),
                (TernaryVmResultFormat.Complex, ".R", "complex")
            })
            {
                File.WriteAllText(sourcePath, $"FLI{suffix} r0, 2, EvenRank\nFLI{suffix} r1, 3, EvenRank\nCCONJ{suffix} r0, r0\nHALT");
                Assert.AreEqual(0, TernaryVmCli.MainEntry(["assemble", sourcePath, "-o", imagePath, "--image-version", "6"]));
                var raw = TernaryVmImageCodec.Parse(File.ReadAllText(imagePath));
                Assert.AreEqual(6, raw.Version);
                Assert.AreEqual(TernaryVmResultFormat.Raw, raw.ResultFormat);
                string text = TernaryVmImageCodec.Serialize(new TernaryVmImage(raw.Words, version: 6, resultFormat: format));
                StringAssert.Contains(text, "result " + metadata);
                var parsed = TernaryVmImageCodec.Parse(text);
                Assert.AreEqual(format, parsed.ResultFormat);
                Assert.AreEqual(text, TernaryVmImageCodec.Serialize(parsed));
                for (int i = 1; i <= 5; i++)
                {
                    int v = i;
                    Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new TernaryVmImage(raw.Words, version: v, resultFormat: format));
                    Assert.ThrowsExactly<FormatException>(() => TernaryVmImageCodec.Parse(text.Replace("TRIADVM 6", $"TRIADVM {v}")));
                }
                File.WriteAllText(imagePath, text);
                using var diagnostics = new StringWriter();
                Console.SetError(diagnostics);
                Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", imagePath]));
                StringAssert.Contains(diagnostics.ToString(), "HALT result=2 - 3i steps=");

                // Scalar metadata must not read the unrelated (invalid float) second word.
                var invalid = new TernaryVmAssembler().Assemble($"FLI{suffix} r0, 2, EvenRank\nHALT", 6);
                var scalar = suffix == "" ? TernaryVmResultFormat.F27 : TernaryVmResultFormat.F27Range;
                File.WriteAllText(imagePath, TernaryVmImageCodec.Serialize(new TernaryVmImage(invalid.Words, version: 6, resultFormat: scalar)));
                diagnostics.GetStringBuilder().Clear();
                Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", imagePath]));
                StringAssert.Contains(diagnostics.ToString(), "HALT result=2 steps=");

                File.WriteAllText(imagePath, TernaryVmImageCodec.Serialize(new TernaryVmImage(invalid.Words, version: 6, resultFormat: format)));
                diagnostics.GetStringBuilder().Clear();
                Assert.AreEqual(2, TernaryVmCli.MainEntry(["run", imagePath]));
                StringAssert.Contains(diagnostics.ToString(), "not a canonical");
                Assert.DoesNotContain("HALT result=", diagnostics.ToString());

                // Invalid real with valid imaginary also fails.
                var invalidReal = new TernaryVmAssembler().Assemble($"FLI{suffix} r1, 3, EvenRank\nHALT", 6);
                File.WriteAllText(imagePath, TernaryVmImageCodec.Serialize(new TernaryVmImage(invalidReal.Words, version: 6, resultFormat: format)));
                Assert.AreEqual(2, TernaryVmCli.MainEntry(["run", imagePath]));
                Console.SetError(saved);
            }
        }
        finally
        {
            Console.SetError(saved);
            Directory.Delete(dir, true);
        }
    }
    /// <summary>Verifies explicit compiler profile produces pair metadata and runs source and tir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExplicitCompilerProfileProducesPairMetadataAndRunsSourceAndTir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vm-cx5b3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var saved = Console.Error;
        using var diagnostics = new StringWriter();
        try
        {
            Console.SetError(diagnostics);
            string input = Path.Combine(dir, "pair.triad");
            string image = Path.Combine(dir, "pair.tvm");
            foreach (var (type, format) in new[] {
                ("complex", TernaryVmResultFormat.Complex), ("complexp", TernaryVmResultFormat.ComplexP)
            })
            {
                string source = $"func main() -> {type} {{ return {type}(3,4) * {type}(1,-2) }}";
                File.WriteAllText(input, source);
                foreach (string path in new[] { input, Path.Combine(dir, "pair.tir") })
                {
                    if (path.EndsWith(".tir", StringComparison.Ordinal))
                        File.WriteAllText(path, Triad.Language.TriadCompiler.Compile(source).TirText);
                    File.WriteAllText(image, "unchanged");
                    Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", path, "-o", image]));
                    Assert.AreEqual("unchanged", File.ReadAllText(image));
                    Assert.AreEqual(2, TernaryVmCli.MainEntry(["compile", path, "-o", image, "--expanded-v5", "--expanded-v6"]));
                    Assert.AreEqual("unchanged", File.ReadAllText(image));
                    Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", path, "-o", image, "--expanded-v6"]));
                    var parsed = TernaryVmImageCodec.Parse(File.ReadAllText(image));
                    Assert.AreEqual(6, parsed.Version);
                    Assert.AreEqual(format, parsed.ResultFormat);
                    diagnostics.GetStringBuilder().Clear();
                    Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", image]));
                    StringAssert.Contains(diagnostics.ToString(), "HALT result=11 - 2i steps=");
                }
            }
        }
        finally
        {
            Console.SetError(saved);
            Directory.Delete(dir, true);
        }
    }
    /// <summary>Verifies raw complex array image requires existing identity run flag behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawComplexArrayImageRequiresExistingIdentityRunFlag()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vm-cx6d-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var saved = Console.Error;
        using var diagnostics = new StringWriter();
        try
        {
            Console.SetError(diagnostics);
            string path = Path.Combine(dir, "pair.tvm");
            foreach (var (tag, suffix, format) in new[]
            {
                (32, ".R", TernaryVmResultFormat.Complex),
                (33, "", TernaryVmResultFormat.ComplexP)
            })
            {
                var words = new TernaryVmAssembler().Assemble($"""
                    LI r0, 1
                    LI r2, 1
                    LI r3, {tag}
                    LI r5, 3680
                    SYS 13
                    LI r2, 0
                    FLI{suffix} r3, 2, EvenRank
                    FLI{suffix} r6, -3, EvenRank
                    LI r4, {tag}
                    LI r5, 3683
                    SYS 13
                    LI r5, 3682
                    SYS 13
                    LI r2, -1
                    LI r5, 3663
                    SYS 13
                    MOV r0, r3
                    MOV r1, r6
                    HALT
                    """, 6).Words;
                File.WriteAllText(path, TernaryVmImageCodec.Serialize(new TernaryVmImage(words, version: 6, resultFormat: format)));
                diagnostics.GetStringBuilder().Clear();
                Assert.AreEqual(1, TernaryVmCli.MainEntry(["run", path]));
                StringAssert.Contains(diagnostics.ToString(), "TRAP InvalidSystemCall");
                diagnostics.GetStringBuilder().Clear();
                Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", path, "--string-array-identities"]));
                StringAssert.Contains(diagnostics.ToString(), "HALT result=2 - 3i steps=");
            }
        }
        finally
        {
            Console.SetError(saved);
            Directory.Delete(dir, true);
        }
    }
}
