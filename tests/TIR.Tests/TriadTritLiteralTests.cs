using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad trit literal behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadTritLiteralTests
{
    /// <summary>Verifies named trit values are typed compile time constants behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NamedTritValuesAreTypedCompileTimeConstants()
    {
        foreach(var (name,value) in new[]{("True",1),("Unknown",0),("False",-1)})
        {
            var compilation=TriadCompiler.Compile($"func main() -> trit {{ return Trit.{name}; }}");
            var expected=new TirValue(TirType.Trit,value);
            Assert.AreEqual(expected,new TirInterpreter().Run(compilation.Validated));
            Assert.AreEqual(expected,new TirInterpreter().Run(TirParser.ParseAndValidate(compilation.TirText)));
        }

        var constant=TriadCompiler.Compile("""
            const unknown: trit = Trit.Unknown;
            func main() -> trit { return unknown; }
            """);
        Assert.AreEqual(new TirValue(TirType.Trit,0),new TirInterpreter().Run(constant.Validated));
    }
    /// <summary>Verifies named trit values remain distinct from boolean literals behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NamedTritValuesRemainDistinctFromBooleanLiterals()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "func main() -> bool { return Trit.True; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "func main() -> trit { return true; }"));
    }
}
