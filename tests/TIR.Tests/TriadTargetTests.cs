using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains triad target behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadTargetTests
{
    private const string Main="func main() -> ti<12> { return 3 + 4; }";
    /// <summary>Verifies annotated file selects existing backend behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="target">The target the scenario value supplied by this test or contract helper.</param>
    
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
    /// <summary>Verifies portable compilation does not require target behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PortableCompilationDoesNotRequireTarget()
    {
        var c=TriadCompiler.Compile("func main() -> ti<256> { return 1; }");
        Assert.IsNull(c.Target);
        Assert.ThrowsExactly<ArgumentException>(()=>TriadTargets.EmitAssembly(c));
        Assert.ThrowsExactly<NotSupportedException>(()=>TriadTargets.EmitAssembly(c,TriadTarget.RV32I));
    }
    /// <summary>Verifies target checks reject unsupported widths and instructions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="target">The target the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("REBEL6")]
    [DataRow("RV32I")]
    public void TargetChecksRejectUnsupportedWidthsAndInstructions(string target)
    {
        foreach(string body in new[]{$"func main() -> ti<{(target=="RV32I"?20:13)}> {{ return 1; }}"})
        {
            var error=Assert.ThrowsExactly<NotSupportedException>(()=>TriadCompiler.Compile($"@target({target});"+body));
            StringAssert.Contains(error.Message,$"Target {target}:");
        }
    }
    /// <summary>Verifies invalid file targets fail statically behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="prefix">The prefix the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("@target(RISCV);")]
    [DataRow("@target(rebel6);")]
    [DataRow("@target(0);")]
    [DataRow("@target(REBEL6)")]
    [DataRow("@target(REBEL6, RV32I);")]
    [DataRow("@target(REBEL6); @target(REBEL6);")]
    [DataRow("@target(REBEL6); @target(RV32I);")]
    public void InvalidFileTargetsFailStatically(string prefix)=>Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(prefix+Main));
    /// <summary>Verifies targets are not function or block attributes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
