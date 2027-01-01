using Triad.Language;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains complex target behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ComplexTargetTests
{
    /// <summary>Verifies no vm entry path silently accepts complex operations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NoVmEntryPathSilentlyAcceptsComplexOperations()
    {
        var program = TriadCompiler.Compile("return (3 + 4i).real").Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, expandedV5:true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, typedEntry:true));
    }
    /// <summary>Verifies complex buffer requires explicit v6 identity compiler profile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ComplexBufferRequiresExplicitV6IdentityCompilerProfile()
    {
        var program = Triad.Tir.Text.TirParser.ParseAndValidate(
            "func @f() -> ti<12> { entry: %n: ti<12> = const 1 %a: buf<complex> = mem.alloc %n ret %n }");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, expandedV5:true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, expandedV6:true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, typedEntry:true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, expandedV5: true,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, expandedV6: true,
            expandedStaticReclamation: true, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableStringArrayIdentities: true));
        var artifact = ExpandedVmComplexArrayCompilerTests.Compile(program);
        Assert.AreEqual(6, artifact.Image.Version);
        var withoutFlag = new ExpandedVmMachine(artifact.Image);
        Assert.AreEqual(TernaryVmStopReason.Trapped, withoutFlag.Run(10_000));
    }
}
