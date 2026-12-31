using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;

[TestClass]
public sealed class R6C3Tests
{
    [TestMethod]
    [DataRow("var a: ti<12>[1] = [3]; var b: [ti<12>] = a; a.push(42); return b[1];",42)]
    [DataRow("var a: ti<12>[3=] = [3]; a[1]=4; return a[1]+a[2];",4)]
    [DataRow("var a: [ti<12>] = [7]; var b: [ti<12>] := a; a[0]=8; return b[0];",7)]
    [DataRow("var a: [ti<12>] = [7]; a.push(a); return a.pop;",7)]
    public void DynamicEmissionIsDeterministic(string source,int result)
    {
        var program=TriadCompiler.CompileWithArrayIdentities(source).Validated;
        Assert.AreEqual(result,(int)new TirInterpreter().Run(program).Number);
        var asm=NativeRebel6Backend.EmitDynamic(program);
        StringAssert.Contains(asm,"sw.t");
        Assert.AreEqual(asm,NativeRebel6Backend.EmitDynamic(program));
    }

    [TestMethod]
    public void OriginalEmitterKeepsItsContract()
    {
        var p=TriadCompiler.CompileWithArrayIdentities("var a: ti<12>[2] = []; a.push(1); return a[0];").Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(p));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>NativeRebel6Backend.EmitDynamic(p,0));
    }

    [TestMethod]
    [DataRow("var a: float[2] = []; return a.count;")]
    [DataRow("var a: ti<13>[2] = []; return a.count;")]
    public void RejectUnsupportedPayloads(string source)
    {
        var p=TriadCompiler.CompileWithArrayIdentities(source).Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.EmitDynamic(p));
    }
}
