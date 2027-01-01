using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad float behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadFloatTests
{
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string source)=>TriadCompiler.Compile(source,"floats.triad");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string source)=>new TirInterpreter().Run(C(source).Validated);
    /// <summary>Verifies wrap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Wrap(string body,string type="tf<18,9>")=>$"func main() -> {type} {{ {body} }}";
    /// <summary>Verifies equal behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
        private static void Equal(long n,TirValue value)=>Assert.AreEqual(0,new Rational(n,1).CompareTo(value.Float!.ToExactRational()));
    /// <summary>Verifies thirds execute and round trip through text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ThirdsExecuteAndRoundTripThroughText()
    {
        var c=C(Wrap("let third: tf<18,9> = 1.0 / 3.0; return third + third + third;"));
        Equal(1,new TirInterpreter().Run(c.Validated));
        Equal(1,new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)));
        StringAssert.Contains(c.TirText,"fdiv");
    }
    /// <summary>Verifies decimal and scientific literals are exact before rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DecimalAndScientificLiteralsAreExactBeforeRounding()
    {
        foreach(var (literal,n,d) in new[]{("0.1",new BigInteger(1),new BigInteger(10)),("12.5e-2",new BigInteger(1),new BigInteger(8)),("125E+2",new BigInteger(12500),BigInteger.One),("9007199254740993.0",BigInteger.Parse("9007199254740993"),BigInteger.One)})
        {
            var c=C(Wrap($"return {literal};","tf<100,9>"));
            var op=c.Program.Blocks.Values.SelectMany(b=>b.Instructions).OfType<FloatConstOp>().Single();
            Assert.AreEqual(0,new Rational(n,d).CompareTo(op.Value));
            Assert.AreEqual(TirValue.FromFloat(TirType.Tf(100,9),FloatRounder.Round(new Rational(n,d),new FloatFormat(100,9),TieMode.EvenRank)),new TirInterpreter().Run(c.Validated));
        }
    }
    /// <summary>Verifies file function and nested rounding are lexical behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FileFunctionAndNestedRoundingAreLexical()
    {
        Equal(6,Run(Wrap("return 5.0;","tf<2,2>")));
        Equal(4,Run("@rounding(nearestTiesTowardZero);"+Wrap("return 5.0;","tf<2,2>")));
        Equal(6,Run("@rounding(nearestTiesTowardZero); @algebra(std) @rounding(evenRank) "+Wrap("return 5.0;","tf<2,2>")));
        Equal(6,Run("func declaredEven() -> tf<2,2> { return 5.0; } @rounding(nearestTiesTowardZero) "+Wrap("return declaredEven();","tf<2,2>")));
        Equal(4,Run("@rounding(nearestTiesTowardZero) func declaredZero() -> tf<2,2> { return 5.0; } "+Wrap("return declaredZero();","tf<2,2>")));
        var c=C(Wrap("""
            var result: tf<2,2> = 5.0;
            @rounding(nearestTiesTowardZero) {
                result = 5.0;
                @algebra(std) { @rounding(evenRank) { result = 5.0; } }
                result = 5.0;
            }
            return result + 5.0;
            ""","tf<2,2>"));
        var modes=c.Program.Blocks.Values.SelectMany(b=>b.Instructions).OfType<FloatConstOp>().Select(i=>i.Rounding).ToArray();
        CollectionAssert.AreEqual(new[]{TieMode.EvenRank,TieMode.TowardZero,TieMode.EvenRank,TieMode.TowardZero,TieMode.EvenRank},modes);
    }
    /// <summary>Verifies arithmetic uses scope mode and toward zero only breaks ties behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArithmeticUsesScopeModeAndTowardZeroOnlyBreaksTies()
    {
        Equal(6,Run(Wrap("return 3.0 + 2.0;","tf<2,2>")));
        Equal(4,Run("@rounding(nearestTiesTowardZero);"+Wrap("return 3.0 + 2.0;","tf<2,2>")));
        Equal(6,Run("@rounding(nearestTiesTowardZero);"+Wrap("return 5.1;","tf<2,2>")));
        Equal(-6,Run(Wrap("return -5.0;","tf<2,2>")));
        Equal(-4,Run("@rounding(nearestTiesTowardZero);"+Wrap("return -5.0;","tf<2,2>")));
        Equal(2,Run(Wrap("var x: tf<18,9> = 2; x += 4.0; x -= 2.0; x *= 3.0; x /= 6.0; return +x;")));
    }
    /// <summary>Verifies loops merges selections and float function parameters behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopsMergesSelectionsAndFloatFunctionParameters()
    {
        Equal(6,Run("func twice(x: tf<18,9>) -> tf<18,9> { return x * 2.0; }"+Wrap("""
            var x: tf<18,9> = 0.0;
            var i: ti<12> = 0;
            while i < 3 { x += 1.0; i++; }
            if x == 3.0 { x = twice(x); } else { x = 0.0; }
            let sign: trit = 0;
            return sign : 0.0 : x : 9.0;
            """)));
    }
    /// <summary>Verifies comparisons respect na n and infinity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ComparisonsRespectNaNAndInfinity()
    {
        foreach(string op in new[]{"==","!=","<","<=",">",">="})
        {
            var result=Run(Wrap($"let nan: tf<18,9> = 0.0 / 0.0; return nan {op} nan;","bool"));
            Assert.AreEqual(new BigInteger(op=="!="?1:0),result.Number);
        }
        Assert.AreEqual(BigInteger.One,Run(Wrap("let inf: tf<18,9> = 1.0 / 0.0; return -inf < inf;","bool")).Number);
        foreach(string op in new[]{"<","<=",">",">=","==","!="})
            Assert.AreEqual(new BigInteger(op is "<" or "<=" or "!="?1:0),Run(Wrap($"let x: tf<18,9> = 1.0; return x {op} 2.0;","bool")).Number);
    }
    /// <summary>Verifies explicit conversions use destination format and lexical rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitConversionsUseDestinationFormatAndLexicalRounding()
    {
        Equal(6,Run(Wrap("let i: ti<12> = 5; return tf<2,2>(i);","tf<2,2>")));
        Equal(4,Run("@rounding(nearestTiesTowardZero);"+Wrap("let i: ti<12> = 5; return tf<2,2>(i);","tf<2,2>")));
        Equal(6,Run(Wrap("let wide: tf<18,9> = 5.0; return tf<2,2>(wide);","tf<2,2>")));
        Equal(4,Run("@rounding(nearestTiesTowardZero);"+Wrap("let wide: tf<18,9> = 5.0; return tf<2,2>(wide);","tf<2,2>")));
        Assert.AreEqual(new BigInteger(-3),Run(Wrap("return TruncateToInt<ti<12>>(tf<18,9>(-3.75));","ti<12>")).Number);
        Assert.AreEqual(BigInteger.One,Run(Wrap("return tf<18,9>(0.1) < tf<18,9>(0.2);","bool")).Number);
        Assert.ThrowsExactly<OverflowException>(()=>Run(Wrap("return TruncateToInt<ti<1>>(tf<18,9>(2));","ti<1>")));
        Assert.ThrowsExactly<InvalidFloatConversionException>(()=>Run(Wrap("return TruncateToInt<ti<12>>(tf<18,9>.nan);","ti<12>")));
        Assert.ThrowsExactly<InvalidFloatConversionException>(()=>Run(Wrap("return TruncateToInt<ti<12>>(-tf<18,9>.infinity);","ti<12>")));
    }
    /// <summary>Verifies special values and classification have typed source forms behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpecialValuesAndClassificationHaveTypedSourceForms()
    {
        foreach(string test in new[]{"IsNaN(tf<18,9>.nan)","IsInfinity(tf<18,9>.infinity)","IsInfinity(-tf<18,9>.infinity)","IsFinite(tf<18,9>(1.0))","IsZero(tf<18,9>(0.0))","IsNormal(tf<18,9>(1.0))","IsSubnormal(tf<2,2>(0.004))","IsNaN(tf<2,2>(tf<18,9>.nan))"})
            Assert.AreEqual(BigInteger.One,Run(Wrap("return "+test+";","bool")).Number,test);
        Assert.AreEqual(BigInteger.Zero,Run(Wrap("return IsFinite(tf<18,9>.infinity);","bool")).Number);
        Assert.AreEqual("-inf",Run(Wrap("return tf<18,9>(-tf<2,2>.infinity);")).DisplayValue());
    }
    /// <summary>Verifies float call arguments use caller rounding and return restores it behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatCallArgumentsUseCallerRoundingAndReturnRestoresIt()
    {
        Equal(6,Run("@rounding(nearestTiesTowardZero) func identity(x: tf<2,2>) -> tf<2,2> { return x; }"+Wrap("return identity(5.0);","tf<2,2>")));
        Equal(6,Run("@rounding(nearestTiesTowardZero) func one() -> tf<2,2> { return 1; }"+Wrap("return one() + 4.0;","tf<2,2>")));
    }
    /// <summary>Verifies rejects malformed conversions and classification behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("return tf<2,2>(true);", "tf<2,2>")]
    [DataRow("let t: trit = 1; return tf<2,2>(t);", "tf<2,2>")]
    [DataRow("return TruncateToInt<ti<12>>(1);", "ti<12>")]
    [DataRow("return TruncateToInt<bool>(tf<2,2>(1));", "bool")]
    [DataRow("return IsNaN(1.0);", "bool")]
    [DataRow("return IsNaN(tf<2,2>(1), tf<2,2>(2));", "bool")]
    [DataRow("return tf<2,2>.unknown;", "tf<2,2>")]
    [DataRow("return tf<2,2>();", "tf<2,2>")]
    [DataRow("return tf<2,2>.nan;", "tf<3,2>")]
    public void RejectsMalformedConversionsAndClassification(string body,string type)=>Assert.ThrowsExactly<TriadException>(()=>C(Wrap(body,type)));
    /// <summary>Verifies rejects invalid float source behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("func main() -> tf<1,2> { return 0; }")]
    [DataRow("func main() -> tf<18,10> { return 0; }")]
    [DataRow("func main() -> ti<12> { return 1.5; }")]
    [DataRow("func main() -> bool { return 1.0 < 2.0; }")]
    [DataRow("func main() -> tf<2,2> { let i: ti<12> = 1; return i; }")]
    [DataRow("func main() -> tf<2,2> { let f: tf<3,2> = 1; return f + 1; }")]
    [DataRow("func main() -> tf<2,2> { return 1.0 % 2.0; }")]
    [DataRow("func main() -> tf<2,2> { var x: tf<2,2> = 1; x++; return x; }")]
    [DataRow("func main() -> trit { let x: tf<2,2> = 1; return x <=> x; }")]
    [DataRow("func main() -> tf<2,2> { return !1.0; }")]
    [DataRow("func main() -> tf<2,2> { if 1.0 { return 1; } return 0; }")]
    [DataRow("func main() -> tf<2,2> { return 1e10001; }")]
    [DataRow("func main() -> tf<2,2> { return 1e-10001; }")]
    [DataRow("func main() -> tf<2,2> { return 1e99999999999; }")]
    [DataRow("func main() -> tf<2,2> { return 1e+; }")]
    [DataRow("func main() -> tf<2,2> { return 1.2.3; }")]
    [DataRow("@rounding(towardZero); func main() -> tf<2,2> { return 1; }")]
    [DataRow("@rounding(evenRank) @rounding(evenRank) func main() -> tf<2,2> { return 1; }")]
    [DataRow("func unused(x: tf<2,2>) -> tf<2,2> { return missing; } func main() -> ti<12> { return 0; }")]
    public void RejectsInvalidFloatSource(string source)=>Assert.ThrowsExactly<TriadException>(()=>C(source));
}
