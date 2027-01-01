using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;
namespace Tir.Tests;
/// <summary>Contains range and order behavior and validates the documented test or verification contract.</summary>
[TestClass]
public sealed class RangeAndOrderTests
{
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram P(string body, string type="ti<3>") => TirParser.Parse($"func @f() -> {type} {{entry: {body} }}");
    /// <summary>Verifies range checks inclusive bounds and rejects reversed bounds at runtime behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void RangeChecksInclusiveBoundsAndRejectsReversedBoundsAtRuntime()
    {
        for(int a=-3;a<=3;a++) for(int lo=-3;lo<=3;lo++) for(int hi=-3;hi<=3;hi++)
        {
            var p=P($"%a: ti<3> = const {a} %lo: ti<3> = const {lo} %hi: ti<3> = const {hi} %r: trit = tcmp.range %a, %lo, %hi ret %r", "trit");
            TirValidator.Validate(p);
            if(lo>hi) Assert.ThrowsExactly<InvalidRangeException>(()=>new TirInterpreter().Run(p));
            else Assert.AreEqual(new BigInteger(a<lo?-1:a>hi?1:0), new TirInterpreter().Run(p).Number);
        }
    }
    /// <summary>Verifies abs min max all widths behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AbsMinMaxAllWidths()
    {
        for(int w=1;w<=256;w++)
        {
            var max=CorrectnessSupport.Bound(w); string t=$"ti<{w}>";
            foreach(var (op,args,expected) in new[]{("tabs","%a",max),("tmin","%a, %b",-max),("tmax","%a, %b",max)})
                Assert.AreEqual(expected,new TirInterpreter().Run(P($"%a: {t} = const {-max} %b: {t} = const {max} %r: {t} = {op} {args} ret %r",t)).Number);
        }
    }
    /// <summary>Verifies invalid operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("tabs %missing","UndefinedValue")]
    [DataRow("tabs %r","UseBeforeDefinition")]
    [DataRow("tmin %a, %missing","UndefinedValue")]
    [DataRow("tmax %a, %c","TypeMismatch")]
    public void InvalidOperands(string op,string code)
    {
        var p=P($"%a: ti<3> = const 0 %c: trit = const 0 %r: ti<3> = {op} ret %r");
        Assert.AreEqual(code,Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p)).Code);
    }
    /// <summary>Verifies range parsing and types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void RangeParsingAndTypes()
    {
        Assert.ThrowsExactly<TirParseException>(()=>P("%r: ti<3> = tcmp.range %x, %y, %z ret %r"));
        var p=P("%a: ti<3> = const 0 %c: trit = const 0 %r: trit = tcmp.range %a, %a, %c ret %r","trit");
        Assert.AreEqual("TypeMismatch",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p)).Code);
    }
}
