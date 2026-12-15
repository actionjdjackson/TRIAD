using System.Globalization;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class ParserTests
{
    private static string Wrap(string body, string type = "ti<12>") => $"func @test() -> {type} {{ entry: {body} }}";
    private static TirValue Run(string text) => new TirInterpreter().Run(TirParser.ParseAndValidate(text));

    [TestMethod]
    [DataRow("diamond.tir", "-1")]
    [DataRow("sum.tir", "55")]
    [DataRow("factorial.tir", "3628800")]
    [DataRow("arithmetic.tir", "-1")]
    public void ExampleFilesExecute(string name, string expected)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", name));
        Assert.AreEqual(BigInteger.Parse(expected, CultureInfo.InvariantCulture), Run(text).Number);
    }

    [TestMethod]
    public void InfiniteLoopParsesAndTrapsAtRuntimeBudget()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", "infinite-loop.tir"));
        var program = TirParser.ParseAndValidate(text);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(program, 100));
    }

    [TestMethod]
    [DataRow("tadd.checked", -4)] [DataRow("tsub.checked", -10)]
    [DataRow("tmul.checked", -21)] [DataRow("tdiv.checked", -2)] [DataRow("trem", -1)]
    public void EachBinaryOperationHasExpectedMeaning(string op, int expected) =>
        Assert.AreEqual(new BigInteger(expected), Run(Wrap($"%a: ti<12> = const -7 %b: ti<12> = const +3 %r: ti<12> = {op} %a, %b ret %r")).Number);

    [TestMethod]
    public void UnaryComparisonAndConversions()
    {
        Assert.AreEqual(new BigInteger(7), Run(Wrap("%a: ti<12> = const -7 %r: ti<12> = tneg.checked %a ret %r")).Number);
        Assert.AreEqual(new TirValue(TirType.Trit, -1), Run(Wrap("%a: ti<12> = const -1 %r: trit = tconvert.checked %a ret %r", "trit")));
        Assert.AreEqual(new TirValue(TirType.Ti(1), 1), Run(Wrap("%a: trit = const 1 %r: ti<1> = tconvert.checked %a ret %r", "ti<1>")));
        Assert.AreEqual(new TirValue(TirType.Trit, 0), Run(Wrap("%a: ti<12> = const 1 %r: trit = tcmp3 %a, %a ret %r", "trit")));
    }

    [TestMethod]
    [DataRow("\n")] [DataRow("\r\n")] [DataRow("\r")]
    public void WhitespaceCommentsAndLineEndings(string newline)
    {
        string source = string.Join(newline, "\uFEFF// header", "func @test() -> ti<12> {", "start():", "\t%a: ti<12> = const +42 // comment", "ret %a", "}// eof comment");
        Assert.AreEqual(new BigInteger(42), Run(source).Number);
    }

    [TestMethod]
    public void LiteralLargerThanMachineIntegerIsExact()
    {
        var number = BigInteger.Pow(3, 200);
        Assert.AreEqual(number, Run(Wrap($"%a: ti<256> = const {number.ToString(CultureInfo.InvariantCulture)} ret %a", "ti<256>")).Number);
    }

    [TestMethod]
    [DataRow(2, -1)] [DataRow(5, 0)] [DataRow(9, 1)]
    public void ParsedDiamondMatchesObjectBasedIr(int input, int expected)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", "diamond.tir"));
        var actual = Run(text.Replace("const 2", $"const {input}"));
        Assert.AreEqual(new BigInteger(expected), actual.Number);
        Assert.AreEqual(new TirInterpreter().Run(Examples.Diamond(input)), actual);
    }

    [TestMethod]
    public void SelfLoopArgumentsBindSimultaneously()
    {
        const string text = """
            func @swap() -> ti<4> {
            entry:
                %zero: ti<4> = const 0
                %one: ti<4> = const 1
                %two: ti<4> = const 2
                %three: ti<4> = const 3
                br loop(%one, %two, %zero)
            loop(%x: ti<4>, %y: ti<4>, %i: ti<4>):
                %next: ti<4> = tadd.checked %i, %one
                %cmp: trit = tcmp3 %next, %three
                switch3 %cmp, loop(%y, %x, %next), exit(%y), exit(%x)
            exit(%answer: ti<4>):
                ret %answer
            }
            """;
        Assert.AreEqual(new BigInteger(2), Run(text).Number);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("func @f() -> trit {}")]
    [DataRow("func @f(%x: trit) -> trit {entry(%y: trit): ret %x}")]
    [DataRow("func @f(%x: void) -> trit {entry: ret %x}")]
    [DataRow("func @f() -> trit {entry: ret %x")]
    [DataRow("func @f() -> trit {entry: ret %x} trailing")]
    [DataRow("func @f() -> trit {entry: ret %x} func @g() -> trit {entry: ret %x}")]
    public void MalformedFunctionStructure(string text) => Assert.ThrowsExactly<TirParseException>(() => TirParser.Parse(text));

    [TestMethod]
    [DataRow("%a: ti<0> = const 0 ret %a")]
    [DataRow("%a: ti<257> = const 0 ret %a")]
    [DataRow("%a: ti<9999999999999999999999> = const 0 ret %a")]
    [DataRow("%a: ti<-1> = const 0 ret %a")]
    [DataRow("%a: tlogic = const 0 ret %a")]
    [DataRow("%a: trit<1> = const 0 ret %a")]
    [DataRow("%a: trit = const 0x1 ret %a")]
    [DataRow("%a: trit = const 1.5 ret %a")]
    [DataRow("%a: trit = const - ret %a")]
    [DataRow("%a: trit = const 1 ret %a;")]
    [DataRow("%a: trit = const 0")]
    [DataRow("%a: trit = mystery 0 ret %a")]
    [DataRow("%a: ti<12> = tcmp3 %x, %y ret %a")]
    [DataRow("%a: ti<12> = tadd.checked %x %y ret %a")]
    [DataRow("%a = const 0 ret %a")]
    [DataRow("br exit(%x,)")]
    [DataRow("switch3 %x, a, b")]
    [DataRow("ret %x ret %x")]
    [DataRow("ret %x %a: trit = const 0")]
    [DataRow("ret %x entry: ret %x")]
    [DataRow("ret %x other(%a trit): ret %a")]
    public void MalformedInstructionsAndBlocks(string body) => Assert.ThrowsExactly<TirParseException>(() => TirParser.Parse(Wrap(body)));

    [TestMethod]
    [DataRow("\n")] [DataRow("\r\n")] [DataRow("\r")]
    public void DiagnosticsIncludeExactSourceLineAndColumn(string newline)
    {
        var error = Assert.ThrowsExactly<TirParseException>(() => TirParser.Parse(
            "func @f() -> trit {" + newline + "entry:" + newline + "  %x: trit = nope %x" + newline + "}", "bad.tir"));
        Assert.AreEqual(new SourceLocation("bad.tir", 3, 14), error.Location);
        StringAssert.Contains(error.Message, "Unknown instruction 'nope'");
        var lex = Assert.ThrowsExactly<TirParseException>(() => TirParser.Parse("// comment" + newline + "  $", "lex.tir"));
        Assert.AreEqual(new SourceLocation("lex.tir", 2, 3), lex.Location);
        var eof = Assert.ThrowsExactly<TirParseException>(() => TirParser.Parse("func", "eof.tir"));
        Assert.AreEqual(new SourceLocation("eof.tir", 1, 5), eof.Location);
    }

    [TestMethod]
    [DataRow("ret %missing", "UndefinedValue")]
    [DataRow("%a: ti<12> = const 1 %a: ti<12> = const 2 ret %a", "DuplicateDefinition")]
    [DataRow("%a: ti<12> = tneg.checked %b %b: ti<12> = const 1 ret %a", "UseBeforeDefinition")]
    [DataRow("%a: trit = const 0 ret %a", "ReturnTypeMismatch")]
    [DataRow("%a: ti<1> = const 2 ret %a", "ConstantOutOfRange")]
    [DataRow("br missing", "UnknownTarget")]
    [DataRow("%a: ti<12> = const 1 br exit exit(%p: ti<12>): ret %p", "BranchArgumentCount")]
    [DataRow("%a: trit = const 1 br exit(%a) exit(%p: ti<12>): ret %p", "BranchArgumentType")]
    [DataRow("%a: ti<1> = const 0 switch3 %a, exit, exit, exit exit: ret %a", "TypeMismatch")]
    [DataRow("%a: ti<12> = const 1 ret %a dead: ret %a", "UnreachableBlock")]
    [DataRow("br entry", "EntryPredecessor")]
    public void ParsedProgramsStillRequireFullValidation(string body, string code)
    {
        var program = TirParser.Parse(Wrap(body));
        Assert.AreEqual(code, Assert.ThrowsExactly<TirValidationException>(() => new TirInterpreter().Run(program)).Code);
        Assert.AreEqual(code, Assert.ThrowsExactly<TirValidationException>(() => TirParser.ParseAndValidate(Wrap(body))).Code);
    }

    [TestMethod]
    public void MergeDominanceAndEntryParametersAreValidated()
    {
        const string text = """
            func @bad() -> ti<12> {
            entry:
              %c: trit = const 0
              switch3 %c, left, right, right
            left:
              %x: ti<12> = const 1
              br merge
            right:
              br merge
            merge:
              ret %x
            }
            """;
        Assert.AreEqual("DominanceViolation", Assert.ThrowsExactly<TirValidationException>(() => TirParser.ParseAndValidate(text)).Code);
        Assert.ThrowsExactly<TirParseException>(() =>
            TirParser.ParseAndValidate("func @f() -> trit {entry(%x: trit): ret %x}"));
    }

    [TestMethod]
    public void RuntimeTrapsRemainRuntimeErrors()
    {
        var division = TirParser.ParseAndValidate(Wrap("%a: ti<12> = const 1 %b: ti<12> = const 0 %r: ti<12> = tdiv.checked %a, %b ret %r"));
        Assert.ThrowsExactly<DivideByZeroException>(() => new TirInterpreter().Run(division));
        var narrowing = TirParser.ParseAndValidate(Wrap("%a: ti<12> = const 2 %r: trit = tconvert.checked %a ret %r", "trit"));
        Assert.ThrowsExactly<OverflowException>(() => new TirInterpreter().Run(narrowing));
    }
}
