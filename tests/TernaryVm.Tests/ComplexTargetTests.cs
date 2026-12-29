using Triad.Language;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ComplexTargetTests
{
    [TestMethod]
    public void NoVmEntryPathSilentlyAcceptsComplexOperations()
    {
        var program = TriadCompiler.Compile("return (3 + 4i).real").Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, expandedV5:true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(program, typedEntry:true));
    }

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
