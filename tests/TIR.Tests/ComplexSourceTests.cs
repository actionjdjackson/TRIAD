using System.Numerics;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Tir.Tests;
/// <summary>Contains complex source behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ComplexSourceTests
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string source)
    {
        var result = TriadCompiler.Compile(source);
        var value = new TirInterpreter().Run(result.Validated);
        Assert.AreEqual(value, new TirInterpreter().Run(TirParser.ParseAndValidate(result.TirText)));
        return value;
    }
    /// <summary>Verifies both formats and contextual imaginary literals behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BothFormatsAndContextualImaginaryLiterals()
    {
        foreach (string type in new[] { "complex", "complexp" })
        {
            string code = $$"""
                let z: {{type}} = 3 + 4.0i
                let w: {{type}} = {{type}}(1, -2)
                let j: {{type}} = 1e0i
                return z + w == {{type}}(4, 2) && z * w == {{type}}(11, -2)
                    && z / w == {{type}}(-1, 2) && z != w && j * j == -1
                    && z.conjugate().imag == -4 && z.real == 3 && z.absSquared() == 25
                """;
            Assert.AreEqual(BigInteger.One, Run(code.Replace("\n    &&", " &&")).Number);
        }
    }
    /// <summary>Verifies loop index and inline call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopIndexAndInlineCall()
    {
        Assert.AreEqual(BigInteger.One, Run("""
            func scale(z: complex, factor: float) -> complex { return factor * z }
            func main() -> bool {
                var z: complex = 0
                for i in 1...3 { z = z + complex(float(i), 1) }
                return scale(z, 2) == 12 + 6i
            }
            """).Number);
    }
    /// <summary>Verifies invalid programs are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidProgramsAreRejected()
    {
        foreach (var source in new[] {
            "const n: float = 1i; return n", "return complexp(1, 2) + complex(1, 2)",
            "return 4 i", "return 2ii", "return 1i < 2i", "return 2i <=> 3i",
            "let z: complex = complexp(1, 2)", "return complex(1)",
            "return complex(1, 2, 3)", "return complex(1i, 2)",
            "let z: complex = 1i; z.real = 1", "let a: [complex] = [complexp(1,2)]",
            "return (2i).imag()", "return (1i).conjugate", "return (2i).absSquared(1)",
            "let x: float = 4i", "return 1i % 2i", "return 2i + true",
            "let n: ti<12> = 2; return n * 1i"
        }) Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(source), source);
    }
    /// <summary>Verifies inference and output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InferenceAndOutput()
    {
        var program = TriadCompiler.Compile("""
            let z = 3 + 4i
            let sum = z + complex(1, -2)
            let x = z.real
            let same = z == sum
            print(sum)
            print(x)
            print(same)
            return -z
            """);
        using var output = new StringWriter();
        var result = new TirInterpreter().Run(program.Validated, output:output);
        Assert.AreEqual("4 + 2i\n3\nfalse\n", output.ToString().ReplaceLineEndings("\n"));
        Assert.AreEqual("-3 - 4i", result.DisplayValue());
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("let n = 42"));
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("let n = float(4)"));
    }
    /// <summary>Verifies special values and rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpecialValuesAndRounding()
    {
        var result = Run("""
            let x: complex = complex(float.infinity, 2)
            let y: complex = x + complex(1, 3)
            let bad = y / 0
            return IsInfinity(y.real) && y.imag == 5 && bad != bad && IsNaN(bad.imag)
            """);
        Assert.AreEqual(BigInteger.One, result.Number);
        var program = TriadCompiler.Compile("""
            @rounding(nearestTiesTowardZero)
            func main() -> complexp { return (1 + 2i) / (2 + 3i) }
            """);
        StringAssert.Contains(program.TirText, "cx.div");
        Assert.AreEqual(TirType.ComplexP, new TirInterpreter().Run(program.Validated).Type);
    }
    /// <summary>Verifies constructor evaluates arguments once in order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConstructorEvaluatesArgumentsOnceInOrder()
    {
        var program = TriadCompiler.Compile("""
            func tap(n: float) -> float { print(n); return n }
            func main() -> complex { return complex(tap(1), tap(2)) }
            """);
        using var output = new StringWriter();
        new TirInterpreter().Run(program.Validated, output:output);
        Assert.AreEqual("1\n2\n", output.ToString().ReplaceLineEndings("\n"));
    }
    /// <summary>Verifies route complex programs to native aot and reject other compiled targets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RouteComplexProgramsToNativeAotAndRejectOtherCompiledTargets()
    {
        var p = TriadCompiler.Compile("return 1i == 2i").Validated;
        Assert.IsTrue(NativeAotBackend.RequiresNativeAot(p));
        StringAssert.Contains(NativeAotBackend.EmitCSharp(p), "ComplexExecution.Run");
        TriadTargets.Validate(TriadCompiler.Compile("@target(MacOS_ARM64); return 1i == 2i"));
        Assert.ThrowsExactly<NotSupportedException>(() => MacOSArm64Backend.EmitC(p));
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.Emit(p));
        Assert.ThrowsExactly<NotSupportedException>(() => R2RBackend.Emit(p));
    }
}
