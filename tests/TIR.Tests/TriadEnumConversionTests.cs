using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains triad enum conversion behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadEnumConversionTests
{
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation Compile(string source, Dictionary<string,string>? modules=null) =>
        TriadCompiler.Compile(source,"Main.triad",modules is null?null:name=>modules[name]);
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static BigInteger Run(string source, Dictionary<string,string>? modules=null) =>
        new TirInterpreter().Run(Compile(source,modules).Validated,output:TextWriter.Null).Number;
    /// <summary>Verifies raw value of enum variable has backing integer type behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies raw value of member is a constant integer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawValueOfMemberIsAConstantInteger()
    {
        Assert.AreEqual(new BigInteger(5),Run("""
            enum Direction: ti<12> { reverse = -7, stop = 0, forward = 5 }
            func main() -> ti<12> { return Direction.forward.rawValue }
            """));
    }
    /// <summary>Verifies from raw accepts only explicit member values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies from raw accepts same typed integer constants behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FromRawAcceptsSameTypedIntegerConstants()
    {
        Assert.AreEqual(new BigInteger(5),Run("""
            const RAW: ti<12> = 5
            enum Direction: ti<12> { stop = 0, forward = 5 }
            func main() -> Direction { return Direction.fromRaw(RAW) }
            """));
    }
    /// <summary>Verifies roundtrip between enum and backing integer is explicit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies runtime from raw checks declared members behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RuntimeFromRawChecksDeclaredMembers()
    {
        // Executes a local helper step used by the surrounding test scenario.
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
    /// <summary>Verifies from raw requires one backing typed argument behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies module qualified conversions honor public visibility behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies raw value cannot be accessed on ordinary integer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies different enums still cannot implicitly convert behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
