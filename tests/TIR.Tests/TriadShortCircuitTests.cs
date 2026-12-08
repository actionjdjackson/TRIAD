using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class TriadShortCircuitTests
{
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
