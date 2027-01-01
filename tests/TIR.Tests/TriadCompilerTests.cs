using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadCompilerTests
{
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string body,string type="ti<12>")=>TriadCompiler.Compile($"func main() -> {type} {{ {body} }}","test.triad");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Run(string body,string type="ti<12>")=>new TirInterpreter().Run(C(body,type).Validated).Number;
    /// <summary>Verifies sum loop returns55 and both backends accept it behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SumLoopReturns55AndBothBackendsAcceptIt()
    {
        var c=C("var total: ti<12> = 0; var i: ti<12> = 1; while i <= 10 { total = total + i; i = i + 1; } return total;");
        Assert.AreEqual(new BigInteger(55),new TirInterpreter().Run(c.Validated).Number);
        Assert.AreEqual(new BigInteger(55),new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)).Number);
        Assert.IsGreaterThan(0,c.Program.Blocks.Values.Sum(b=>b.Parameters.Count));
        _=R2RBackend.Emit(c.Validated);_=NativeRebel6Backend.Emit(c.Validated);
    }
    /// <summary>Verifies every comparison and diamond arm matches host arithmetic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EveryComparisonAndDiamondArmMatchesHostArithmetic()
    {
        foreach(string op in new[]{"<","<=",">",">=","==","!="})
        for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
        {
            bool truth=op switch {"<"=>a<b,"<="=>a<=b,">"=>a>b,">="=>a>=b,"=="=>a==b,_=>a!=b};
            Assert.AreEqual(new BigInteger(truth?7:9),Run($"var r: ti<12> = 0; if {a} {op} {b} {{ r = 7; }} else {{ r = 9; }} return r;"));
        }
    }
    /// <summary>Verifies nested loops and branches match independent reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NestedLoopsAndBranchesMatchIndependentReference()
    {
        for(int n=0;n<8;n++)
        {
            int expected=0;
            for(int i=0;i<n;i++)for(int j=0;j<i;j++)expected+=i==3?2:1;
            Assert.AreEqual(new BigInteger(expected),Run($$"""
                var total: ti<12> = 0;
                var i: ti<12> = 0;
                while i < {{n}} {
                    var j: ti<12> = 0;
                    while j < i {
                        if i == 3 { total = total + 2; } else { total = total + 1; }
                        j = j + 1;
                    }
                    i = i + 1;
                }
                return total;
                """));
        }
    }
    /// <summary>Verifies zero iteration loop preserves initial value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ZeroIterationLoopPreservesInitialValue()=>Assert.AreEqual(new BigInteger(7),Run("var x: ti<12> = 7; while x < 0 { x = x + 1; } return x;"));
    /// <summary>Verifies one returning arm and no else keep live path behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void OneReturningArmAndNoElseKeepLivePath()
    {
        Assert.AreEqual(new BigInteger(4),Run("var x: ti<12> = 1; if x == 0 { return 9; } else { x = 4; } return x;"));
        Assert.AreEqual(new BigInteger(1),Run("var x: ti<12> = 1; if x == 0 { x = 9; } return x;"));
        Assert.AreEqual(new BigInteger(8),Run("if 1 == 1 { return 8; } else { return 9; }"));
    }
    /// <summary>Verifies return inside loop and sequential updates behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ReturnInsideLoopAndSequentialUpdates()
    {
        Assert.AreEqual(new BigInteger(3),Run("var x: ti<12> = 0; while x < 10 { if x == 3 { return x; } x = x + 1; } return 99;"));
        Assert.AreEqual(new BigInteger(6),Run("var x: ti<12> = 2; x = x + 1; x = x + x; return x;"));
    }
    /// <summary>Verifies arithmetic precedence unary and remainder behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ArithmeticPrecedenceUnaryAndRemainder()
    {
        Assert.AreEqual(new BigInteger(-1),Run("return -(2 + 3) * 4 / 3 % 5;"));
        Assert.AreEqual(new BigInteger(14),Run("return 2 + 3 * 4;"));
        Assert.AreEqual(new BigInteger(5),Run("return 10 - 3 - 2;"));
    }
    /// <summary>Verifies literal context wide integers and numerical trit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LiteralContextWideIntegersAndNumericalTrit()
    {
        Assert.AreEqual(-BigInteger.One,Run("return -1;","trit"));
        Assert.AreEqual(new BigInteger(4),Run("return 4;","ti<2>"));
        var n=(BigInteger.Pow(3,100)-1)/2;
        Assert.AreEqual(n,Run($"return {n};","ti<100>"));
        Assert.AreEqual(BigInteger.One,Run("let x: trit = -1; if x < 0 { return 1; } else { return 0; }","trit"));
    }
    /// <summary>Verifies runtime overflow division and limit remain traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void RuntimeOverflowDivisionAndLimitRemainTraps()
    {
        Assert.ThrowsExactly<OverflowException>(()=>Run("let x: ti<2> = 4; return x + 1;","ti<2>"));
        Assert.ThrowsExactly<DivideByZeroException>(()=>Run("return 3 / 0;"));
        var c=C("while 1 == 1 { } return 0;");
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(c.Validated,20));
    }
    /// <summary>Verifies invalid source has frontend diagnostic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("return missing;")]
    [DataRow("let x: ti<12> = 1; x = 2; return x;")]
    [DataRow("var x: ti<12> = 1; let x: ti<12> = 2; return x;")]
    [DataRow("let x: ti<12> = 1; if x == 1 { let x: ti<12> = 2; } return x;")]
    [DataRow("if 1 == 1 { let y: ti<12> = 2; } return y;")]
    [DataRow("let x: ti<2> = 1; return x;")]
    [DataRow("let x: trit = 1; let y: ti<1> = x; return 0;")]
    [DataRow("let x: ti<2> = 5; return 0;")]
    [DataRow("return 1 < 2;")]
    [DataRow("let a: trit = 1; let b: ti<1> = 1; if a == b { return 1; } return 0;")]
    [DataRow("if 1 < 2 < 3 { return 1; } return 0;")]
    [DataRow("if 1 == 1 { return 1; }")]
    [DataRow("return 1; return 2;")]
    [DataRow("let x: ti<0> = 1; return 0;")]
    [DataRow("let x: ti<257> = 1; return 0;")]
    [DataRow("let x: ti<12> = x; return x;")]
    [DataRow("return \"hello\";")]
    [DataRow("return 'x';")]
    [DataRow("let x: ti<12> = 1 return x;")]
    public void InvalidSourceHasFrontendDiagnostic(string body)=>Assert.ThrowsExactly<TriadException>(()=>C(body));
    /// <summary>Verifies diagnostics include original source location behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DiagnosticsIncludeOriginalSourceLocation()
    {
        var e=Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("func main() -> ti<12> {\n return missing;\n}","sample.triad"));
        StringAssert.Contains(e.Message,"sample.triad(2,9)");
    }
    /// <summary>Verifies nesting and long expression are rejected without stack overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NestingAndLongExpressionAreRejectedWithoutStackOverflow()
    {
        Assert.ThrowsExactly<TriadException>(()=>C("return "+new string('(',200)+"1"+new string(')',200)+";"));
        Assert.ThrowsExactly<TriadException>(()=>C("return "+string.Join("+",Enumerable.Repeat("1",1000))+";"));
    }
    /// <summary>Verifies deterministic compilation and unsupported backend diagnostic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DeterministicCompilationAndUnsupportedBackendDiagnostic()
    {
        Assert.AreEqual(C("return 2 + 3;").TirText,C("return 2 + 3;").TirText);
        var c=C("return 2 * 3;");
        Assert.AreEqual(new BigInteger(6),new TirInterpreter().Run(c.Validated).Number);
        _=NativeRebel6Backend.Emit(c.Validated);
        _=R2RBackend.Emit(c.Validated);
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(C("return 1;","ti<13>").Validated));
    }
}
