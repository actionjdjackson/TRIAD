using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains triad entry point context behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadEntryPointContextTests
{
    /// <summary>Verifies same tir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="implicitSource">The implicit source the scenario value supplied by this test or contract helper.</param>
    /// <param name="explicitSource">The explicit source the scenario value supplied by this test or contract helper.</param>
        private static void SameTir(string implicitSource,string explicitSource)
    {
        var a=TriadCompiler.Compile(implicitSource);
        var b=TriadCompiler.Compile(explicitSource);
        Assert.AreEqual(b.TirText,a.TirText);
        Assert.AreEqual(new TirInterpreter().Run(b.Validated),new TirInterpreter().Run(a.Validated));
    }
    /// <summary>Verifies entry rounding matches explicit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("evenRank")]
    [DataRow("nearestTiesTowardZero")]
    public void EntryRoundingMatchesExplicit(string mode)
    {
        string prefix=$"@rounding({mode})\n";
        const string body="let x: tf<18,9> = 1.5;\nreturn x;";
        SameTir(prefix+body,prefix+"func main() -> tf<18,9> {\n"+body+"\n}");
    }
    /// <summary>Verifies entry algebra matches explicit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("std")]
    [DataRow("Consensus")]
    public void EntryAlgebraMatchesExplicit(string name)
    {
        string prefix="algebra Consensus extends std for trit { override infix & (a: trit, b: trit) -> trit { if a == b { return a; } return 0; } }\n"+$"@algebra({name})\n";
        SameTir(prefix+"return -1 & +1;",prefix+"func main() -> trit { return -1 & +1; }");
    }
    /// <summary>Verifies signed return literals use typed return context behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="returns">The returns the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("if true { return x; }\nreturn -1;")]
    [DataRow("if false { return -1; }\nreturn x;")]
    public void SignedReturnLiteralsUseTypedReturnContext(string returns)
    {
        string body="let x: ti<32> = 22;\n"+returns;
        SameTir(body,"func main() -> ti<32> {\n"+body+"\n}");
    }
    /// <summary>Verifies literal only returns retain default width behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LiteralOnlyReturnsRetainDefaultWidth()
    {
        const string body="if true { return -1; } else { return 2; }";
        SameTir(body,"func main() -> ti<12> { "+body+" }");
    }
    /// <summary>Verifies invalid contexts remain rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("let x: ti<2> = 1;\nif true { return x; }\nreturn 5;")]
    [DataRow("let x: ti<32> = 1;\nlet y: ti<12> = 1;\nif true { return x; }\nreturn y;")]
    [DataRow("@algebra(Unknown)\nreturn 1;")]
    [DataRow("let x: ti<12> = 1;\n@algebra(std)\nreturn x;")]
    [DataRow("if true { return; } else { return 1; }")]
    public void InvalidContextsRemainRejected(string source)=>
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(source));
}
