using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains r6 d behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class R6DTests
{
    /// <summary>Verifies pair uses two stack words and separate status behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("fadd")]
    [DataRow("fsub")]
    [DataRow("fmul")]
    [DataRow("fdiv")]
    public void PairUsesTwoStackWordsAndSeparateStatus(string op)
    {
        var p=TirParser.ParseAndValidate($$"""
            func @f() -> tf<18,9> { entry:
                %x: tf<18,9> = fconst 1, 3, evenrank
                %r: tf<18,9> = {{op}} %x, %x, evenrank
                ret %r }
            """);
        string asm=Rebel6Float27.Emit(p);
        StringAssert.Contains(asm,"sw.t sp, x36, 8");
        StringAssert.Contains(asm,"sw.t sp, x37, 12");
        StringAssert.Contains(asm,"addi.t x11, x36, 0");
        StringAssert.Contains(asm,"addi.t x13, x37, 0");
        StringAssert.Contains(asm,"addi.t x10, x12, 0");
        Assert.AreEqual(asm,Rebel6Float27.Emit(p));
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(p));
    }
    /// <summary>Verifies rejects other formats and arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsOtherFormatsAndArrays()
    {
        var p=TirParser.ParseAndValidate("func @f() -> tf<2,2> {entry: %x: tf<2,2> = fconst nan ret %x }");
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Float27.Emit(p));
        var a=TriadCompiler.Compile("var a: [float] = [1.0]; return a[0];");
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Float27.Emit(a.Validated));
    }
    /// <summary>Verifies budget is checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BudgetIsChecked()
    {
        var p=TriadCompiler.Compile("let x: float = 1.0; return x;").Validated;
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>Rebel6Float27.Emit(p,0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>Rebel6Float27.Emit(p,1000001));
    }
}
