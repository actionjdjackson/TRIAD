using System.Globalization;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ExpandedVmCliTests
{
    private static (int Code, string Error) Invoke(params string[] args)
    {
        var previous = Console.Error;
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetError(output);
            return (TernaryVmCli.MainEntry(args), output.ToString());
        }
        finally { Console.SetError(previous); }
    }

    private static void InDirectory(Action<string> action)
    {
        string dir = Path.Combine(Path.GetTempPath(), "expanded-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { action(dir); }
        finally { Directory.Delete(dir, true); }
    }

    private static void Expect(int code, string message, params string[] args)
    {
        var result = Invoke(args);
        Assert.AreEqual(code, result.Code, result.Error);
        StringAssert.Contains(result.Error, message);
    }

    [TestMethod]
    public void SourceTirAndAssemblyExecuteThroughExplicitExpandedTarget() => InDirectory(dir =>
    {
        string source = Path.Combine(dir, "main.triad"), tir = Path.Combine(dir, "main.tir");
        string asm = Path.Combine(dir, "main.asm"), image = Path.Combine(dir, "main.tvm");
        File.WriteAllText(source, "func main() -> ti<12> { var s: ti<12> = 0; for (var i: ti<12> = 1; i <= 100; i++) { s += i; } return s; }");
        File.WriteAllText(tir, "func @f() -> ti<12> { entry: %a: ti<12> = const 5050 ret %a }");
        File.WriteAllText(asm, "LI r0, 5050\nHALT");
        foreach (string input in new[] { source, tir, asm })
        {
            string[] args = input == asm ? ["assemble", input, "-o", image, "--image-version", "5"] :
                ["compile", input, "-o", image, "--expanded-v5"];
            Assert.AreEqual(0, Invoke(args).Code);
            Assert.AreEqual(5, TernaryVmImageCodec.Parse(File.ReadAllText(image)).Version);
            Expect(0, "HALT result=5050 steps=", "run", image, "--max-steps", "1000000");
        }
        Assert.AreEqual(0, Invoke("compile", source, "-o", image).Code);
        Assert.AreEqual(1, TernaryVmImageCodec.Parse(File.ReadAllText(image)).Version);
        Expect(0, "HALT result=5050 steps=", "run", image);
    });

    [TestMethod]
    public void ExpandedFaultsAndBudgetsHaveDistinctDiagnostics() => InDirectory(dir =>
    {
        string tir = Path.Combine(dir, "main.tir"), image = Path.Combine(dir, "main.tvm");
        File.WriteAllText(tir, "func @f() -> ti<2> { entry: %a: ti<2> = const 4 %b: ti<2> = const 1 %r: ti<2> = tadd.checked %a,%b ret %r }");
        Assert.AreEqual(0, Invoke("compile", tir, "-o", image, "--expanded-v5").Code);
        Expect(1, "TRAP ArithmeticOverflow", "run", image);
        Expect(1, "INSTRUCTION LIMIT", "run", image, "--max-steps", "1");
        Assert.AreEqual(0, Invoke("compile", tir, "-o", image, "--expanded-v5", "--tir-budget", "1").Code);
        Expect(1, "TRAP TirInstructionLimit", "run", image);
    });

    [TestMethod]
    public void RejectedOptionsAndInputsPreserveExistingImage() => InDirectory(dir =>
    {
        string tir = Path.Combine(dir, "main.tir"), image = Path.Combine(dir, "main.tvm");
        File.WriteAllText(tir, "func @f() -> ti<2> { entry: %a: ti<2> = const 2 ret %a }");
        Assert.AreEqual(0, Invoke("compile", tir, "-o", image, "--expanded-v5").Code);
        string original = File.ReadAllText(image);
        foreach (string option in new[] { "--managed-heap", "--reuse-scalar-slots", "--monitor-entry", "--typed-entry" })
        {
            Assert.AreEqual(2, Invoke("compile", tir, "-o", image, "--expanded-v5", option).Code);
            Assert.AreEqual(original, File.ReadAllText(image));
        }
        Expect(2, "Usage:", "compile", tir, "-o", image, "--expanded-v5", "--expanded-v5");
        File.WriteAllText(tir, "func @f() -> ti<28> { entry: %a: ti<28> = const 0 ret %a }");
        Expect(2, "Expanded v5", "compile", tir, "-o", image, "--expanded-v5");
        File.WriteAllText(tir, "not a TIR program");
        Assert.AreEqual(2, Invoke("compile", tir, "-o", image, "--expanded-v5").Code);
        Assert.AreEqual(original, File.ReadAllText(image));
        foreach (string option in new[] { "--profile", "--packed-allocator", "--" })
            Expect(2, "Expanded v5", "run", image, option);
        Expect(0, "HALT result=2 steps=", "run", image);
        File.WriteAllText(image, original.Replace("TRIADVM 5", "TRIADVM 6"));
        Assert.AreEqual(2, Invoke("run", image).Code);
        Expect(0, "--expanded-v5", "--help");
        Expect(0, "--image-version 1|2|3|4|5", "--help");
    });
}
