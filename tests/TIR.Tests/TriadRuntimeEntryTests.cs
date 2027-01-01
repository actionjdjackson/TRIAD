using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad runtime entry behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadRuntimeEntryTests
{
    private static readonly TirType I = TirType.Ti(2);
    /// <summary>Verifies n behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static EntryArgument N(int n) => EntryArgument.FromValue(TirValue.Create(I,n));
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string source) => TriadCompiler.Compile(source,"entry.triad");
    /// <summary>Verifies main uses ordered ssa parameters and no placeholder constants behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MainUsesOrderedSsaParametersAndNoPlaceholderConstants()
    {
        var c = C("func main(b: ti<2>, a: ti<2>) -> ti<2> { return b - a; }");
        Assert.HasCount(2,c.Validated.EntryParameters);
        Assert.AreEqual(new BlockParameter("%v0",I),c.Validated.EntryParameters[0]);
        Assert.AreEqual(new BlockParameter("%v1",I),c.Validated.EntryParameters[1]);
        StringAssert.Contains(c.TirText,"func @main(%v0: ti<2>, %v1: ti<2>) -> ti<2>");
        StringAssert.Contains(c.TirText,"b0:");
        Assert.DoesNotContain(" = const ",c.TirText);
        var vm = new TirInterpreter();
        Assert.AreEqual(new BigInteger(2),vm.RunWithArguments(c.Validated,[N(3),N(1)]).Number);
        Assert.AreEqual(new BigInteger(-2),vm.RunWithArguments(c.Validated,[N(1),N(3)]).Number);
        Assert.ThrowsExactly<OverflowException>(()=>vm.RunWithArguments(c.Validated,[N(4),N(-1)]));
        Assert.AreEqual(BigInteger.Zero,vm.RunWithArguments(c.Validated,[N(1),N(1)]).Number);
        Assert.AreEqual("ArgumentCount",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.Run(c.Validated)).Code);
        var parsed = TirParser.ParseAndValidate(c.TirText);
        Assert.AreEqual(new BigInteger(2),vm.RunWithArguments(parsed,[N(3),N(1)]).Number);
    }
    /// <summary>Verifies values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static IEnumerable<(string Spelling,TirValue Value)> Values()
    {
        yield return ("trit",TirValue.Create(TirType.Trit,-1));
        yield return ("bool",TirValue.Create(TirType.Bool,1));
        yield return ("ti<256>",TirValue.Create(TirType.Ti(256),TirType.Ti(256).MaxValue));
        var f=TirType.Tf(2,2);
        yield return ("tf<2,2>",TirValue.FromFloat(f,TernaryFloat.Finite(f.FloatFormat,1,f.FloatFormat.Emin)));
        yield return ("tf<2,2>",TirValue.FromFloat(f,TernaryFloat.NaN(f.FloatFormat)));
        var d=TirType.Tf(18,9);
        yield return ("float",TirValue.FromFloat(d,TernaryFloat.NegativeInfinity(d.FloatFormat)));
        yield return ("char",TirValue.FromText(TirType.Char,"😀"));
        yield return ("string",TirValue.FromText(TirType.String,"e\u0301\0😀"));
    }
    /// <summary>Verifies all scalar spellings preserve exact values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllScalarSpellingsPreserveExactValues()
    {
        var vm=new TirInterpreter();
        foreach(var (spelling,value) in Values())
        {
            var c=C($"func main(x: {spelling}) -> {spelling} {{ return x; }}");
            Assert.AreEqual(value.Type,c.Validated.EntryParameters[0].Type);
            Assert.AreEqual(value,vm.RunWithArguments(c.Validated,[EntryArgument.FromValue(value)]));
            Assert.AreEqual(value,vm.RunWithArguments(TirParser.ParseAndValidate(c.TirText),[EntryArgument.FromValue(value)]));
        }
    }
    /// <summary>Verifies all array spellings lower to typed buffers and accept empty arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllArraySpellingsLowerToTypedBuffersAndAcceptEmptyArrays()
    {
        var vm=new TirInterpreter();
        foreach(var (spelling,value) in Values())
        {
            var c=C($"func main(x: [{spelling}]) -> {spelling} {{ return x[0]; }}");
            Assert.AreEqual(TirType.Buffer(value.Type),c.Validated.EntryParameters[0].Type);
            var input=EntryArgument.FromArray(value.Type,[value]);
            Assert.AreEqual(value,vm.RunWithArguments(c.Validated,[input],maxCells:1,maxAllocations:1));
            Assert.AreEqual(value,vm.RunWithArguments(TirParser.ParseAndValidate(c.TirText),[input],maxCells:1,maxAllocations:1));
            var count=C($"func main(x: [{spelling}]) -> ti<40> {{ return x.count; }}");
            Assert.AreEqual(BigInteger.Zero,vm.RunWithArguments(count.Validated,[EntryArgument.FromArray(value.Type,[])],maxCells:0,maxAllocations:1).Number);
        }
    }
    /// <summary>Verifies array local mutation does not alter either input behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArrayLocalMutationDoesNotAlterEitherInput()
    {
        var c=C("""
            func main(a: [ti<2>], b: [ti<2>]) -> ti<2> {
                var local: [ti<2>] = a;
                local[0] = 4;
                return local[0] - b[0];
            }
            """);
        var original=new[]{TirValue.Create(I,1)};
        var input=EntryArgument.FromArray(I,original);
        var vm=new TirInterpreter();
        Assert.AreEqual(new BigInteger(3),vm.RunWithArguments(c.Validated,[input,input]).Number);
        Assert.AreEqual(BigInteger.One,original[0].Number);
        original[0]=TirValue.Create(I,2);
        Assert.AreEqual(new BigInteger(2),vm.RunWithArguments(c.Validated,[input,input]).Number);
    }
    /// <summary>Verifies parameters work with loop and imported function behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ParametersWorkWithLoopAndImportedFunction()
    {
        const string lib="public func twice(x: ti<12>) -> ti<12> { return x + x; }";
        var c=TriadCompiler.Compile("""
            import Math
            func main(samples: [ti<12>]) -> ti<12> {
                var total: ti<12> = 0;
                for sample in samples { total += Math.twice(sample); }
                return total;
            }
            ""","Main.triad",_=>lib);
        var t=TirType.Ti(12);
        var vm=new TirInterpreter();
        Assert.AreEqual(new BigInteger(12),vm.RunWithArguments(c.Validated,[EntryArgument.FromArray(t,[TirValue.Create(t,1),TirValue.Create(t,2),TirValue.Create(t,3)])]).Number);
        Assert.AreEqual(BigInteger.Zero,vm.RunWithArguments(c.Validated,[EntryArgument.FromArray(t,[])]).Number);
    }
    /// <summary>Verifies runtime selection remains lazy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RuntimeSelectionRemainsLazy()
    {
        var c=C("func main(s: trit, start: ti<2>) -> ti<2> { return s : start - 1 : 0 : start + 1; }");
        // Executes a local helper step used by the surrounding test scenario.
                EntryArgument Selector(int n)=>EntryArgument.FromValue(TirValue.Create(TirType.Trit,n));
        var vm=new TirInterpreter();
        Assert.AreEqual(BigInteger.Zero,vm.RunWithArguments(c.Validated,[Selector(0),N(4)]).Number);
        Assert.AreEqual(new BigInteger(3),vm.RunWithArguments(c.Validated,[Selector(-1),N(4)]).Number);
        Assert.ThrowsExactly<OverflowException>(()=>vm.RunWithArguments(c.Validated,[Selector(1),N(4)]));
    }
    /// <summary>Verifies runtime operands respect lexical algebra and rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RuntimeOperandsRespectLexicalAlgebraAndRounding()
    {
        var c=C("""
            algebra Consensus extends std for trit {
                override infix & (a: trit, b: trit) -> trit {
                    if a == b { return a; }
                    return 0;
                }
            }
            @algebra(Consensus)
            func main(a: trit, b: trit) -> trit { return a & b; }
            """);
        var vm=new TirInterpreter();
        // Executes a local helper step used by the surrounding test scenario.
                EntryArgument T(int n)=>EntryArgument.FromValue(TirValue.Create(TirType.Trit,n));
        Assert.AreEqual(BigInteger.Zero,vm.RunWithArguments(c.Validated,[T(-1),T(1)]).Number);
        Assert.AreEqual(-BigInteger.One,vm.RunWithArguments(c.Validated,[T(-1),T(-1)]).Number);
        var type=TirType.Tf(2,2);
        // Executes a local helper step used by the surrounding test scenario.
                EntryArgument F(int n)=>EntryArgument.FromValue(TirValue.FromFloat(type,
            FloatRounder.Round(new Rational(n,1),type.FloatFormat,TieMode.EvenRank)));
        foreach(var (mode,expected) in new[]{("evenRank",6),("nearestTiesTowardZero",4)})
        {
            var p=C($"@rounding({mode}) func main(a: tf<2,2>, b: tf<2,2>) -> tf<2,2> {{ return a + b; }}");
            var value=vm.RunWithArguments(p.Validated,[F(4),F(1)]);
            Assert.AreEqual(0,new Rational(expected,1).CompareTo(value.Float!.ToExactRational()));
        }
    }
    /// <summary>Verifies mixed parameters and unused inputs are validated before output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedParametersAndUnusedInputsAreValidatedBeforeOutput()
    {
        var c=C("func main(label: string, v: float, enabled: bool) -> float { print(label); return v; }");
        var t=TirType.Tf(18,9);
        var f=TirValue.FromFloat(t,TernaryFloat.Finite(t.FloatFormat,1,t.FloatFormat.Emin));
        var label=EntryArgument.FromValue(TirValue.FromText(TirType.String,"λ"));
        using var output=new StringWriter();
        var vm=new TirInterpreter();
        var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(c.Validated,[label,EntryArgument.FromValue(f),N(1)],output:output));
        Assert.AreEqual("ArgumentType",error.Code);
        Assert.AreEqual((int?)2,error.ArgumentIndex);
        Assert.AreEqual("",output.ToString());
        Assert.AreEqual(f,vm.RunWithArguments(c.Validated,[label,EntryArgument.FromValue(f),EntryArgument.FromValue(TirValue.Create(TirType.Bool,1))],output:output));
        Assert.AreEqual("λ\n",output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies invalid source signatures and bodies are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("func main(x: ti<2>, x: ti<2>) -> ti<2> { return x; }")]
    [DataRow("func main(x: void) -> void { return; }")]
    [DataRow("func main(x: ti<2>) -> ti<2> { x = 1; return x; }")]
    [DataRow("func main(x: [ti<2>]) -> ti<2> { x[0] = 1; return 0; }")]
    [DataRow("func main(x: [ti<2>]) -> void { x.push(1); }")]
    [DataRow("func main(x: [[ti<2>]]) -> void { return; }")]
    [DataRow("func main(x: [ti<2>]) -> [ti<2>] { return x; }")]
    [DataRow("func main(x: ti<2>) -> ti<2> { return x; }\nprint(0)")]
    [DataRow("func main(x: ti<2>) -> ti<2> { if x == 0 { return x; } }")]
    [DataRow("func main(x: ti<2>) -> ti<2> { return missing; }")]
    public void InvalidSourceSignaturesAndBodiesAreRejected(string source)=>Assert.ThrowsExactly<TriadException>(()=>C(source));
    /// <summary>Verifies nominal types are rejected before erasure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("enum State: ti<2> { idle, active } func main(x: State) -> void { return; }")]
    [DataRow("struct Point { let x: ti<2>; } func main(p: Point) -> void { return; }")]
    public void NominalTypesAreRejectedBeforeErasure(string source)
    {
        var error=Assert.ThrowsExactly<TriadException>(()=>C(source));
        StringAssert.Contains(error.Message,"UnsupportedEntryType");
    }
    /// <summary>Verifies imported nominal types and entry points are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedNominalTypesAndEntryPointsAreRejected()
    {
        var e=Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("import Lib\nfunc main(x: Lib.State) -> void { return; }","Main.triad",_=>"public enum State: ti<2> { idle, active }"));
        StringAssert.Contains(e.Message,"UnsupportedEntryType");
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("import Lib\nreturn 0","Main.triad",_=>"func main(x: ti<2>) -> ti<2> { return x; }"));
    }
    /// <summary>Verifies generic main is still rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GenericMainIsStillRejected()
    {
        var error=Assert.ThrowsExactly<TriadException>(()=>C("protocol Reading { func read() -> ti<12> } func main<T: Reading>(x: T) -> void { return; }"));
        StringAssert.Contains(error.Message,"nongeneric main");
    }
    /// <summary>Verifies native source targets reject parameterized entry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="target">The target the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("REBEL6")]
    [DataRow("RV32I")]
    [DataRow("MacOS_ARM64")]
    public void NativeSourceTargetsRejectParameterizedEntry(string target)
    {
        var error=Assert.ThrowsExactly<NotSupportedException>(()=>C($"@target({target}); func main(x: ti<2>) -> ti<2> {{ return x; }}"));
        StringAssert.Contains(error.Message,"UnsupportedEntryTarget");
    }
    /// <summary>Verifies legacy zero argument tir remains identical behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LegacyZeroArgumentTirRemainsIdentical()
    {
        var expected="func @main() -> ti<12> {\n"+string.Join(Environment.NewLine,new[]{"b0():","    %v0: ti<12> = const 1","    ret %v0","}",""});
        Assert.AreEqual(expected,C("func main() -> ti<12> { return 1; }").TirText);
        Assert.AreEqual(expected,C("return 1").TirText);
    }
}
