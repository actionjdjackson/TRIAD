using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains entry native backend behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class EntryNativeBackendTests
{
    /// <summary>Verifies add behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Add() => TirParser.ParseAndValidate("""
        func @add(%a: ti<2>, %b: ti<2>) -> ti<2> {
        entry: %sum: ti<2> = tadd.checked %a, %b ret %sum
        }
        """);
    /// <summary>Verifies experimental register emission preserves legacy guard behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExperimentalRegisterEmissionPreservesLegacyGuard()
    {
        var p=Add();
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(p));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(p));
        string native=NativeRebel6Backend.EmitRegisterEntry(p);
        string r2r=R2RBackend.EmitRegisterEntry(p);
        Assert.AreEqual(native,NativeRebel6Backend.EmitRegisterEntry(p));
        Assert.AreEqual(r2r,R2RBackend.EmitRegisterEntry(p));
        foreach(string source in new[]{native,r2r})
        {
            StringAssert.Contains(source,"entry_count:");
            StringAssert.Contains(source,"entry_range:");
            StringAssert.Contains(source,"overflow:");
            StringAssert.Contains(source,"a4");
            StringAssert.Contains(source,"a0");
            StringAssert.Contains(source,"a1");
        }
        StringAssert.Contains(native,"li.t a2, 14");
        StringAssert.Contains(native,"li.t a2, 15");
        StringAssert.Contains(r2r,"li a1, 14");
        StringAssert.Contains(r2r,"li a1, 15");
        StringAssert.Contains(native,"add.t ");
        StringAssert.Contains(r2r,"add ");
    }
    /// <summary>Verifies experimental register entry rejects unsupported types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("ti<13>")][DataRow("tf<2,2>")][DataRow("char")][DataRow("string")][DataRow("buf<trit>")]
    public void ExperimentalRegisterEntryRejectsUnsupportedTypes(string type)
    {
        var p=TirParser.ParseAndValidate($"func @f(%x: {type}) -> void {{entry: ret}}");
        foreach(Action emit in new Action[]{()=>NativeRebel6Backend.EmitRegisterEntry(p),()=>R2RBackend.EmitRegisterEntry(p)})
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(emit).Message,"UnsupportedEntryTarget");
    }
    /// <summary>Verifies register entry rejects excess arity and r2r buffer body behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RegisterEntryRejectsExcessArityAndR2rBufferBody()
    {
        var p=TirParser.ParseAndValidate("func @f(%a: trit, %b: trit, %c: trit, %d: trit, %e: trit) -> trit {entry: ret %e}");
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.EmitRegisterEntry(p));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.EmitRegisterEntry(p));
        var buffer=TirParser.ParseAndValidate("func @f(%x: ti<2>) -> void {entry: %b: buf<trit> = mem.alloc %x ret}");
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.EmitRegisterEntry(buffer));
    }
    /// <summary>Verifies native aot entry uses compiled signature and shared binder behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NativeAotEntryUsesCompiledSignatureAndSharedBinder()
    {
        var p=TirParser.ParseAndValidate("func @f(%a: buf<tf<2,2>>, %s: string) -> string {entry: ret %s}");
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeAotBackend.EmitCSharp(p));
        string emitted=NativeAotBackend.EmitCSharp(p,withEntry:true);
        StringAssert.Contains(emitted,"TirType.Buffer(TirType.Tf(2,2))");
        StringAssert.Contains(emitted,"EntryArgumentText.ParseSignature(Signature,args");
        StringAssert.Contains(emitted,"EntryBinding.Prepare(Signature,inputs,memory");
        StringAssert.Contains(emitted,"Main(string[] args)");
        Assert.DoesNotContain("TirInterpreter",emitted);
        string directory=Path.Combine(Path.GetTempPath(),"triad-entry-export-"+Guid.NewGuid().ToString("N"));
        try
        {
            NativeAotBackend.WriteProject(p,directory,withEntry:true);
            foreach(string name in new[]{"Program.cs","Native.csproj","EntryArgument.cs","EntryArgumentText.cs","EntryValueFactory.cs","DecimalRational.cs","FloatEntryConversion.cs"})
                Assert.IsTrue(File.Exists(Path.Combine(directory,name)),name);
            Assert.AreEqual(emitted,File.ReadAllText(Path.Combine(directory,"Program.cs")));
        }
        finally {if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
