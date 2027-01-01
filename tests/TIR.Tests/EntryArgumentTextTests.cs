using System.Globalization;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains entry argument text behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class EntryArgumentTextTests
{
    /// <summary>Verifies identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Identity(string type) => TirParser.ParseAndValidate(
        $"func @f(%x: {type}) -> {type} {{ entry: ret %x }}");
    /// <summary>Verifies load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Load(string type) => TirParser.ParseAndValidate(
        $"func @f(%x: buf<{type}>) -> {type} {{ entry: %i: ti<12> = const 0 %v: {type} = mem.load %x, %i ret %v }}");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="token">The token the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(ValidatedProgram p, string token) => new TirInterpreter().RunWithArguments(p,EntryArgumentText.Parse(p,[token]));
    /// <summary>Verifies all scalar spellings and literal text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllScalarSpellingsAndLiteralText()
    {
        Assert.AreEqual(TirValue.Create(TirType.Trit,-1),Run(Identity("trit"),"-1"));
        Assert.AreEqual(TirValue.Create(TirType.Bool,1),Run(Identity("bool"),"true"));
        Assert.AreEqual(TirValue.Create(TirType.Bool,0),Run(Identity("bool"),"false"));
        var wide=TirType.Ti(256);
        Assert.AreEqual(TirValue.Create(wide,wide.MaxValue),Run(Identity("ti<256>"),wide.MaxValue.ToString(CultureInfo.InvariantCulture)));
        Assert.AreEqual(TirValue.FromText(TirType.Char,"😀"),Run(Identity("char"),"😀"));
        foreach(var text in new[]{"","  ","e\u0301\0😀", "\\n", "--json-diagnostics"})
            Assert.AreEqual(TirValue.FromText(TirType.String,text),Run(Identity("string"),text));
    }
    /// <summary>Verifies exact float conversion behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="raw">The raw the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("0.001","0")]
    [DataRow("0.003","1/243")]
    [DataRow("1.5","4/3")]
    [DataRow("2.5","3")]
    [DataRow("-2.5","-3")]
    [DataRow("36","36")]
    [DataRow("-.0","0")]
    [DataRow("+3.","3")]
    [DataRow("nan","nan")]
    [DataRow("+inf","+inf")]
    [DataRow("-inf","-inf")]
    public void ExactFloatConversion(string raw,string expected)
    {
        Assert.AreEqual(expected,Run(Identity("tf<2,2>"),raw).DisplayValue(exact:true));
    }
    /// <summary>Verifies exact host rational factory and wide format behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactHostRationalFactoryAndWideFormat()
    {
        var t=TirType.Tf(18,9);
        var value=EntryValueFactory.FromRational(t,new Rational(1,3));
        Assert.AreEqual("1/3",value.DisplayValue(exact:true));
        var wide=TirType.Tf(256,9);
        Assert.AreEqual("1/3",EntryValueFactory.FromRational(wide,new Rational(1,3)).DisplayValue(exact:true));
        Assert.ThrowsExactly<OverflowException>(()=>EntryValueFactory.FromRational(TirType.Tf(2,2),new Rational(361,10)));
    }
    /// <summary>Verifies scalar rejection behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="raw">The raw the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("ti<2>","5","ArgumentRange")]
    [DataRow("trit","-2","ArgumentRange")]
    [DataRow("ti<2>"," 1","ArgumentParse")]
    [DataRow("ti<2>","1.0","ArgumentParse")]
    [DataRow("ti<2>","١","ArgumentParse")]
    [DataRow("bool","1","ArgumentParse")]
    [DataRow("tf<2,2>","36.1","ArgumentRange")]
    [DataRow("tf<2,2>","-36.1","ArgumentRange")]
    [DataRow("tf<2,2>","1e0","ArgumentParse")]
    [DataRow("tf<2,2>","1,5","ArgumentParse")]
    [DataRow("tf<2,2>",".","ArgumentParse")]
    [DataRow("char","","ArgumentRange")]
    [DataRow("char","e\u0301","ArgumentRange")]
    public void ScalarRejection(string type,string raw,string code)
    {
        var error=Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(Identity(type),[raw]));
        Assert.AreEqual(code,error.Code);
        Assert.AreEqual("construction",error.Stage);
        Assert.AreEqual((int?)0,error.ArgumentIndex);
        Assert.IsNull(error.ElementIndex);
    }
    /// <summary>Verifies arrays preserve raw numeric tokens and unicode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArraysPreserveRawNumericTokensAndUnicode()
    {
        Assert.AreEqual("-4",Run(Load("ti<2>"),"[-4,0,4]").DisplayValue());
        Assert.AreEqual("-1",Run(Load("trit"),"[-1,0,1]").DisplayValue());
        Assert.AreEqual("true",Run(Load("bool"),"[true,false]").DisplayValue());
        Assert.AreEqual("4/3",Run(Load("tf<2,2>"),"[1.5,0.003]").DisplayValue(exact:true));
        Assert.AreEqual("nan",Run(Load("tf<18,9>"),"[\"nan\",\"+inf\",\"-inf\"]").DisplayValue(exact:true));
        Assert.AreEqual("😀",Run(Load("char"),"[\"\\uD83D\\uDE00\"]").Text);
        Assert.AreEqual("\0e\u0301😀",Run(Load("string"),"[\"\\u0000e\\u0301😀\"]").Text);
        Assert.AreEqual("\\uD800",Run(Load("string"),"[\"\\\\uD800\"]").Text);
        var empty=TirParser.ParseAndValidate("func @f(%a: buf<string>) -> ti<12> { entry: %n: ti<12> = mem.len %a ret %n }");
        Assert.AreEqual(BigInteger.Zero,Run(empty,"[]").Number);
    }
    /// <summary>Verifies invalid array element behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="raw">The raw the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="element">The element the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("ti<2>","[1,5]","ArgumentRange",1)]
    [DataRow("ti<2>","[1,\"2\"]","ArgumentType",1)]
    [DataRow("trit","[0,2]","ArgumentRange",1)]
    [DataRow("bool","[true,0]","ArgumentType",1)]
    [DataRow("tf<2,2>","[1,36.1]","ArgumentRange",1)]
    [DataRow("tf<2,2>","[1,1e0]","ArgumentParse",1)]
    [DataRow("tf<2,2>","[1,\"1\"]","ArgumentType",1)]
    [DataRow("char","[\"a\",\"ab\"]","ArgumentRange",1)]
    [DataRow("string","[\"a\",\"\\uD800\"]","ArgumentParse",1)]
    [DataRow("string","[\"a\",\"\\uDC00\"]","ArgumentParse",1)]
    [DataRow("string","[\"a\",null]","ArgumentType",1)]
    [DataRow("ti<2>","[1,[2]]","ArgumentType",1)]
    [DataRow("ti<2>","[1,{}]","ArgumentType",1)]
    public void InvalidArrayElement(string type,string raw,string code,int element)
    {
        var error=Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(Load(type),[raw]));
        Assert.AreEqual(code,error.Code);
        Assert.AreEqual((int?)0,error.ArgumentIndex);
        Assert.AreEqual((int?)element,error.ElementIndex);
    }
    /// <summary>Verifies arity syntax and collective budgets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AritySyntaxAndCollectiveBudgets()
    {
        var p=TirParser.ParseAndValidate("func @f(%s: string, %a: buf<string>, %b: buf<ti<2>>) -> string { entry: ret %s }");
        Assert.AreEqual("ArgumentCount",Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(p,["x"])).Code);
        var valid=new[]{"😀","[\"e\\u0301\"]","[1]"};
        Assert.AreEqual("😀",new TirInterpreter().RunWithArguments(p,EntryArgumentText.Parse(p,valid,2,2,3),maxCells:2,maxAllocations:2,maxInputTextScalars:3).Text);
        Assert.AreEqual((int?)2,Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(p,valid,maxCells:1)).ArgumentIndex);
        Assert.AreEqual("ArgumentLimit",Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(p,valid,maxAllocations:1)).Code);
        var textError=Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(p,valid,maxTextScalars:2));
        Assert.AreEqual("ArgumentLimit",textError.Code);
        Assert.AreEqual((int?)1,textError.ArgumentIndex);
        Assert.AreEqual((int?)0,textError.ElementIndex);
        Assert.AreEqual("ArgumentParse",Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(Load("ti<2>"),["[1,]"])).Code);
        Assert.AreEqual("ArgumentType",Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(Load("ti<2>"),["{}"])).Code);
        Assert.AreEqual("ArgumentLimit",Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(Identity("ti<2>"),[new string('1',EntryArgumentText.MaxNumericTokenChars+1)])).Code);
        Assert.AreEqual("ArgumentParse",Assert.ThrowsExactly<EntryArgumentException>(()=>EntryArgumentText.Parse(Identity("string"),[new string('\uD800',1)])).Code);
    }
}
