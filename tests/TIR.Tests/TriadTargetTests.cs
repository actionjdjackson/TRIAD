using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;

[TestClass]
public sealed class TriadTargetTests
{
    private const string Main="func main() -> ti<12> { return 3 + 4; }";

    [TestMethod]
    [DataRow("REBEL6",TriadTarget.REBEL6)]
    [DataRow("RV32I",TriadTarget.RV32I)]
    public void AnnotatedFileSelectsExistingBackend(string name,TriadTarget target)
    {
        var portable=TriadCompiler.Compile(Main);
        var bound=TriadCompiler.Compile($"@target({name});"+Main);
        Assert.AreEqual(target,bound.Target);
        Assert.AreEqual(portable.TirText,bound.TirText);
        Assert.AreEqual(new TirInterpreter().Run(portable.Validated),new TirInterpreter().Run(bound.Validated));
        string expected=target==TriadTarget.REBEL6?NativeRebel6Backend.Emit(bound.Validated):R2RBackend.Emit(bound.Validated);
        Assert.AreEqual(expected,TriadTargets.EmitAssembly(bound));
        Assert.AreEqual(expected,TriadTargets.EmitAssembly(portable,target));
        Assert.AreEqual(expected,TriadTargets.EmitAssembly(bound,target));
        Assert.ThrowsExactly<ArgumentException>(()=>TriadTargets.EmitAssembly(bound,target==TriadTarget.REBEL6?TriadTarget.RV32I:TriadTarget.REBEL6));
    }

    [TestMethod]
    public void PortableCompilationDoesNotRequireTarget()
    {
        var c=TriadCompiler.Compile("func main() -> ti<256> { return 1; }");
        Assert.IsNull(c.Target);
        Assert.ThrowsExactly<ArgumentException>(()=>TriadTargets.EmitAssembly(c));
        Assert.ThrowsExactly<NotSupportedException>(()=>TriadTargets.EmitAssembly(c,TriadTarget.RV32I));
    }

    [TestMethod]
    [DataRow("REBEL6")]
    [DataRow("RV32I")]
    public void TargetChecksRejectUnsupportedWidthsAndInstructions(string target)
    {
        foreach(string body in new[]{"func main() -> ti<13> { return 1; }", "func main() -> ti<12> { return 2 * 3; }"})
        {
            var error=Assert.ThrowsExactly<NotSupportedException>(()=>TriadCompiler.Compile($"@target({target});"+body));
            StringAssert.Contains(error.Message,$"Target {target}:");
        }
    }

    [TestMethod]
    [DataRow("@target(RISCV);")]
    [DataRow("@target(rebel6);")]
    [DataRow("@target(0);")]
    [DataRow("@target(REBEL6)")]
    [DataRow("@target(REBEL6, RV32I);")]
    [DataRow("@target(REBEL6); @target(REBEL6);")]
    [DataRow("@target(REBEL6); @target(RV32I);")]
    public void InvalidFileTargetsFailStatically(string prefix)=>Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(prefix+Main));

    [TestMethod]
    public void TargetsAreNotFunctionOrBlockAttributes()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Main+"@target(REBEL6);"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("func main() -> trit { @target(REBEL6) { return 0; } }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("@algebra(std) @target(REBEL6);"+Main));
        var c=TriadCompiler.Compile("@target(REBEL6); @algebra(std);"+Main);
        Assert.AreEqual(TriadTarget.REBEL6,c.Target);
    }
}
