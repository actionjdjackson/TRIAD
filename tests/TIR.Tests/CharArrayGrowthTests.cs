using Triad.Tir;
using Triad.Tir.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Tir.Tests;

[TestClass]
public sealed class CharArrayGrowthTests
{
    private static ValidatedProgram Parse(string type, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{entry: {body}}}");

    [TestMethod]
    public void AdaptiveCharReplacementRespectsCellBudget()
    {
        var p = Parse("ti<27>", "%n: ti<27> = const 5 %a: buf<char> = mem.alloc %n " +
            "%v: char = text.const '😀' mem.push.adaptive %a,%v %c: ti<27> = mem.capacity %a ret %c");
        Assert.AreEqual(10L, (long)new TirInterpreter().Run(p, maxCells: 15).Number);
        Assert.AreEqual(8L, (long)new TirInterpreter().Run(p, maxCells: 13).Number);
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p, maxCells: 12)).Code);
    }

    [TestMethod]
    public void ProtectedCharMutationsRequireExactTypesAndRejectReferenceElements()
    {
        const string setup = "%n: ti<27> = const 1 %a: buf<char> = mem.alloc %n %v: char = text.const 'A' ";
        foreach (string effect in new[] { "mem.push.adaptive %a,%n ret %v",
            "mem.push.inplace %a,%n ret %v", "%r: ti<27> = mem.pop %a ret %v", "mem.reserve %a,%v ret %v" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse("char", setup + effect)).Code);
        const string strings = "%n: ti<27> = const 1 %a: buf<string> = mem.alloc %n %v: string = text.const \"A\" ";
        foreach (string effect in new[] { "mem.push.adaptive %a,%v ret %v", "mem.push.inplace %a,%v ret %v",
            "%r: string = mem.pop %a ret %v", "mem.reserve %a,%n ret %v" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse("string", strings + effect)).Code);
    }
}
