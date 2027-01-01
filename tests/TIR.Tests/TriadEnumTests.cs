using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad enum behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadEnumTests
{
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation Compile(string source, Dictionary<string,string>? modules = null) =>
        TriadCompiler.Compile(source, "Main.triad", modules is null ? null : name => modules[name]);
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static BigInteger Run(string source, Dictionary<string,string>? modules = null) =>
        new TirInterpreter().Run(Compile(source,modules).Validated, output: TextWriter.Null).Number;
    /// <summary>Verifies closing brace terminates single line return without semicolon behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ClosingBraceTerminatesSingleLineReturnWithoutSemicolon()
    {
        Assert.AreEqual(BigInteger.One, Run("""
            enum Direction: ti<12> { stop, forward }
            func identity(d: Direction) -> Direction { return d }
            func main() -> Direction { return identity(Direction.forward) }
            """));
    }
    /// <summary>Verifies implicit values are zero one two behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies enum retains identity until lowering to underlying tir type behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies enum cannot be initialized by backing integer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies enum cannot implicitly convert to backing integer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EnumCannotImplicitlyConvertToBackingInteger()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> ti<12> { return Direction.forward }
            """));
    }
    /// <summary>Verifies different enums with same underlying type are distinct behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies assignment preserves nominal enum identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies return rejects other enum even if backing matches behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReturnRejectsOtherEnumEvenIfBackingMatches()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            enum State: ti<12> { idle, active }
            func main() -> Direction { return State.active }
            """));
    }
    /// <summary>Verifies enum parameter and return types are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies enum equality requires same nominal type behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies enum arithmetic requires explicit conversion behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EnumArithmeticRequiresExplicitConversion()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> ti<12> { return Direction.forward + Direction.forward }
            """));
    }
    /// <summary>Verifies imported enum works as nominal function parameter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies imported public enum members resolve behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies private imported enum is rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies missing import and missing member are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies duplicate and out of range members are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
