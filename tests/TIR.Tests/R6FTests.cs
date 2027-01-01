using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains r6 f behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class R6FTests
{
    /// <summary>Verifies complex return and trap use both pairs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ComplexReturnAndTrapUseBothPairs()
    {
        var p=TriadCompiler.Compile("return complex(3,-2);").Validated;
        var asm=Rebel6Float27.Emit(p);
        StringAssert.Contains(asm,"addi.t x14, x38, 0");
        StringAssert.Contains(asm,"addi.t x15, x39, 0");
        StringAssert.Contains(asm,"li.t x14, 0");
        StringAssert.Contains(asm,"li.t x15, 0");
    }
    /// <summary>Verifies default fill uses canonical zero and full stride behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="stride">The stride the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("float",8)]
    [DataRow("complex",16)]
    public void DefaultFillUsesCanonicalZeroAndFullStride(string type,int stride)
    {
        var p=TriadCompiler.CompileWithArrayIdentities($"var a: {type}[3=] = []; return a[2];").Validated;
        var asm=Rebel6Float27.Emit(p, dynamicArrays:true);
        StringAssert.Contains(asm,"li.t x79, -9841");
        StringAssert.Contains(asm,$"addi.t x76, x76, {stride}");
        for(int offset=0;offset<stride;offset+=4)
            StringAssert.Contains(asm,$"sw.t x76, {(offset%8==0?"zero":"x79")}, {offset}");
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Float27.Emit(p));
    }
    /// <summary>Verifies reject other payload formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("complexp")]
    [DataRow("floatp")]
    [DataRow("string")]
    public void RejectOtherPayloadFormats(string type)
    {
        var p=TriadCompiler.CompileWithArrayIdentities($"var a: {type}[2] = []; return a.count;").Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Float27.Emit(p,dynamicArrays:true));
    }
}
