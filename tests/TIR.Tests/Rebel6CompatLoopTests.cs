using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains rebel6 compat loop behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class Rebel6CompatLoopTests
{
    /// <summary>Verifies source behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Source(string body)=>TriadCompiler.Compile("func main() -> ti<12> { "+body+" }").Validated;
    /// <summary>Verifies cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<(ValidatedProgram Program,int Budget,BigInteger? Expected,int Status)> Cases()
    {
        yield return (Source("var total: ti<12> = 0; for (var i: ti<12> = 1; i <= 10; i++) { total += i; } return total;"),1000,55,0);
        yield return (Source("var total: ti<12> = 0; var i: ti<12> = 1; while i <= 10 { total += i; i++; } return total;"),1000,55,0);
        yield return (Source("var i: ti<12> = 4; while i < 0 { i++; } return i;"),1000,4,0);
        yield return (Source("var i: ti<12> = 0; while i < 4 { i++; continue } return i;"),1000,4,0);
        yield return (Source("var i: ti<12> = 0; for (; i < 4; i++) { continue } return i;"),1000,4,0);
        yield return (Source("var i: ti<12> = 0; while true { i = 7; break } return i;"),1000,7,0);
        yield return (Source("for (var i: ti<1> = 1; true; i++) { break } return 9;"),1000,9,0);
        yield return (Source("for (var i: ti<1> = 1; true; i++) { continue } return 0;"),1000,null,1);
        yield return (Source("while true { continue } return 0;"),17,null,2);
        // Simultaneous self-loop parameter swaps expose destructive sequential copies.
        foreach(int iterations in new[]{0,1,2,3,6})
            yield return (TirParser.ParseAndValidate($$"""
                func @swap() -> ti<12> {
                entry: %a: ti<12> = const 1 %b: ti<12> = const 2 %n: ti<12> = const {{iterations}}
                    %z: ti<12> = const 0 %one: ti<12> = const 1 br loop(%a,%b,%n)
                loop(%x: ti<12>,%y: ti<12>,%left: ti<12>):
                    %cmp: trit = tcmp3 %left,%z switch3 %cmp,exit,exit,body
                body: %next: ti<12> = tsub.checked %left,%one br loop(%y,%x,%next)
                exit: %answer: ti<12> = tsub.checked %x,%y ret %answer
                }
                """),1000,iterations%2==0?-1:1,0);
        yield return (TirParser.ParseAndValidate("""
            func @nested() -> ti<12> {
            entry: %z: ti<12> = const 0 %one: ti<12> = const 1 %two: ti<12> = const 2 br outer(%z,%z)
            outer(%i: ti<12>,%total: ti<12>): %oc: trit = tcmp3 %i,%two switch3 %oc,innerStart,done,done
            innerStart: br inner(%z,%total)
            inner(%j: ti<12>,%sum: ti<12>): %ic: trit = tcmp3 %j,%two switch3 %ic,body,outerNext,outerNext
            body: %nextJ: ti<12> = tadd.checked %j,%one %nextSum: ti<12> = tadd.checked %sum,%one br inner(%nextJ,%nextSum)
            outerNext: %nextI: ti<12> = tadd.checked %i,%one br outer(%nextI,%sum)
            done: ret %total
            }
            """),1000,4,0);
        var simple=TirParser.ParseAndValidate("func @f() -> ti<12> { entry: %v: ti<12> = const 9 ret %v }");
        yield return (simple,1,null,2);yield return (simple,2,9,0);
        var overflow=TirParser.ParseAndValidate("func @f() -> ti<1> { entry: %one: ti<1> = const 1 %r: ti<1> = tadd.checked %one,%one ret %r }");
        yield return (overflow,1,null,2);yield return (overflow,2,null,1);
        var endless=TirParser.ParseAndValidate("func @f() -> ti<12> { entry: br loop loop: br loop }");
        foreach(int budget in new[]{1,2,20})yield return (endless,budget,null,2);
    }
    /// <summary>Verifies loops and trap precedence match independent expectations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LoopsAndTrapPrecedenceMatchIndependentExpectations()
    {
        foreach(var (program,budget,expected,expectedStatus) in Cases())
        {
            var artifact=Rebel6Rv32CompatBackend.Compile(program,budget);
            Assert.AreEqual(expectedStatus,artifact.ExpectedStatus);
            if(expected is not null)Assert.AreEqual(expected.Value,artifact.ExpectedValue!.Value.Number);
            else Assert.IsNull(artifact.ExpectedValue);
        }
    }
    /// <summary>Verifies invalid budgets fail before execution behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(1000001)]
    public void InvalidBudgetsFailBeforeExecution(int budget)=>Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>Rebel6Rv32CompatBackend.Compile(Source("return 0;"),budget));
}
