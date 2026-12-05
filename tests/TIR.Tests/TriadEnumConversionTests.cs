using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;

[TestClass]
public sealed class TriadEnumConversionTests
{
    private static Compilation Compile(string source, Dictionary<string,string>? modules=null) =>
        TriadCompiler.Compile(source,"Main.triad",modules is null?null:name=>modules[name]);

    private static BigInteger Run(string source, Dictionary<string,string>? modules=null) =>
        new TirInterpreter().Run(Compile(source,modules).Validated,output:TextWriter.Null).Number;

    [TestMethod]
    public void RawValueOfEnumVariableHasBackingIntegerType()
    {
        Assert.AreEqual(new BigInteger(-7),Run("""
            enum Direction: ti<12> { reverse = -7, stop = 0, forward = 5 }
            func main() -> ti<12> {
                let d: Direction = Direction.reverse
                return d.rawValue
            }
            """));
    }

    [TestMethod]
    public void RawValueOfMemberIsAConstantInteger()
    {
        Assert.AreEqual(new BigInteger(5),Run("""
            enum Direction: ti<12> { reverse = -7, stop = 0, forward = 5 }
            func main() -> ti<12> { return Direction.forward.rawValue }
            """));
    }

    [TestMethod]
    public void FromRawAcceptsOnlyExplicitMemberValues()
    {
        Assert.AreEqual(new BigInteger(5),Run("""
            enum Direction: ti<12> { reverse = -7, stop = 0, forward = 5 }
            func main() -> Direction { return Direction.fromRaw(5) }
            """));
        Assert.AreEqual(new BigInteger(-7),Run("""
            enum Direction: ti<12> { reverse = -7, stop = 0, forward = 5 }
            func main() -> Direction { return Direction.fromRaw(-7) }
            """));
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            enum Direction: ti<12> { reverse = -7, stop = 0, forward = 5 }
            func main() -> Direction { return Direction.fromRaw(3) }
            """));
    }

    [TestMethod]
    public void FromRawAcceptsSameTypedIntegerConstants()
    {
        Assert.AreEqual(new BigInteger(5),Run("""
            const RAW: ti<12> = 5
            enum Direction: ti<12> { stop = 0, forward = 5 }
            func main() -> Direction { return Direction.fromRaw(RAW) }
            """));
    }

    [TestMethod]
    public void RoundtripBetweenEnumAndBackingIntegerIsExplicit()
    {
        Assert.AreEqual(new BigInteger(5),Run("""
            enum Direction: ti<12> { stop, forward = 5 }
            func main() -> ti<12> {
                let d: Direction = Direction.fromRaw(5)
                return d.rawValue
            }
            """));
        Assert.AreEqual(new BigInteger(5),Run("""
            enum Direction: ti<12> { stop, forward = 5 }
            func main() -> Direction { return Direction.fromRaw(Direction.forward.rawValue) }
            """));
    }

    [TestMethod]
    public void RuntimeFromRawChecksDeclaredMembers()
    {
        string Program(int x) => $$"""
            enum Direction: ti<12> { reverse = -7, stop = 0, forward = 5 }
            func identity(raw: ti<12>) -> Direction { return Direction.fromRaw(raw) }
            func main() -> Direction { return identity({{x}}) }
            """;
        Assert.AreEqual(new BigInteger(5),Run(Program(5)));
        Assert.AreEqual(new BigInteger(-7),Run(Program(-7)));
        Assert.ThrowsExactly<InvalidEnumValueException>(()=>Run(Program(3)));
        var compiled=Compile(Program(5));
        StringAssert.Contains(compiled.TirText,"enum.checked");
        Assert.AreEqual(new BigInteger(5),new TirInterpreter().Run(
            Triad.Tir.Text.TirParser.ParseAndValidate(compiled.TirText)).Number);
    }

    [TestMethod]
    public void FromRawRequiresOneBackingTypedArgument()
    {
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> Direction { return Direction.fromRaw() }
            """));
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> Direction { return Direction.fromRaw(true) }
            """));
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            enum Direction: ti<12> { stop, forward }
            func main() -> Direction { return Direction.fromRaw(Direction.forward) }
            """));
    }

    [TestMethod]
    public void ModuleQualifiedConversionsHonorPublicVisibility()
    {
        var modules=new Dictionary<string,string>
        {
            ["Chemistry"]="public enum Reaction: ti<12> { reverse = -1, neutral, forward = 3 }"
        };
        Assert.AreEqual(new BigInteger(3),Run("""
            import Chemistry
            func main() -> ti<12> {
                let r: Chemistry.Reaction = Chemistry.Reaction.fromRaw(3)
                return r.rawValue
            }
            """,modules));
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            import Chemistry
            func main() -> Chemistry.Reaction { return Chemistry.Reaction.fromRaw(2) }
            """,modules));
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            func main() -> ti<12> { return Chemistry.Reaction.fromRaw(3).rawValue }
            """,modules));
    }

    [TestMethod]
    public void RawValueCannotBeAccessedOnOrdinaryInteger()
    {
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            func main() -> ti<12> {
                let n: ti<12> = 5
                return n.rawValue
            }
            """));
    }

    [TestMethod]
    public void DifferentEnumsStillCannotImplicitlyConvert()
    {
        Assert.ThrowsExactly<TriadException>(()=>Compile("""
            enum Direction: ti<12> { stop = 0, forward = 5 }
            enum State: ti<12> { off = 0, on = 5 }
            func main() -> State { return Direction.fromRaw(5) }
            """));
    }
}
