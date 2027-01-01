using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains r6 c2 buffer behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class R6C2BufferTests
{
    /// <summary>Verifies emit checked access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="element">The element the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("bool", 1)]
    [DataRow("trit", -1)]
    [DataRow("ti<1>", 1)]
    [DataRow("ti<12>", -265720)]
    public void EmitCheckedAccess(string element, int value)
    {
        var p = TirParser.ParseAndValidate($$"""
            func @f() -> {{element}} { entry:
                %n: ti<2> = const 2 %i: ti<2> = const 1
                %v: {{element}} = const {{value}}
                %b: buf<{{element}}> = mem.alloc %n
                mem.store %b, %i, %v
                %r: {{element}} = mem.load %b, %i ret %r }
            """);
        var code = NativeRebel6Backend.Emit(p);
        Assert.AreEqual(code, NativeRebel6Backend.Emit(p));
        Assert.AreEqual((long)value, (long)new TirInterpreter().Run(p).Number);
        StringAssert.Contains(code, "sw.t x60, zero, 0");
        StringAssert.Contains(code, "sw.t x63, ");
        StringAssert.Contains(code, "x63, 4");
        StringAssert.Contains(code, "finish:\naddi.t sp, sp, 65536");
        Assert.AreEqual(2, code.Split("jal.t zero, out_of_bounds").Length - 1);
    }
    /// <summary>Verifies no memory overhead on scalar programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NoMemoryOverheadOnScalarPrograms()
    {
        var p = TirParser.Parse("func @f() -> trit {entry: %r: trit = const 1 ret %r}");
        string code = NativeRebel6Backend.Emit(p);
        Assert.DoesNotContain("memory_limit", code);
        Assert.DoesNotContain("sp,", code);
    }
    /// <summary>Verifies reject register entry buffer body behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectRegisterEntryBufferBody()
    {
        var p = TirParser.ParseAndValidate("func @f(%n: ti<2>) -> void {entry: %b: buf<bool> = mem.alloc %n ret}");
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.EmitRegisterEntry(p));
    }
}
