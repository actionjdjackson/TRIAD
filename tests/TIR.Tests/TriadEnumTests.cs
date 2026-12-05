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
    public void ClosingBraceTerminatesSingleLineReturnWithoutSemicolon()
    {
        Assert.AreEqual(BigInteger.One, Run("""
            enum Direction: ti<12> { stop, forward }
            func identity(d: Direction) -> Direction { return d }
            func main() -> Direction { return identity(Direction.forward) }
            """));
    }

    [TestMethod]
    public void ImplicitValuesAreZeroOneTwo()
    {
        var source = """
            enum myEnum: ti<12> {
                zero,
                one,
                two
            }
            func main() -> myEnum { return myEnum.two; }
            """;
        Assert.AreEqual(new BigInteger(2), Run(source));
    }

    [TestMethod]
    public void EnumRetainsIdentityUntilLoweringToUnderlyingTirType()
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
    public void EnumCannotBeInitializedByBackingInteger()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { reverse = -1, stop, forward }
            func main() -> ti<12> {
                let d: Direction = 1
                return 0
            }
            """));
    }

    [TestMethod]
    public void EnumCannotImplicitlyConvertToBackingInteger()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> ti<12> { return Direction.forward }
            """));
    }

    [TestMethod]
    public void DifferentEnumsWithSameUnderlyingTypeAreDistinct()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            enum State: ti<12> { idle, active }
            func main() -> Direction {
                let d: Direction = State.active
                return d
            }
            """));
    }

    [TestMethod]
    public void AssignmentPreservesNominalEnumIdentity()
    {
        Assert.AreEqual(new BigInteger(1), Run("""
            enum Direction: ti<12> { stop, forward }
            func main() -> Direction {
                var d: Direction = Direction.stop
                d = Direction.forward
                return d
            }
            """));
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> Direction {
                var d: Direction = Direction.stop
                d = 1
                return d
            }
            """));
    }

    [TestMethod]
    public void ReturnRejectsOtherEnumEvenIfBackingMatches()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            enum State: ti<12> { idle, active }
            func main() -> Direction { return State.active }
            """));
    }

    [TestMethod]
    public void EnumParameterAndReturnTypesAreChecked()
    {
        const string valid = """
            enum Direction: ti<12> { stop, forward }
            func identity(d: Direction) -> Direction { return d }
            func main() -> Direction { return identity(Direction.forward) }
            """;
        Assert.AreEqual(BigInteger.One, Run(valid));
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            func identity(d: Direction) -> Direction { return d }
            func main() -> Direction { return identity(1) }
            """));
    }

    [TestMethod]
    public void EnumEqualityRequiresSameNominalType()
    {
        Assert.AreEqual(BigInteger.One, Run("""
            enum Direction: ti<12> { stop, forward }
            func main() -> bool { return Direction.forward == Direction.forward }
            """));
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            enum State: ti<12> { idle, active }
            func main() -> bool { return Direction.forward == State.active }
            """));
    }

    [TestMethod]
    public void EnumArithmeticRequiresExplicitConversion()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> ti<12> { return Direction.forward + Direction.forward }
            """));
    }

    [TestMethod]
    public void ImportedEnumWorksAsNominalFunctionParameter()
    {
        var modules = new Dictionary<string,string>
        {
            ["Chemistry"] = """
                public enum Reaction: ti<12> { reverse = -1, neutral, forward }
                public func isForward(r: Reaction) -> bool { return r == Reaction.forward }
                """
        };
        Assert.AreEqual(BigInteger.One,Run("""
            import Chemistry
            func main() -> bool {
                let r: Chemistry.Reaction = Chemistry.Reaction.forward
                return Chemistry.isForward(r)
            }
            """,modules));
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            import Chemistry
            func main() -> bool { return Chemistry.isForward(1) }
            """,modules));
    }

    [TestMethod]
    public void ImportedPublicEnumMembersResolve()
    {
        var modules = new Dictionary<string,string>
        {
            ["Chemistry"] = "public enum Reaction: ti<12> { reverse = -1, neutral, forward }"
        };
        Assert.AreEqual(BigInteger.One,Run(
            "import Chemistry\nfunc main() -> bool { return Chemistry.Reaction.forward == Chemistry.Reaction.forward; }",modules));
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
