using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains loop control behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class LoopControlTests
{
    /// <summary>Gets or sets the bodies value used by the surrounding test scenario.</summary>
        internal static string[] Bodies=>[
        "var i: ti<12> = 0; var sum: ti<12> = 0; while i < 10 { i++; if i == 2 { continue } sum += i; if i == 5 { break } } return sum;",
        "var sum: ti<12> = 0; for (var i: ti<12> = 0; i < 6; i++) { if i == 2 { continue } if i == 5 { break } sum += i; } return sum;",
        "var sum: ti<12> = 0; for (var i: ti<12> = 0; i < 3; i++) { for (var j: ti<12> = 0; j < 5; j++) { if j == 1 { continue } if j == 3 { break } sum += 1; } sum += 10; } return sum;",
        "var a: [ti<12>] = [1,2,3,4]; var sum: ti<12> = 0; for n in a { a.push(9); if n == 2 { continue } sum += n; if n == 3 { break } } return sum;",
        "var sum: ti<12> = 0; for c in \"A😀B\" { if c == '😀' { continue } sum++; if c == 'B' { break } } return sum;",
        "var i: ti<1> = 1; for (; true; i++) { break } return 0;",
        "var i: ti<12> = 0; var a: [ti<12>] = [0,1,1]; while a.pop != 0 { i++; if i == 1 { continue } } return i;",
        "var i: ti<12> = 0; while i < 5 { i++; if i <=> 3 { -=> continue; 0=> break; +=> return 9; } } return i;",
        "var a: [ti<12>] = [1]; while true { a.push(2); break } return a.pop;",
        "var i: ti<12> = 0; for (; i < 4; i++) { @algebra(std) { if i == 2 { break } continue } } return i;"
    ];
    /// <summary>Verifies native programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<string> NativePrograms()=>Bodies.Select(Wrap);
    /// <summary>Verifies wrap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Wrap(string body)=>"func main() -> ti<12> { "+body+" }";
    /// <summary>Verifies loops preserve values across all exit and continue paths behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LoopsPreserveValuesAcrossAllExitAndContinuePaths()
    {
        int[] expected=[13,8,36,4,2,0,2,3,2,2];
        for(int i=0;i<Bodies.Length;i++)
        {
            var c=TriadCompiler.Compile(Wrap(Bodies[i]));
            Assert.AreEqual(expected[i],(int)new TirInterpreter().Run(c.Validated,10000).Number,$"case {i}");
            Assert.AreEqual(expected[i],(int)new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText),10000).Number);
        }
    }
    /// <summary>Verifies continue executes counted update but return and break skip it behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ContinueExecutesCountedUpdateButReturnAndBreakSkipIt()
    {
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(TriadCompiler.Compile(Wrap("for (var i: ti<1> = 1; true; i++) { continue } return 0;")).Validated));
        Assert.AreEqual(7,(int)new TirInterpreter().Run(TriadCompiler.Compile(Wrap("for (var i: ti<1> = 1; true; i++) { return 7; } return 0;")).Validated).Number);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(TriadCompiler.Compile(Wrap("while true { continue } return 0;")).Validated,20));
    }
    /// <summary>Verifies callee loops do not replace callers loop context behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CalleeLoopsDoNotReplaceCallersLoopContext()
    {
        var c=TriadCompiler.Compile("func helper() -> void { while true { break } } "+Wrap("var i: ti<12> = 0; while i < 3 { helper(); i++; continue } return i;"));
        Assert.AreEqual(3,(int)new TirInterpreter().Run(c.Validated).Number);
    }
    /// <summary>Verifies enum assignments survive break merges behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EnumAssignmentsSurviveBreakMerges()
    {
        var c=TriadCompiler.Compile("enum State: ti<12> { a = 0, b = 5 } "+Wrap("var s: State = State.a; while true { s = State.b; break } return s.rawValue;"));
        Assert.AreEqual(5,(int)new TirInterpreter().Run(c.Validated).Number);
    }
    /// <summary>Verifies invalid transfers are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("break")]
    [DataRow("continue")]
    [DataRow("while true { break; print(1); } return 0;")]
    [DataRow("while true { continue; print(1); } return 0;")]
    [DataRow("while true { break label; } return 0;")]
    [DataRow("while true { continue 2; } return 0;")]
    [DataRow("let break: ti<12> = 0; return 0;")]
    [DataRow("for (break; true;) {} return 0;")]
    public void InvalidTransfersAreRejected(string body)=>Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Wrap(body)));
    /// <summary>Verifies callee cannot jump into caller loop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="transfer">The transfer the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("break")]
    [DataRow("continue")]
    public void CalleeCannotJumpIntoCallerLoop(string transfer)=>Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("func helper() -> void { "+transfer+" } "+Wrap("while true { helper(); break } return 0;")));
}
