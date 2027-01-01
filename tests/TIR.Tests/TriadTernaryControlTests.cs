using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad ternary control behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadTernaryControlTests
{
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string body,string type="ti<12>")=>TriadCompiler.Compile($"func main() -> {type} {{ {body} }}","control.triad");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string body,string type="ti<12>")=>new TirInterpreter().Run(C(body,type).Validated);
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
        private static void Number(int expected,string body,string type="ti<12>")=>Assert.AreEqual(new BigInteger(expected),Run(body,type).Number);
    /// <summary>Verifies bool values stay typed across declarations merges loops and text round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoolValuesStayTypedAcrossDeclarationsMergesLoopsAndTextRoundTrip()
    {
        var c=C("var enabled: bool = true; var x: ti<12> = 0; while enabled { x = x + 1; enabled = x < 3; } if !enabled { enabled = x == 3; } return enabled;","bool");
        Assert.AreEqual(new TirValue(TirType.Bool,1),new TirInterpreter().Run(c.Validated));
        Assert.AreEqual(new TirValue(TirType.Bool,1),new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)));
        StringAssert.Contains(c.TirText,"bool");
        Number(1,"return true != false;","bool");
        Number(0,"return true == false;","bool");
        Number(0,"return !true;","bool");
        Number(1,"return !false;","bool");
    }
    /// <summary>Verifies all comparison results are first class and three way comparison is ordered behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllComparisonResultsAreFirstClassAndThreeWayComparisonIsOrdered()
    {
        for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
        {
            Number(Math.Sign(a.CompareTo(b)),$"return {a} <=> {b};","trit");
            foreach(string op in new[]{"<","<=",">",">=","==","!="})
            {
                bool expected=op switch {"<"=>a<b,"<="=>a<=b,">"=>a>b,">="=>a>=b,"=="=>a==b,_=>a!=b};
                var result=Run($"let a: trit = {a}; let b: trit = {b}; var r: bool = a {op} b; return r;","bool");
                Assert.AreEqual(new TirValue(TirType.Bool,expected?1:0),result);
            }
        }
        Number(1,"return 1 < 2 == 2 < 3;","bool");
        Number(-1,"return 2 + 3 <=> 2 * 4;","trit");
    }
    /// <summary>Verifies trit activation and inversion cover all states behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TritActivationAndInversionCoverAllStates()
    {
        for(int s=-1;s<=1;s++)
        {
            Number(s==0?9:7,$"let s: trit = {s}; var x: ti<12> = 9; if s {{ x = 7; }} return x;");
            Number(-s,$"let s: trit = {s}; return !s;","trit");
            Number(-s,$"let s: trit = {s}; return -s;","trit");
            Number(s,$"let s: trit = {s}; return +s;","trit");
            Number(s==0?0:1,$"var s: trit = {s}; var n: ti<12> = 0; while s {{ n = n + 1; s = 0; }} return n;");
        }
        Number(1,"return +1;","trit");
    }
    /// <summary>Verifies every arm subset and fallback matches the draft behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EveryArmSubsetAndFallbackMatchesTheDraft()
    {
        string[] labels=["-=>","0=>","+=>"];
        for(int mask=1;mask<8;mask++)for(int sign=-1;sign<=1;sign++)foreach(bool fallback in new[]{false,true})
        {
            if(mask==7&&fallback)continue;
            string arms=string.Join(" ",Enumerable.Range(0,3).Where(i=>(mask&(1<<i))!=0).Select(i=>$"{labels[i]} x = {10+i};"));
            int expected=(mask&(1<<(sign+1)))!=0?11+sign:fallback?99:5;
            string otherwise=fallback?" else { x = 99; }":"";
            Number(expected,$"let s: trit = {sign}; var x: ti<12> = 5; if s {{ {arms} }}{otherwise} return x;");
        }
    }
    /// <summary>Verifies polarity bodies support nested control flow early return and loop carried values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PolarityBodiesSupportNestedControlFlowEarlyReturnAndLoopCarriedValues()
    {
        Number(12,"var n: ti<12> = 0; var total: ti<12> = 0; while n < 3 { if n <=> 1 { -=> { total = total + 2; } 0=> { if true { total = total + 4; } } +=> total = total + 6; } n = n + 1; } return total;");
        for(int s=-1;s<=1;s++)Number(s+2,$"let s: trit = {s}; if s {{ -=> return 1; 0=> return 2; +=> return 3; }}");
        Number(7,"var x: ti<12> = 0; let s: trit = 0; if s { -=> return 2; 0=> x = 7; +=> return 3; } return x;");
    }
    /// <summary>Verifies selection is lazy for division overflow and nested expressions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SelectionIsLazyForDivisionOverflowAndNestedExpressions()
    {
        for(int sign=-1;sign<=1;sign++)
        {
            string[] arms=Enumerable.Range(0,3).Select(i=>i==sign+1?"7":"1 / 0").ToArray();
            Number(7,$"let s: trit = {sign}; return s : {string.Join(" : ",arms)};");
        }
        Number(1,"let s: trit = 0; let max: ti<2> = 4; return s : max + 1 : 1 : max + 1;","ti<2>");
        Number(8,"let s: trit = -1; return s : ((2 <=> 1) : 1 / 0 : 1 / 0 : 8) : 1 / 0 : 1 / 0;");
        Number(5,"return ((1 <=> 2) : 2 : 1 / 0 : 1 / 0) + ((1 <=> 1) : 1 / 0 : 3 : 1 / 0);");
        Number(1,"let s: trit = 1; return s : false : false : true;","bool");
        var c=C("return (4 <=> 5) : 1 : 2 : 3;");
        Assert.AreEqual(1,c.Program.Blocks.Values.SelectMany(b=>b.Instructions).OfType<Cmp3Op>().Count());
        Assert.AreEqual(0,c.Program.Blocks.Values.SelectMany(b=>b.Instructions).OfType<Select3Op>().Count());
    }
    /// <summary>Verifies lazy selection works in loop condition and assignments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LazySelectionWorksInLoopConditionAndAssignments()
    {
        Number(3,"var n: ti<12> = 0; let s: trit = -1; while (s : n < 3 : false : false) { n = n + 1; } return n;");
        Number(9,"var x: ti<12> = 0; let s: trit = 1; x = s : 1 : 2 : 9; return x;");
        Assert.ThrowsExactly<DivideByZeroException>(()=>Run("return (0 <=> 0) : 1 : 1 / 0 : 3;"));
        var loop=C("while true { } return 0;");
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(loop.Validated,30));
    }
    /// <summary>Verifies invalid programs are source errors behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("let s: trit = 0; let b: bool = s; return 0;")]
    [DataRow("let b: bool = true; let s: trit = b; return 0;")]
    [DataRow("let b: bool = 1; return 0;")]
    [DataRow("return !1;")]
    [DataRow("if 1 { return 0; } return 1;")]
    [DataRow("while 1 { } return 0;")]
    [DataRow("if true { -=> return 1; } return 0;")]
    [DataRow("let s: trit = 0; if s { -=> return 1; -=> return 2; } return 0;")]
    [DataRow("let s: trit = 0; if s { -=> return 1; 0=> return 2; +=> return 3; } else { return 0; }")]
    [DataRow("let s: trit = 0; if s { -=> return 1; return 2; } return 0;")]
    [DataRow("let s: trit = 0; if s { let x: ti<12> = 0; 0=> return x; } return 0;")]
    [DataRow("let s: trit = 0; return s : 1 : 2;")]
    [DataRow("return true : 1 : 2 : 3;")]
    [DataRow("return 1 <=> 2 : 1 : 2 : 3;")]
    [DataRow("let s: trit = 0; return s : 1 : true : 3;")]
    [DataRow("let s: trit = 0; return s : missing : 2 : 3;")]
    [DataRow("let s: trit = 0; let x: ti<2> = s : 5 : 2 : 3; return 0;")]
    [DataRow("let x: trit = 1; let y: ti<1> = 1; if x == y { return 0; } return 1;")]
    [DataRow("if true < false { return 0; } return 1;")]
    [DataRow("let s: trit = true <=> false; return 0;")]
    [DataRow("let b: bool = -true; return 0;")]
    public void InvalidProgramsAreSourceErrors(string body)=>Assert.ThrowsExactly<TriadException>(()=>C(body));
    /// <summary>Verifies typed bool tir rejects invalid values and digit operations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedBoolTirRejectsInvalidValuesAndDigitOperations()
    {
        Assert.ThrowsExactly<OverflowException>(()=>TirValue.Create(TirType.Bool,-1));
        Assert.ThrowsExactly<OverflowException>(()=>TirValue.Create(TirType.Bool,2));
        foreach(string text in new[]{
            "func @f() -> bool {entry: %b: bool = const -1 ret %b}",
            "func @f() -> bool {entry: %b: bool = const 2 ret %b}",
            "func @f() -> bool {entry: %b: bool = const 1 %i: ti<1> = const 0 %r: bool = tshr %b, %i ret %r}",
            "func @f() -> trit {entry: %b: bool = const 1 %i: ti<1> = const 0 %r: trit = trit.extract %b, %i ret %r}",
            "func @f() -> bool {entry: %b: bool = const 1 %i: ti<1> = const 0 %d: trit = const 0 %r: bool = trit.insert %b, %i, %d ret %r}",
            "func @f() -> bool {entry: %b: bool = const 1 %r: bool = trit.neg %b ret %r}",
            "func @f() -> bool {entry: %b: bool = const 1 %r: bool = trit.min %b, %b ret %r}",
            "func @f() -> bool {entry: %b: bool = const 1 switch3 %b, a, a, a a: ret %b}",
            "func @f() -> bool {entry: %b: trit = const 1 ret %b}"})
            Assert.ThrowsExactly<TirValidationException>(()=>TirParser.ParseAndValidate(text));
        var invalidConversion=TirParser.ParseAndValidate("func @f() -> bool {entry: %n: trit = const -1 %b: bool = tconvert.checked %n ret %b}");
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(invalidConversion));
        StringAssert.Contains(NativeRebel6Backend.Emit(invalidConversion),"li.t t3, 0");
        StringAssert.Contains(R2RBackend.Emit(invalidConversion),"li t3, 0");
        var memory=TirParser.ParseAndValidate("func @f() -> bool {entry: %n: ti<2> = const 1 %i: ti<2> = const 0 %b: bool = const 1 %buf: buf<bool> = mem.alloc %n mem.store %buf, %i, %b %r: bool = mem.load %buf, %i ret %r}");
        Assert.AreEqual(new TirValue(TirType.Bool,1),new TirInterpreter().Run(memory));
    }
}
