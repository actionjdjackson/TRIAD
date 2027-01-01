using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad short circuit behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadShortCircuitTests
{
    /// <summary>Verifies truth tables precedence and negation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void TruthTablesPrecedenceAndNegation()
    {
        foreach(bool a in new[]{false,true})foreach(bool b in new[]{false,true})
        foreach(string op in new[]{"&&","||"})
        {
            var c=TriadCompiler.Compile($"func main() -> bool {{ return {a.ToString().ToLowerInvariant()} {op} {b.ToString().ToLowerInvariant()}; }}");
            bool expected=op=="&&"?a&&b:a||b;
            Assert.AreEqual(expected?1:0,(int)new TirInterpreter().Run(c.Validated).Number);
            Assert.AreEqual(expected?1:0,(int)new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)).Number);
        }
        foreach(string expression in new[]{"true || false && false","!false && 1 + 2 == 3","(true || false) && true"})
            Assert.AreEqual(1,(int)new TirInterpreter().Run(TriadCompiler.Compile($"func main() -> bool {{ return {expression}; }}").Validated).Number);
    }
    /// <summary>Verifies skipped calls do not print or trap and taken calls run once behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SkippedCallsDoNotPrintOrTrapAndTakenCallsRunOnce()
    {
        var c=TriadCompiler.Compile("""
            func probe() -> bool { print(7); return true; }
            func trap() -> bool { var x: ti<1> = 1; x++; return true; }
            func main() -> bool {
                let a: bool = false && trap(); let b: bool = true || trap();
                let c: bool = true && probe(); let d: bool = false || probe();
                return !a && b && c && d;
            }
            """);
        using var output=new StringWriter();
        Assert.AreEqual(1,(int)new TirInterpreter().Run(c.Validated,output:output).Number);
        Assert.AreEqual("7\n7\n",output.ToString().Replace("\r\n","\n"));
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(TriadCompiler.Compile("func main() -> bool { var x: ti<1> = 1; return true && x + x == x; }").Validated));
    }
    /// <summary>Verifies array mutations merge across short circuit paths and loop conditions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArrayMutationsMergeAcrossShortCircuitPathsAndLoopConditions()
    {
        var c=TriadCompiler.Compile("""
            func main() -> ti<40> {
                var items: [ti<12>] = [1,2,3];
                let skip: bool = false && items.pop == 3; print(items.count);
                let take: bool = true && items.pop == 3; print(items.count);
                let other: bool = true || items.pop == 2; print(items.count);
                while items.count > 0 && items.pop > 0 { }
                return items.count;
            }
            """);
        using var output=new StringWriter();
        Assert.AreEqual(0,(int)new TirInterpreter().Run(c.Validated,output:output).Number);
        Assert.AreEqual("3\n2\n2\n",output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies boolean and trit operators stay distinct and skipped operands are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expression">The expression the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("false && missing")]
    [DataRow("true || 1")]
    [DataRow("t && true")]
    [DataRow("false || t")]
    [DataRow("true & false")]
    public void BooleanAndTritOperatorsStayDistinctAndSkippedOperandsAreChecked(string expression)
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile($"func main() -> bool {{ let t: trit = 1; return {expression}; }}"));
    }
}
