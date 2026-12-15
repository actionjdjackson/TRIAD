using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class TextTests
{
    private static Compilation C(string body,string type="string")=>TriadCompiler.Compile($"func main() -> {type} {{ {body} }}","text.triad");
    private static TirValue Run(string body,string type="string")=>new TirInterpreter().Run(C(body,type).Validated,output:TextWriter.Null);
    internal static IEnumerable<string> NativePrograms()=>new[] {
        "func main() -> string { return \"Hello, 世界 😀\"; }",
        "func main() -> char { return '\\u{1F600}'; }",
        "func main() -> string { return \"a\\0b\\n\\t\\r\\\\\\\"\"; }",
        "func main() -> string { let a: string = \"a\"; var b: string = a; b = \"b\"; print(a); print(b); return a; }",
        "func identity(x: string) -> string { return x; } func main() -> string { return identity(\"δ\"); }",
        "func main() -> string { var s: string = \"start\"; var i: ti<12> = 0; while i < 2 { s = \"end\"; i++; } let sign: trit = 0; return sign : \"bad\" : s : \"other\"; }",
        "func main() -> ti<12> { var a: [char] = ['A', '😀', '\\0']; let b: [char] = a; a[0] = 'B'; print(a); print(b); print(a.pop); for c in a { print(c); } return 0; }",
        "func main() -> ti<12> { var a: [string] = [\"x,y\", \"line\\nnext\"]; a.push([\"😀\"]); print(a); print(a.pop(2)); return 0; }",
        "func main() -> string { return \"e\\u{301}\"; }",
        "func main() -> string { return \"\"; }"
    };
    [TestMethod]
    [DataRow("'A'", "A")]
    [DataRow("'😀'", "😀")]
    [DataRow("'\\u{1F600}'", "😀")]
    [DataRow("'\\u03B4'", "δ")]
    [DataRow("'\\u{10FFFF}'", "\U0010FFFF")]
    [DataRow("'\\0'", "\0")]
    [DataRow("'\\n'", "\n")]
    [DataRow("'\\\''", "'")]
    public void CharContainsExactlyOneScalar(string literal,string expected)
    {
        var value=Run("return "+literal+";","char");
        Assert.AreEqual(TirType.Char,value.Type);Assert.AreEqual(expected,value.Text);
        Assert.ThrowsExactly<InvalidOperationException>(()=>_ = value.Number);
    }
    [TestMethod]
    public void StringsPreserveUnicodeEscapesAndEmbeddedZerosWithoutNormalization()
    {
        Assert.AreEqual("",Run("return \"\";").Text);
        Assert.AreEqual("Hello, 世界 😀",Run("return \"Hello, 世界 😀\";").Text);
        Assert.AreEqual("a\0b\n\t\r\\\"'",Run("return \"a\\0b\\n\\t\\r\\\\\\\"\\'\";").Text);
        Assert.AreEqual("e\u0301",Run("return \"e\\u{301}\";").Text);
        Assert.AreNotEqual(Run("return \"é\";"),Run("return \"e\\u{301}\";"));
    }
    [TestMethod]
    public void FunctionsParametersBranchesAndRebindingRetainTypes()
    {
        foreach(string source in NativePrograms())
        {
            var c=TriadCompiler.Compile(source);using var output=new StringWriter();using var roundTrip=new StringWriter();
            var first=new TirInterpreter().Run(c.Validated,output:output);
            var second=new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText),output:roundTrip);
            Assert.AreEqual(first,second);Assert.AreEqual(first.GetHashCode(),second.GetHashCode());Assert.AreEqual(output.ToString(),roundTrip.ToString());
        }
        var function=TriadCompiler.Compile("func id(c: char) -> char { return c; } func main() -> char { return id('😀'); }");
        Assert.AreEqual("😀",new TirInterpreter().Run(function.Validated).Text);
    }
    [TestMethod]
    public void TextArraysHaveQuotedOutputAndCopySemantics()
    {
        var c=C("var a: [string] = [\"a,b\", \"x\\ny\"]; let b: [string] = a; a[0] = \"new\"; print(a); print(b); return \"done\";");
        using var output=new StringWriter();new TirInterpreter().Run(c.Validated,output:output);
        Assert.AreEqual("[\"new\", \"x\\ny\"]\n[\"a,b\", \"x\\ny\"]\n",output.ToString().Replace("\r\n","\n"));
    }
    [TestMethod]
    public void PlainTextArrayPrintUsesPrintOpWithoutMaterializingFormattedString()
    {
        var c=TriadCompiler.Compile("func main(a: [char], b: [string]) -> void { print(a); print(b); return; }");
        var instructions=c.Program.Blocks.Values.SelectMany(b=>b.Instructions).ToArray();
        Assert.HasCount(2,instructions.OfType<PrintOp>().ToArray());
        Assert.IsFalse(instructions.Any(i=>i is TextFormatOp));
        using var output=new StringWriter();
        new TirInterpreter().RunWithArguments(c.Validated,
            EntryArgumentText.Parse(c.Validated,["[\"😀\",\"A\"]","[\"hello\",\"\"]"]),output:output);
        Assert.AreEqual("['😀', 'A']\n[\"hello\", \"\"]\n",output.ToString().Replace("\r\n","\n"));
        var interpolated=TriadCompiler.Compile("func main(a: [char]) -> string { return \"{a}\"; }");
        Assert.IsTrue(interpolated.Program.Blocks.Values.SelectMany(b=>b.Instructions).Any(i=>i is TextFormatOp));
    }
    [TestMethod]
    public void BufferInitializationIsEmptyStringOrNulCharacter()
    {
        foreach(var type in new[]{TirType.Char,TirType.String})
        {
            var p=TirParser.ParseAndValidate($"func @f() -> {type} {{entry: %n: ti<1> = const 1 %z: ti<1> = const 0 %b: buf<{type}> = mem.alloc %n %v: {type} = mem.load %b, %z ret %v }}");
            Assert.AreEqual(type==TirType.Char?"\0":"",new TirInterpreter().Run(p).Text);
            Assert.IsTrue(NativeAotBackend.RequiresNativeAot(p));
        }
    }
    [TestMethod]
    public void TextRuntimeValuesCannotBypassStaticValidation()
    {
        Assert.ThrowsExactly<ArgumentException>(()=>TirValue.FromText(TirType.Char,""));
        Assert.ThrowsExactly<ArgumentException>(()=>TirValue.FromText(TirType.Char,"ab"));
        Assert.ThrowsExactly<ArgumentException>(()=>TirValue.FromText(TirType.String,"\uD800"));
        Assert.ThrowsExactly<ArgumentException>(()=>TirValue.Create(TirType.Char,65));
        Assert.IsFalse(new TirType("string",1).IsValid);
        Assert.IsFalse(new TirType("char",0,null,2).IsValid);
        foreach(var instruction in new TirInstruction[]{
            new TextConstOp("v",new TirValue(TirType.String,0)),
            new TextConstOp("v",TirValue.FromText(TirType.String,"ab") with {Type=TirType.Char}),
            new ConstOp("v",TirValue.FromText(TirType.String,"text") with {Type=TirType.Ti(12)})})
        {
            var p=new TirProgram("entry",TirType.Ti(12),new Dictionary<string,TirBlock>{{"entry",new([], [instruction,new ConstOp("result",TirValue.Create(TirType.Ti(12),0))],new Return("result"))}});
            Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p));
        }
    }
    [TestMethod]
    [DataRow("''", "char")]
    [DataRow("'ab'", "char")]
    [DataRow("'e\\u{301}'", "char")]
    [DataRow("'\\uD800'", "char")]
    [DataRow("\"\\uD83D\\uDE00\"", "string")]
    [DataRow("\"\\u{110000}\"", "string")]
    [DataRow("\"\\u{}\"", "string")]
    [DataRow("\"\\u{1234567}\"", "string")]
    [DataRow("\"\\u12\"", "string")]
    [DataRow("\"\\u{GG}\"", "string")]
    [DataRow("\"\\q\"", "string")]
    [DataRow("\"unterminated", "string")]
    [DataRow("\"raw\nline\"", "string")]
    [DataRow("\"x\"", "char")]
    [DataRow("'x'", "string")]
    [DataRow("65", "char")]
    [DataRow("\"x\"()", "string")]
    public void BadLiteralsAndImplicitConversionsAreSourceErrors(string literal,string type)=>Assert.ThrowsExactly<TriadException>(()=>C("return "+literal+";",type));
    [TestMethod]
    public void UnpairedSurrogatesAndTextMutationAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(()=>C("return \"\uD800\";"));
        Assert.ThrowsExactly<TriadException>(()=>C("var s: string = \"abc\"; s[0] = 'x'; return s;"));
        Assert.AreEqual(new BigInteger(3),Run("let s: string = \"abc\"; return s.count;","ti<40>").Number);
        Assert.AreEqual("abc",Run("let s: string = \"abc\"; for c in s { print(c); } return s;").Text);
    }
    [TestMethod]
    [DataRow("char", "\"x\"")]
    [DataRow("string", "'x'")]
    [DataRow("ti<12>", "\"x\"")]
    [DataRow("string", "\"\\u{DFFF}\"")]
    public void InvalidTirTextLiteralsAreDiagnosed(string type,string literal)=>Assert.ThrowsExactly<TirParseException>(()=>TirParser.Parse($"func @f() -> {type} {{entry: %v: {type} = text.const {literal} ret %v}}"));
    [TestMethod]
    public void ScalarBoundariesRoundTripThroughLiteralCodec()
    {
        foreach(int scalar in new[]{0,9,10,13,31,32,34,39,92,127,0xD7FF,0xE000,0xFFFF,0x10000,0x10FFFF})
        {
            string text=char.ConvertFromUtf32(scalar);
            Assert.AreEqual(text,TextLiterals.Decode(TextLiterals.Quote(text,true)));
            Assert.AreEqual(text,TextLiterals.Decode(TextLiterals.Quote(text)));
        }
    }
}
