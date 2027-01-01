using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains string operation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class StringOperationTests
{
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string body,string type="string")=>TriadCompiler.Compile($"func main() -> {type} {{ {body} }}","strings.triad");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string body,string type="string")=>new TirInterpreter().Run(C(body,type).Validated,output:TextWriter.Null);
    /// <summary>Gets or sets the native programs value used by the surrounding test scenario.</summary>
        internal static string[] NativePrograms=>[
        """func main() -> string { let name: string = "Jacob"; var myString: string = "Hello, {name}, how are you?" + " " + "No, really, {name}, how are you?"; return myString; }""",
        """func main() -> string { let n: ti<12> = 4; return "n={n}, next={n + 1}, flag={true}, char={'😀'}"; }""",
        """func main() -> string { let name: string = "Jacob"; return "{{name}} / {{{name}}} / \u{7B}literal\u{7D}"; }""",
        """func main() -> string { var a: [ti<12>] = [1,2,3]; let result: string = "{a.pop}, {a.pop}, left={a}"; return result; }""",
        """func main() -> string { let name: string = "Jacob"; return "outer {"inner {name}"} and {"}}"}"; }""",
        """func main() -> ti<40> { return "A😀e\u{301}".count; }""",
        """func main() -> char { return "A😀B"[1]; }""",
        """func main() -> bool { return "\u{10000}" > "\u{E000}"; }""",
        """func main() -> trit { return "abc" <=> "abcd"; }""",
        """func main() -> string { var s: string = "A😀B"; var result: string = ""; for c in s { result += "[{c}]"; s = "changed"; } return result; }""",
        """func main() -> char { return ""[0]; }""",
        """func main() -> char { return "a"[-1]; }""",
        """func main() -> char { return "a"[1]; }""",
        """func main() -> string { let sign: trit = 0; return "{sign : "neg" : "zero" : "pos"}"; }""",
        """func main() -> string { let f: tf<18,9> = 1.0 / 3.0; return "third={f}; nan={tf<18,9>.nan}"; }""",
        """func main() -> bool { return "é" == "e\u{301}"; }""",
        """func main() -> string { let values: [string] = ["a,b", "x\ny"]; return "{values}"; }""",
        """func main() -> string { let f: tf<18,9> = 1.0 / 3.0; let a: [tf<18,9>] = [f, tf<18,9>.nan]; print(f); print(a); print(a.toString(.exact)); return "{f.toString()} / {f.toString(.exact)} / {a.toString(.decimal)}"; }"""
    ];
    /// <summary>Verifies decimal and exact formatting agree across print interpolation and arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DecimalAndExactFormattingAgreeAcrossPrintInterpolationAndArrays()
    {
        var c=TriadCompiler.Compile(NativePrograms[^1]);
        using var output=new StringWriter();
        var result=new TirInterpreter().Run(c.Validated,output:output);
        Assert.AreEqual("0.3333333333 / 1/3 / [0.3333333333, nan]",result.Text);
        Assert.AreEqual("0.3333333333\n[0.3333333333, nan]\n[1/3, nan]\n",output.ToString().Replace("\r\n","\n"));
        Assert.AreEqual(result,new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText),output:TextWriter.Null));
    }
    /// <summary>Verifies invalid formatting modes are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expression">The expression the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("f.toString(.unknown)")]
    [DataRow("f.toString(exact)")]
    [DataRow("f.toString(.exact, .decimal)")]
    public void InvalidFormattingModesAreRejected(string expression)=>
        Assert.ThrowsExactly<TriadException>(()=>C($"let f: tf<18,9> = 1.0; return {expression};"));
    /// <summary>Verifies users exact example works behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void UsersExactExampleWorks()
    {
        var c=TriadCompiler.Compile(NativePrograms[0]);
        Assert.AreEqual("Hello, Jacob, how are you? No, really, Jacob, how are you?",new TirInterpreter().Run(c.Validated).Text);
    }
    /// <summary>Verifies placeholders evaluate once in order and can format arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PlaceholdersEvaluateOnceInOrderAndCanFormatArrays()
    {
        Assert.AreEqual("3, 2, left=[1]",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[3]).Validated).Text);
        Assert.AreEqual("n=4, next=5, flag=true, char=😀",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[1]).Validated).Text);
        Assert.AreEqual("[\"a,b\", \"x\\ny\"]",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[16]).Validated).Text);
        Assert.AreEqual("third=0.3333333333; nan=nan",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[14]).Validated).Text);
    }
    /// <summary>Verifies literal braces unicode escapes and nested strings are unambiguous behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LiteralBracesUnicodeEscapesAndNestedStringsAreUnambiguous()
    {
        Assert.AreEqual("{name} / {Jacob} / {literal}",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[2]).Validated).Text);
        Assert.AreEqual("outer inner Jacob and }",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[4]).Validated).Text);
        Assert.AreEqual("zero",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[13]).Validated).Text);
        Assert.AreEqual("{name}",Run("return \"\\u007Bname\\u007D\";").Text);
    }
    /// <summary>Verifies strings count index and iterate unicode scalars behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void StringsCountIndexAndIterateUnicodeScalars()
    {
        Assert.AreEqual(new BigInteger(4),Run("return \"A😀e\\u{301}\".count;","ti<40>").Number);
        Assert.AreEqual("😀",Run("return \"A😀B\"[1];","char").Text);
        Assert.AreEqual("\u0301",Run("return \"e\\u{301}\"[1];","char").Text);
        Assert.AreEqual("[A][😀][B]",new TirInterpreter().Run(TriadCompiler.Compile(NativePrograms[9]).Validated).Text);
        Assert.AreEqual("",Run("var result: string = \"\"; for c in \"\" { result += \"unexpected\"; } return result;").Text);
    }
    /// <summary>Verifies comparisons use scalar order and do not normalize behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ComparisonsUseScalarOrderAndDoNotNormalize()
    {
        foreach(string op in new[]{"<","<=",">",">=","==","!=","<=>"})
        {
            var result=Run($"return \"\\u{{10000}}\" {op} \"\\u{{E000}}\";",op=="<=>"?"trit":"bool");
            Assert.AreEqual(new BigInteger(op is ">" or ">=" or "!=" or "<=>"?1:0),result.Number,op);
        }
        Assert.AreEqual(BigInteger.Zero,Run("return \"é\" == \"e\\u{301}\";","bool").Number);
        Assert.AreEqual(-BigInteger.One,Run("return 'A' <=> '😀';","trit").Number);
        Assert.AreEqual(BigInteger.One,Run("return \"\" < \"a\";","bool").Number);
        Assert.AreEqual(BigInteger.One,Run("return \"same\" == \"same\";","bool").Number);
    }
    /// <summary>Verifies interpolation is lexical and text is not reinterpreted behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void InterpolationIsLexicalAndTextIsNotReinterpreted()
    {
        Assert.AreEqual("{missing}",Run("let data: string = \"{{missing}}\"; return \"{data}\";").Text);
        var c=TriadCompiler.Compile("""
            func greeting(name: string) -> string { return "Hello, {name}"; }
            func main() -> string { return greeting("Jacob"); }
            """);
        Assert.AreEqual("Hello, Jacob",new TirInterpreter().Run(c.Validated).Text);
        foreach(string source in NativePrograms.Where((_,i)=>i is not (10 or 11 or 12)))
        {
            var compilation=TriadCompiler.Compile(source);
            Assert.AreEqual(new TirInterpreter().Run(compilation.Validated),new TirInterpreter().Run(TirParser.ParseAndValidate(compilation.TirText)));
        }
    }
    /// <summary>Verifies malformed interpolation and implicit string conversions fail behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("return \"{}\";")]
    [DataRow("return \"{   }\";")]
    [DataRow("return \"{missing}\";")]
    [DataRow("return \"unmatched }\";")]
    [DataRow("return \"unmatched {x\";")]
    [DataRow("return \"{1 +}\";")]
    [DataRow("return \"{1; 2}\";")]
    [DataRow("return \"{1.25}\";")]
    [DataRow("return \"a\" + 'b';")]
    [DataRow("return \"a\" + 1;")]
    [DataRow("return \"{1,2}\";")]
    [DataRow("return \"{1 // hidden}\";")]
    [DataRow("return \"{1:fixed}\";")]
    public void MalformedInterpolationAndImplicitStringConversionsFail(string body)=>Assert.ThrowsExactly<TriadException>(()=>C(body));
    /// <summary>Verifies deeply nested interpolation is bounded behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DeeplyNestedInterpolationIsBounded()
    {
        string expression="\"x\"";
        for(int i=0;i<150;i++)expression="\"{"+expression+"}\"";
        Assert.ThrowsExactly<TriadException>(()=>C("return "+expression+";"));
    }
    /// <summary>Verifies string indices are bounds checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow(-1)] [DataRow(3)]
    public void StringIndicesAreBoundsChecked(int index)=>Assert.ThrowsExactly<MemoryTrapException>(()=>Run($"return \"A😀B\"[{index}];","char"));
    /// <summary>Verifies tir strings are literal and signatures and budgets are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void TirStringsAreLiteralAndSignaturesAndBudgetsAreChecked()
    {
        var p=TirParser.ParseAndValidate("""func @f() -> string {entry: %s: string = text.const "{missing}" ret %s} """);
        Assert.AreEqual("{missing}",new TirInterpreter().Run(p).Text);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(p,1));
        var count=TirParser.ParseAndValidate("""func @f() -> ti<1> {entry: %s: string = text.const "😀😀" %n: ti<1> = text.count %s ret %n} """);
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(count));
        Assert.ThrowsExactly<TirValidationException>(()=>TirParser.ParseAndValidate("""func @f() -> string {entry: %n: ti<12> = const 1 %s: string = text.concat %n, %n ret %s} """));
        Assert.ThrowsExactly<TirValidationException>(()=>TirParser.ParseAndValidate("""func @f() -> char {entry: %s: string = text.const "a" %c: char = text.const 'a' %v: char = text.at %s, %c ret %v} """));
        Assert.ThrowsExactly<TirValidationException>(()=>TirParser.ParseAndValidate("""func @f() -> trit {entry: %s: string = text.const "a" %c: char = text.const 'a' %v: trit = text.cmp3 %s, %c ret %v} """));
    }
}
