using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;

[TestClass]
public sealed class TriadEntryPointContextTests
{
    private static void SameTir(string implicitSource,string explicitSource)
    {
        var a=TriadCompiler.Compile(implicitSource);
        var b=TriadCompiler.Compile(explicitSource);
        Assert.AreEqual(b.TirText,a.TirText);
        Assert.AreEqual(new TirInterpreter().Run(b.Validated),new TirInterpreter().Run(a.Validated));
    }

    [TestMethod]
    [DataRow("evenRank")]
    [DataRow("nearestTiesTowardZero")]
    public void EntryRoundingMatchesExplicit(string mode)
    {
        string prefix=$"@rounding({mode})\n";
        const string body="let x: tf<18,9> = 1.5;\nreturn x;";
        SameTir(prefix+body,prefix+"func main() -> tf<18,9> {\n"+body+"\n}");
    }

    [TestMethod]
    [DataRow("std")]
    [DataRow("Consensus")]
    public void EntryAlgebraMatchesExplicit(string name)
    {
        string prefix="algebra Consensus extends std for trit { override infix & (a: trit, b: trit) -> trit { if a == b { return a; } return 0; } }\n"+$"@algebra({name})\n";
        SameTir(prefix+"return -1 & +1;",prefix+"func main() -> trit { return -1 & +1; }");
    }

    [TestMethod]
    [DataRow("if true { return x; }\nreturn -1;")]
    [DataRow("if false { return -1; }\nreturn x;")]
    public void SignedReturnLiteralsUseTypedReturnContext(string returns)
    {
        string body="let x: ti<32> = 22;\n"+returns;
        SameTir(body,"func main() -> ti<32> {\n"+body+"\n}");
    }

    [TestMethod]
    public void LiteralOnlyReturnsRetainDefaultWidth()
    {
        const string body="if true { return -1; } else { return 2; }";
        SameTir(body,"func main() -> ti<12> { "+body+" }");
    }

    [TestMethod]
    [DataRow("let x: ti<2> = 1;\nif true { return x; }\nreturn 5;")]
    [DataRow("let x: ti<32> = 1;\nlet y: ti<12> = 1;\nif true { return x; }\nreturn y;")]
    [DataRow("@algebra(Unknown)\nreturn 1;")]
    [DataRow("let x: ti<12> = 1;\n@algebra(std)\nreturn x;")]
    [DataRow("if true { return; } else { return 1; }")]
    public void InvalidContextsRemainRejected(string source)=>
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(source));
}
