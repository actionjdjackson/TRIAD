using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class TriadEnumTests
{
    private static Compilation Compile(string source, Dictionary<string,string>? modules = null) =>
        TriadCompiler.Compile(source, "Main.triad", modules is null ? null : name => modules[name]);

    private static BigInteger Run(string source, Dictionary<string,string>? modules = null) =>
        new TirInterpreter().Run(Compile(source,modules).Validated, output: TextWriter.Null).Number;

    [TestMethod]
    public void ImplicitValuesAreZeroOneTwo()
    {
        var source = """
            enum myEnum: ti<12> {
                zero,
                one,
                two
            }
            func main() -> ti<12> { return myEnum.zero + myEnum.one + myEnum.two; }
            """;
        Assert.AreEqual(new BigInteger(3), Run(source));
    }

    [TestMethod]
    public void EnumCanBeUsedAsUnderlyingTypeInV06()
    {
        var source = """
            enum Direction: ti<12> { reverse = -1, stop, forward }
            func main() -> Direction {
                let x: Direction = Direction.forward
                return x
            }
            """;
        Assert.AreEqual(BigInteger.One, Run(source));
        var program = Compile(source);
        Assert.AreEqual(TirType.Ti(12),new TirInterpreter().Run(program.Validated).Type);
        StringAssert.Contains(program.TirText, "const 1");
    }

    [TestMethod]
    public void ImportedPublicEnumMembersResolve()
    {
        var modules = new Dictionary<string,string>
        {
            ["Chemistry"] = "public enum Reaction: ti<12> { reverse = -1, neutral, forward }"
        };
        Assert.AreEqual(BigInteger.One,Run(
            "import Chemistry\nfunc main() -> ti<12> { return Chemistry.Reaction.forward; }",modules));
    }

    [TestMethod]
    public void QualifiedCallsAndEnumMembersCoexist()
    {
        var modules = new Dictionary<string,string>
        {
            ["Chemistry"] = """
                public enum Reaction: ti<12> { reverse = -1, neutral, forward }
                public func Identity(x: ti<12>) -> ti<12> { return x; }
                """
        };
        Assert.AreEqual(new BigInteger(2), Run(
            """
            import Chemistry
            func main() -> ti<12> {
                return Chemistry.Identity(Chemistry.Reaction.forward) + Chemistry.Reaction.forward;
            }
            """, modules));
    }

    [TestMethod]
    public void PrivateImportedEnumIsRejected()
    {
        var modules = new Dictionary<string,string>
        {
            ["Chemistry"] = "enum Reaction: ti<12> { forward = 1 }"
        };
        Assert.ThrowsExactly<TriadException>(() => Compile(
            "import Chemistry\nfunc main() -> ti<12> { return Chemistry.Reaction.forward; }",modules));
    }

    [TestMethod]
    public void MissingImportAndMissingMemberAreRejected()
    {
        var modules = new Dictionary<string,string>
        {
            ["Chemistry"] = "public enum Reaction: ti<12> { forward = 1 }"
        };
        Assert.ThrowsExactly<TriadException>(() => Compile(
            "func main() -> ti<12> { return Chemistry.Reaction.forward; }",modules));
        Assert.ThrowsExactly<TriadException>(() => Compile(
            "import Chemistry\nfunc main() -> ti<12> { return Chemistry.Reaction.invalid; }",modules));
    }

    [TestMethod]
    public void DuplicateAndOutOfRangeMembersAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile(
            "enum E: ti<2> { a, a }\nfunc main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(() => Compile(
            "enum E: ti<2> { a = 5 }\nfunc main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(() => Compile(
            "enum E: bool { a }\nfunc main() -> ti<12> { return 0; }"));
    }
}
