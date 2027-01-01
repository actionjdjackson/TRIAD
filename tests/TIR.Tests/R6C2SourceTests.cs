using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains r6 c2 source behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class R6C2SourceTests
{
    /// <summary>Verifies targeted loop preserves the snapshot behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void TargetedLoopPreservesTheSnapshot()
    {
        var c = TriadCompiler.Compile("""
            @target(REBEL6);
            var a: [ti<12>] = [1,2,3];
            var s: ti<12> = 0;
            for n in a { a[2] = 9; s += n; }
            return s;
            """);
        Assert.AreEqual(6L, (long)new TirInterpreter().Run(c.Validated).Number);
        var asm = TriadTargets.EmitAssembly(c);
        StringAssert.Contains(asm, "lw.t x65, x64, 4");
        Assert.AreEqual(NativeRebel6Backend.Emit(c.Validated), asm);
    }
    /// <summary>Verifies reject unproven wide values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("%v: ti<40> = const 265721")]
    [DataRow("%v: ti<40> = const -265721")]
    [DataRow("%v: ti<40> = tadd.checked %n, %n")]
    [DataRow("%v: ti<40> = tmul.checked %n, %n")]
    [DataRow("%v: ti<40> = tsub.checked %n, %n")]
    public void RejectUnprovenWideValues(string op)
    {
        var p = TirParser.ParseAndValidate($$"""
            func @f() -> trit { entry:
                %n: ti<40> = const 2 %b: buf<trit> = mem.alloc %n
                {{op}} %x: trit = mem.load %b, %v ret %x }
            """);
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.Emit(p));
    }
    /// <summary>Verifies no widening of ordinary return types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NoWideningOfOrdinaryReturnTypes()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<40> { entry:
                %n: ti<40> = const 3 %b: buf<trit> = mem.alloc %n
                %len: ti<40> = mem.len %b ret %len }
            """);
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.Emit(p));
    }
}
