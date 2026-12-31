using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;

[TestClass]
public sealed class R6ETests
{
    [TestMethod]
    [DataRow("z + w", "real", 4)]
    [DataRow("z - w", "imag", 6)]
    [DataRow("z * w", "real", 11)]
    [DataRow("z * w", "imag", -2)]
    [DataRow("z / w", "real", -1)]
    [DataRow("z / w", "imag", 2)]
    [DataRow("z.conjugate()", "imag", -4)]
    public void ProjectComponent(string expression,string component,int expected)
    {
        var p=TriadCompiler.Compile($$"""
            let z: complex = 3 + 4i;
            let w: complex = complex(1,-2);
            let result: complex = {{expression}};
            return result.{{component}};
            """).Validated;
        var actual=new TirInterpreter().Run(p).Float!;
        Assert.AreEqual(0,actual.ToExactRational().CompareTo(Triad.Float.Rational.FromInteger(expected)));
        var asm=Rebel6Float27.Emit(p);
        Assert.AreEqual(asm,Rebel6Float27.Emit(p));
        StringAssert.Contains(asm,"sw.t sp, x39,");
    }

    [TestMethod]
    public void RejectPrecisionProfile()
    {
        var p=TriadCompiler.Compile("let z: complexp = complexp(1,2); return z.real;").Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Float27.Emit(p));
    }
}
