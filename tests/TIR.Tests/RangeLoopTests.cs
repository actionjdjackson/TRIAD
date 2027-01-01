using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains range loop behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class RangeLoopTests
{
    /// <summary>Verifies cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<(string Source,int Expected)> Cases()
    {
        yield return ("var s: ti<12> = 0; for n in 1...24 { s += n; } return s;",300);
        yield return ("var s: ti<12> = 0; for n in 1..<24 { s += n; } return s;",276);
        yield return ("var s: ti<12> = 0; for n in -3...2 { s += n; } return s;",-3);
        yield return ("var s: ti<12> = 0; for n in 3...3 { s += n; } for n in 3..<3 { s += n; } for n in 5...1 { s += n; } for n in 5..<1 { s += n; } return s;",3);
        yield return ("var s: ti<12> = 0; var hi: ti<12> = 5; for n in 1...hi { hi = 1; if n == 2 { continue } s += n; if n == 4 { break } } return s+hi;",9);
        yield return ("var s: ti<12> = 0; for n in 1...3 { for m in 1..<4 { if m == 2 { continue } s += n; if m == 3 { break } } } return s;",12);
        yield return ("for n in 1...3 { return n; } return 0;",1);
        yield return ("var s: ti<12> = 0; let end: ti<1> = 1; for n in -1...end { s++; continue; } return s;",3);
        yield return ("var s: ti<12> = 0; let end: ti<1> = 1; for n in -1..<end { s++; } return s;",2);
        yield return ("var s: ti<12> = 0; let end: ti<1> = 1; for n in end...end { s++; break; } return s;",1);
        yield return ("var s: ti<12> = 0; for n in (1+1)...(5-1) { s += n; } return s;",9);
        yield return ("var s: ti<12> = 0; for n in 1...2 { @algebra(std) { if n == 1 { continue } s += n; } } return s;",2);
    }
    /// <summary>Verifies wrap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static string Wrap(string body)=>"func main() -> ti<12> { "+body+" }";
    /// <summary>Verifies ranges lower to scalar control flow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RangesLowerToScalarControlFlow()
    {
        foreach(var (source,expected) in Cases())
        {
            var c=TriadCompiler.Compile(Wrap(source));
            Assert.IsFalse(c.TirText.Contains("mem.",StringComparison.Ordinal));
            Assert.AreEqual(new BigInteger(expected),new TirInterpreter().Run(c.Validated,maxCells:0,maxAllocations:0).Number,source);
            Assert.AreEqual(new BigInteger(expected),new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)).Number);
        }
    }
    /// <summary>Verifies bounds are evaluated once from left to right behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundsAreEvaluatedOnceFromLeftToRight()
    {
        const string code="var a: [ti<12>] = [3,1]; var s: ti<12> = 0; for n in a.pop...a.pop { s += n; } print(a.count); return s;";
        using var printed=new StringWriter();
        Assert.AreEqual(new BigInteger(6),new TirInterpreter().Run(TriadCompiler.Compile(code).Validated,output:printed).Number);
        Assert.AreEqual("0"+Environment.NewLine,printed.ToString());
    }
    /// <summary>Verifies runtime bounds and standard iteration in custom algebra behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RuntimeBoundsAndStandardIterationInCustomAlgebra()
    {
        const string source="""
            algebra Reverse extends std for ti<12> {
                override infix + (a: ti<12>, b: ti<12>) -> ti<12> {
                    @algebra(std) { return a - b; }
                }
            }
            func main(start: ti<12>, end: ti<12>) -> ti<12> {
                var sum: ti<12> = 0;
                @algebra(Reverse) {
                    for n in start...end { sum += n; }
                }
                return sum;
            }
            """;
        var p=TriadCompiler.Compile(source).Validated;
        foreach(var (lo,hi,expected) in new[]{(1,4,-10),(-3,2,3),(5,1,0),(4,4,-4)})
        {
            // Executes a local helper step used by the surrounding test scenario.
                        EntryArgument Arg(int n)=>EntryArgument.FromValue(TirValue.Create(TirType.Ti(12),n));
            Assert.AreEqual(new BigInteger(expected),new TirInterpreter().RunWithArguments(p,[Arg(lo),Arg(hi)],maxCells:0,maxAllocations:0).Number);
        }
    }
    /// <summary>Verifies inclusive maximum does not overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InclusiveMaximumDoesNotOverflow()
    {
        foreach(int width in new[]{1,12,27,256})
        {
            var max=(BigInteger.Pow(3,width)-1)/2;
            var code=$"let hi: ti<{width}> = {max}; var count: ti<12> = 0; for n in hi...hi {{ count++; continue; }} return count;";
            Assert.AreEqual(BigInteger.One,new TirInterpreter().Run(TriadCompiler.Compile(code).Validated).Number);
        }
    }
    /// <summary>Verifies range body still uses checked arithmetic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RangeBodyStillUsesCheckedArithmetic()
    {
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(TriadCompiler.Compile("let hi: ti<1> = 1; for n in hi...hi { print(n+1); }").Validated));
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(TriadCompiler.Compile("for n in 1...24 { print(n); }").Validated,5,output:TextWriter.Null));
    }
    /// <summary>Verifies invalid ranges are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("for n in 1...2 { n = 2; }")]
    [DataRow("for n in 1...2 {} print(n);")]
    [DataRow("let n: ti<12> = 0; for n in 1...2 {}")]
    [DataRow("let a: ti<1> = 0; let b: ti<2> = 1; for n in a...b {}")]
    [DataRow("let a: trit = 0; for n in a...a {}")]
    [DataRow("for n in true...false {}")]
    [DataRow("for n in 1.5...2 {}")]
    [DataRow("enum E: ti<12> { a = 0, b = 1 } for n in E.a...E.b {}")]
    [DataRow("for n in 1... {}")]
    [DataRow("for n in 1...2...3 {}")]
    [DataRow("let r: ti<12> = 1...2;")]
    public void InvalidRangesAreRejected(string source)=>Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(source));
}
