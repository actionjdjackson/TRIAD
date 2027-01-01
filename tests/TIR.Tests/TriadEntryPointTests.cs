using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains triad entry point behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadEntryPointTests
{
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string source, Dictionary<string,string>? modules=null)=>
        TriadCompiler.Compile(source,"Main.triad",modules is null?null:name=>modules[name]);
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string source, Dictionary<string,string>? modules=null)=>
        new TirInterpreter().Run(C(source,modules).Validated,output:TextWriter.Null);
    /// <summary>Verifies implicit return preserves type behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("return 1", "ti<12>", "1")]
    [DataRow("return 10 <=> 20", "trit", "-1")]
    [DataRow("return true", "bool", "true")]
    [DataRow("let x: ti<2> = 3\nreturn x", "ti<2>", "3")]
    [DataRow("let x: tf<18,9> = 1.0\nreturn x", "tf<18,9>", "1")]
    [DataRow("return \"hello\"", "string", "hello")]
    [DataRow("return '😀'", "char", "😀")]
    public void ImplicitReturnPreservesType(string source,string type,string value)
    {
        var result=Run(source);
        Assert.AreEqual(type,result.Type.ToString());
        Assert.AreEqual(value,result.DisplayValue());
    }
    /// <summary>Verifies explicit and implicit entry have identical tir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitAndImplicitEntryHaveIdenticalTir()
    {
        const string body="""
            var total: ti<12> = 0
            for (var i: ti<12> = 1; i <= 10; i++) {
                total += i
            }
            return total;
            """;
        var a=C(body);var b=C("func main() -> ti<12> {\n"+body+"\n}");
        Assert.AreEqual(b.TirText,a.TirText);
        Assert.AreEqual(new BigInteger(55),new TirInterpreter().Run(a.Validated).Number);
        Assert.AreEqual(R2RBackend.Emit(b.Validated),R2RBackend.Emit(a.Validated));
        Assert.AreEqual(NativeRebel6Backend.Emit(b.Validated),NativeRebel6Backend.Emit(a.Validated));
    }
    /// <summary>Verifies module constants work with either entry point behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ModuleConstantsWorkWithEitherEntryPoint()
    {
        const string declarations="const Limit: ti<12> = 7\nfunc helper() -> ti<12> { return Limit; }\n";
        Assert.AreEqual(new BigInteger(7),Run(declarations+"return helper()").Number);
        Assert.AreEqual(new BigInteger(7),Run(declarations+"func main() -> ti<12> { return helper(); }").Number);
        var modules=new Dictionary<string,string>{{"Numbers","public const Limit: ti<12> = 8\npublic func value() -> ti<12> { return Limit; }"}};
        Assert.AreEqual(new BigInteger(16),Run("import Numbers\nreturn Numbers.Limit + Numbers.value()",modules).Number);
        Assert.AreEqual(new BigInteger(8),Run("import Numbers\nfunc main() -> ti<12> { return Numbers.value(); }",modules).Number);
    }
    /// <summary>Verifies void programs and inline returns remain independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void VoidProgramsAndInlineReturnsRemainIndependent()
    {
        using var writer=new StringWriter();
        var c=C("func helper() -> ti<12> { return 7; }\nprint(helper())");
        Assert.AreEqual(TirType.Void,new TirInterpreter().Run(c.Validated,output:writer).Type);
        Assert.AreEqual("7",writer.ToString().Trim());
        Assert.AreEqual(TirType.Void,Run("return").Type);
        Assert.AreEqual(TirType.Trit,Run("func helper() -> ti<12> { return 7; }\nreturn helper() <=> 8").Type);
        Assert.AreEqual(TirType.Trit,Run("if true { return 1 <=> 2; } else { return 2 <=> 1; }").Type);
    }
    /// <summary>Verifies scoped algebra and rounding remain available behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScopedAlgebraAndRoundingRemainAvailable()
    {
        var source="""
            algebra Choice extends std for trit { override infix & (a: trit, b: trit) -> trit { return 0; } }
            let a: trit = -1
            @algebra(Choice) { return a & 1; }
            """;
        Assert.AreEqual(new TirValue(TirType.Trit,0),Run(source));
    }
    /// <summary>Verifies invalid entry points are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("var x: ti<12> = 1\nfunc main() -> ti<12> { return 0; }")]
    [DataRow("func main() -> ti<12> { return 0; }\nprint(1)")]
    [DataRow("const Limit: ti<12> = 1")]
    [DataRow("var x: ti<12> = 1\nfunc helper() -> ti<12> { return x; }\nreturn helper()")]
    [DataRow("if true { return 1; } else { return true; }")]
    [DataRow("if true { return 1; }")]
    [DataRow("if true { return; } else { return 1; }")]
    [DataRow("return 1\nprint(2)")]
    [DataRow("break")]
    [DataRow("let x: [ti<12>] = [1]\nreturn x")]
    public void InvalidEntryPointsAreRejected(string source)=>Assert.ThrowsExactly<TriadException>(()=>C(source));
    /// <summary>Verifies imported entry points are rejected with module location behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedEntryPointsAreRejectedWithModuleLocation()
    {
        foreach(string dependency in new[]{"print(1)","func main() -> ti<12> { return 0; }"})
        {
            var error=Assert.ThrowsExactly<TriadException>(()=>C("import Other\nreturn 0",new(){["Other"]=dependency}));
            StringAssert.Contains(error.Message,"Other.triad(1,");
        }
    }
    /// <summary>Verifies diagnostics retain original line numbers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DiagnosticsRetainOriginalLineNumbers()
    {
        var error=Assert.ThrowsExactly<TriadException>(()=>C("// comment\nreturn missing"));
        StringAssert.Contains(error.Message,"Main.triad(2,");
    }
    /// <summary>Verifies checked arithmetic still traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CheckedArithmeticStillTraps()
    {
        var c=C("var x: ti<2> = 4\nx++\nreturn x");
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(c.Validated));
    }
}
