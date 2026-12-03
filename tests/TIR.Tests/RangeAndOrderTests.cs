using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;
namespace Tir.Tests;
[TestClass]
public sealed class RangeAndOrderTests
{
    private static TirProgram P(string body, string type="ti<3>") => TirParser.Parse($"func @f() -> {type} {{entry: {body} }}");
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
    [TestMethod]
    public void RangeParsingAndTypes()
    {
        Assert.ThrowsExactly<TirParseException>(()=>P("%r: ti<3> = tcmp.range %x, %y, %z ret %r"));
        var p=P("%a: ti<3> = const 0 %c: trit = const 0 %r: trit = tcmp.range %a, %a, %c ret %r","trit");
        Assert.AreEqual("TypeMismatch",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p)).Code);
    }
}
