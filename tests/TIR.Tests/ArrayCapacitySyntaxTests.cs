using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains array capacity syntax behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ArrayCapacitySyntaxTests
{
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        private static void Check(string code,int expected)
    {
        var c=TriadCompiler.Compile(code);
        foreach(var v in new[]{c.Validated,TirParser.ParseAndValidate(c.TirText)})
            Assert.AreEqual(new BigInteger(expected),new TirInterpreter().Run(v).Number,code);
    }
    /// <summary>Verifies literal runtime and inferred capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LiteralRuntimeAndInferredCapacity()
    {
        Check("var a: float[15] = []; return a.capacity + a.count;",15);
        Check("var a: float[15] = [1.5,2.6,3.7]; return a.capacity + a.count;",18);
        Check("let n: ti<12> = 3; var a: float[n] = [1.5,2.6,3.7]; a.push(4.5); return a.count;",4);
        Check("var a: float[] = [1.5]; a.reserve(15); a.push(2.5); return a.capacity + a.count;",17);
        Check("var a: [float] = []; a.push(1.5); return a.count;",1);
        Check("var a: float[0] = []; a.push(1.5); return a.count;",1);
    }
    /// <summary>Verifies evaluate size once before initializer behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EvaluateSizeOnceBeforeInitializer()
    {
        Check("var ns: [ti<12>] = [5,9]; var a: ti<12>[ns.pop] = [ns.pop]; return a.capacity + ns.count;",9);
        Check("let n: ti<12> = 3; var a: float[n+2!] = []; a.push(1.5); a.pop; return a.capacity;",5);
    }
    /// <summary>Verifies fixed length pads and allows indexed writes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedLengthPadsAndAllowsIndexedWrites()
    {
        Check("var c: float[15=] = [1.5]; c[14]=2.5; return c.count+c.capacity;",30);
        Check("var a: ti<12>[4=] = [1,2]; a[3]=7; return a[0]+a[1]+a[2]+a[3];",10);
        Check("var a: string[3=] = [\"A\"]; return a[2].count;",0);
        Check("let n: ti<12> = 10; var a: float[n=] = []; return a.count;",10);
        Check("var a: float[0=] = []; return a.count;",0);
    }
    /// <summary>Verifies fixed capacity preserves slack across mutations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedCapacityPreservesSlackAcrossMutations()
    {
        Check("var a: float[10!] = [1.5,2.6,3.7]; a.push([2.0,3.0]); a.pop(2); return a.capacity+a.count;",13);
        Check("var a: ti<12>[2!] = [1,2]; a.pop; a.push(5); return a[1];",5);
    }
    /// <summary>Verifies invalid lengths and overflow trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidLengthsAndOverflowTrap()
    {
        foreach(var code in new[]{"var a: float[-1] = [];","var a: float[1=] = [1.5,2.5];","var a: float[1!] = [1.5,2.5];","var a: float[1] = [1.5,2.5];"})
            Assert.AreEqual("InvalidAllocationSize",Assert.ThrowsExactly<MemoryTrapException>(()=>
                new TirInterpreter().Run(TriadCompiler.Compile(code).Validated)).Code);
        foreach(var code in new[]{"var a: float[1!] = [1.5]; a.push(1.5);","var a: float[2!] = []; a.reserve(3);",
            "var a: float[2=] = []; a.pop;","var a: float[2=] = []; a.push(1.5);",
            "var a: float[2=] = []; var b: [float] = a; b.pop(1);",
            "var a: float[1!] = []; a.push([1.0,2.0]);","var a: float[2] = []; a[0]=1.0;"})
            Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>
                new TirInterpreter().Run(TriadCompiler.Compile(code).Validated)).Code);
    }
    /// <summary>Verifies rebinding keeps original limit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RebindingKeepsOriginalLimit()
    {
        Check("var n: ti<12> = 3; var a: ti<12>[n=] = [1]; n=5; a=[2,3]; return a.count+a.capacity;",6);
        Check("var a: float[5!] = []; a=[1.5]; return a.count+a.capacity;",6);
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("var a: float[5!] = []; var b: [float] = []; a=b;"));
    }
    /// <summary>Verifies invalid declarations fail early behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidDeclarationsFailEarly()
    {
        foreach(var code in new[]{"var a: float[true] = [];","var a: float[!] = [];","var a: float[2!!] = [];",
            "var float[15] a = [];","let a: float[1] = []; a.reserve(2);"})
            Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(code));
    }
}
