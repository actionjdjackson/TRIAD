using Triad.Tir;
using Triad.Tir.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Tir.Tests;
/// <summary>Contains char array growth behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class CharArrayGrowthTests
{
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Parse(string type, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{entry: {body}}}");
    /// <summary>Verifies adaptive char replacement respects cell budget behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies protected char mutations require exact types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProtectedCharMutationsRequireExactTypes()
    {
        const string setup = "%n: ti<27> = const 1 %a: buf<char> = mem.alloc %n %v: char = text.const 'A' ";
        foreach (string effect in new[] { "mem.push.adaptive %a,%n ret %v",
            "mem.push.inplace %a,%n ret %v", "%r: ti<27> = mem.pop %a ret %v", "mem.reserve %a,%v ret %v" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse("char", setup + effect)).Code);
    }
}
