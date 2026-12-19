using Triad.Tir;
using Triad.Tir.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Tir.Tests;

[TestClass]
public sealed class FloatArrayGrowthTests
{
    private static ValidatedProgram Parse(string type, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{entry: {body}}}");

    [TestMethod]
    public void FloatMutationRequiresExactSupportedFormatAndRejectsLegacyEmission()
    {
        foreach (string type in new[] { "tf<18,9>", "tf<21,6>" })
        {
            string setup = $"%n: ti<27> = const 1 %a: buf<{type}> = mem.alloc %n %v: {type} = fconst 0,1,evenrank ";
            foreach (string effect in new[] { "mem.reserve %a,%n ret %v",
                "mem.push.inplace %a,%v ret %v", $"%r: {type} = mem.pop %a ret %r", "mem.push.adaptive %a,%v ret %v" })
            {
                var p = Parse(type, setup + effect);
                Assert.ThrowsExactly<NotSupportedException>(() => NativeAotBackend.EmitCSharp(p));
            }
            string other = type == "tf<18,9>" ? "tf<21,6>" : "tf<18,9>";
            foreach (string effect in new[] { "mem.push.inplace %a,%w ret %v", "mem.push.adaptive %a,%w ret %v",
                $"%r: {other} = mem.pop %a ret %v", "mem.reserve %a,%v ret %v" })
                Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                    () => Parse(type, setup + $"%w: {other} = fconst 1,1,evenrank " + effect)).Code);
        }
        foreach (string effect in new[] { "mem.push.inplace %a,%v ret %v", "mem.push.adaptive %a,%v ret %v",
            "%r: tf<12,6> = mem.pop %a ret %r", "mem.reserve %a,%n ret %v" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(() =>
                Parse("tf<12,6>", "%n: ti<27> = const 1 %a: buf<tf<12,6>> = mem.alloc %n " +
                    "%v: tf<12,6> = fconst 1,1,evenrank " + effect)).Code);
    }

    [TestMethod]
    public void AdaptiveFloatReplacementHonorsInterpreterCellBudgetAndRefund()
    {
        foreach (string type in new[] { "tf<18,9>", "tf<21,6>" })
        {
            // c=5. Budget 15 permits a double replacement while old capacity is charged;
            // the larger triple would require 20 cells.
            var p = Parse("ti<27>", $"%n: ti<27> = const 5 %a: buf<{type}> = mem.alloc %n " +
                $"%v: {type} = fconst nan mem.push.adaptive %a,%v " +
                "%c: ti<27> = mem.capacity %a ret %c");
            Assert.AreEqual(10L, (long)new TirInterpreter().Run(p, maxCells: 15).Number);
            Assert.AreEqual(8L, (long)new TirInterpreter().Run(p, maxCells: 13).Number);
            Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p, maxCells: 12)).Code);
        }
    }
}
