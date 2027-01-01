using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains r6 g behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class R6GTests
{
    /// <summary>Verifies optimized emission is explicit and repeatable behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("let a: float = 1.0; return a + 2.0;")]
    [DataRow("let a: float = 1.0; return a * 2.0;")]
    [DataRow("return complex(1,2) * complex(2,1);")]
    public void OptimizedEmissionIsExplicitAndRepeatable(string source)
    {
        var p=TriadCompiler.Compile(source).Validated;
        string baseline=Rebel6Float27.Emit(p);
        string optimized=Rebel6Float27.Emit(p,optimize:true);
        Assert.AreNotEqual(baseline,optimized);
        Assert.AreEqual(baseline,Rebel6Float27.Emit(p,optimize:false));
        Assert.AreEqual(optimized,Rebel6Float27.Emit(p,optimize:true));
        // Same output/status convention.
        StringAssert.Contains(optimized,"addi.t x11, x36, 0");
        StringAssert.Contains(optimized,"addi.t x13, x37, 0");
        StringAssert.Contains(optimized,"addi.t x10, x12, 0");
    }
    /// <summary>Verifies array profile and format gates remain in force behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArrayProfileAndFormatGatesRemainInForce()
    {
        var p=TriadCompiler.CompileWithArrayIdentities("var a: float[3=] = [1.0]; return a[0] * a[1];").Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Float27.Emit(p,optimize:true));
        StringAssert.Contains(Rebel6Float27.Emit(p,dynamicArrays:true,optimize:true),"li.t x56, 774840978");
        var bad=TriadCompiler.Compile("var x: floatp = 1.25; return x;").Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Float27.Emit(bad,optimize:true));
    }
    /// <summary>Verifies non arithmetic emission is unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NonArithmeticEmissionIsUnchanged()
    {
        var p=TriadCompiler.Compile("let a: float = 1.0; return a;").Validated;
        Assert.AreEqual(Rebel6Float27.Emit(p),Rebel6Float27.Emit(p,optimize:true));
    }
}
