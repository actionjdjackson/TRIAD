using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains rebel6 compat control flow behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class Rebel6CompatControlFlowTests
{
    /// <summary>Verifies cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<(ValidatedProgram Program,BigInteger? Expected)> Cases()
    {
        foreach(var (expression,expected) in new[]{("false && trap()",0),("true || trap()",1),("true || false && false",1),("false || true && true",1)})
            yield return (TriadCompiler.Compile($"func trap() -> bool {{ var x: ti<1> = 1; x++; return true; }} func main() -> bool {{ return {expression}; }}").Validated,expected);
        for(int sign=-1;sign<=1;sign++)
        {
            yield return (TriadCompiler.Compile($$"""
                func main() -> ti<12> {
                    let sign: trit = {{sign}}
                    var result: ti<12> = 0
                    if sign {
                        -=> result = 10
                        0=> result = 20
                        +=> result = 30
                    }
                    return result + 1
                }
                """).Validated,21+10*sign);
            yield return (TriadCompiler.Compile($$"""
                func main() -> ti<1> {
                    let sign: trit = {{sign}}
                    let one: ti<1> = 1
                    return sign : one + one : 0 : one + one
                }
                """).Validated,sign==0?BigInteger.Zero:null);
            yield return (TirParser.ParseAndValidate($$"""
                func @f() -> ti<12> {
                entry: %s: trit = const {{sign}} %a: ti<12> = const 1 %b: ti<12> = const 2
                    switch3 %s, merge(%b, %a), merge(%a, %b), merge(%b, %b)
                merge(%x: ti<12>, %y: ti<12>): %r: ti<12> = tsub.checked %x, %y ret %r
                }
                """),sign<0?1:sign==0?-1:0);
        }
        foreach(string op in new[]{"<","<=",">",">=","==","!="})
        foreach(int a in new[]{-1,0,1})foreach(int b in new[]{-1,0,1})
        {
            bool expected=op switch {"<"=>a<b,"<="=>a<=b,">"=>a>b,">="=>a>=b,"=="=>a==b,_=>a!=b};
            yield return (TriadCompiler.Compile($"func main() -> bool {{ return {a} {op} {b} }}").Validated,expected?1:0);
        }
        foreach(bool condition in new[]{false,true})
            yield return (TriadCompiler.Compile($$"""
                func main() -> ti<12> {
                    var result: ti<12> = 0
                    if {{condition.ToString().ToLowerInvariant()}} { result = 7 } else { result = 9 }
                    if result > 8 { return 3 }
                    return result
                }
                """).Validated,condition?7:3);
        foreach(int sign in new[]{-1,0,1})
        {
            BigInteger limit=TirType.Ti(19).MaxValue;
            yield return (TirParser.ParseAndValidate($$"""
                func @f() -> trit { entry: %a: ti<19> = const {{sign*limit}} %b: ti<19> = const 0
                %r: trit = tcmp3 %a, %b ret %r }
                """),sign);
        }
        yield return (TirParser.ParseAndValidate("func @f() -> trit { entry: %a: ti<12> = const 2 %r: trit = tconvert.checked %a ret %r }"),null);
        yield return (TirParser.ParseAndValidate("func @f() -> ti<19> { entry: %a: ti<19> = const -581130733 %r: ti<19> = tneg.checked %a ret %r }"),TirType.Ti(19).MaxValue);
    }
    /// <summary>Verifies comparisons branches and merge values match independent answers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ComparisonsBranchesAndMergeValuesMatchIndependentAnswers()
    {
        foreach(var (program,expected) in Cases())
        {
            var result=Rebel6Rv32CompatBackend.Compile(program);
            bool expectedOverflow=expected is null;
            Assert.AreEqual(expectedOverflow,result.ExpectedOverflow);
            if(expected is not null)Assert.AreEqual(expected.Value,result.ExpectedValue!.Value.Number);
        }
    }
    /// <summary>Verifies branch copies no longer reserve one register per parameter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void BranchCopiesNoLongerReserveOneRegisterPerParameter()
    {
        string definitions=string.Join(" ",Enumerable.Range(0,9).Select(i=>$"%v{i}: ti<12> = const {i}"));
        string parameters=string.Join(", ",Enumerable.Range(0,6).Select(i=>$"%p{i}: ti<12>"));
        var p=TirParser.ParseAndValidate($"func @f() -> ti<12> {{ entry: {definitions} br merge(%v0,%v1,%v2,%v3,%v4,%v5) merge({parameters}): ret %p0 }}");
        Assert.AreEqual(BigInteger.Zero,Rebel6Rv32CompatBackend.Compile(p).ExpectedValue!.Value.Number);
    }
    /// <summary>Verifies large graphs are rejected before reference execution behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LargeGraphsAreRejectedBeforeReferenceExecution()
    {
        var blocks=Enumerable.Range(0,65).ToDictionary(i=>"b"+i,i=>new TirBlock([],i==0?[new ConstOp("%v",TirValue.Create(TirType.Ti(12),1))]:[],i==64?new Return("%v"):new Branch(new("b"+(i+1),[]))));
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Rv32CompatBackend.Emit(new TirProgram("b0",TirType.Ti(12),blocks)));
    }
    /// <summary>Verifies malformed branch ir cannot reach emitter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("func @f() -> ti<12> { entry: br missing }")]
    [DataRow("func @f() -> ti<12> { entry: %v: trit = const 0 br merge(%v) merge(%x: ti<12>): ret %x }")]
    [DataRow("func @f() -> ti<12> { entry: br merge merge(%x: ti<12>): ret %x }")]
    public void MalformedBranchIrCannotReachEmitter(string text)=>Assert.ThrowsExactly<TirValidationException>(()=>Rebel6Rv32CompatBackend.Emit(TirParser.Parse(text)));
}
