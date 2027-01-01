using System.Globalization;
using System.Numerics;
using Triad.Float;

namespace TRIAD.Float.Tests;
/// <summary>Contains float display behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class FloatDisplayTests
{
    /// <summary>Verifies common values and specials behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CommonValuesAndSpecials()
    {
        var f=new FloatFormat(18,9);
        foreach(var (n,d,expected) in new[]{(0,1,"0"),(1,1,"1"),(-1,3,"-0.3333333333"),(163262860,4782969,"34.13420827")})
            Assert.AreEqual(expected,FloatDisplay.Decimal(FloatRounder.Round(new Rational(n,d),f,TieMode.EvenRank)));
        Assert.AreEqual("nan",FloatDisplay.Decimal(TernaryFloat.NaN(f)));
        Assert.AreEqual("+inf",FloatDisplay.Decimal(TernaryFloat.PositiveInfinity(f)));
        Assert.AreEqual("-inf",FloatDisplay.Decimal(TernaryFloat.NegativeInfinity(f)));
    }
    /// <summary>Verifies extremes and subnormals round trip without binary float or culture loss behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExtremesAndSubnormalsRoundTripWithoutBinaryFloatOrCultureLoss()
    {
        var previous=CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");
            foreach(var f in new[]{new FloatFormat(2,2),new FloatFormat(18,9),new FloatFormat(256,9)})
            foreach(int exponent in new[]{f.Emin,-1,0,1,f.Emax})
            foreach(var magnitude in new[]{f.L,f.H})
            foreach(int sign in new[]{-1,1})
            {
                var value=TernaryFloat.Finite(f,sign*magnitude,exponent);
                string text=FloatDisplay.Decimal(value);
                var parts=text.Split('e');
                var rational=DecimalRational.Parse(parts[0]);
                int power=parts.Length==1?0:int.Parse(parts[1],CultureInfo.InvariantCulture);
                rational=power>=0?rational*Rational.FromInteger(BigInteger.Pow(10,power))
                    :rational/Rational.FromInteger(BigInteger.Pow(10,-power));
                var recovered=FloatRounder.Round(rational,f,TieMode.EvenRank);
                Assert.AreEqual(value.Significand,recovered.Significand,text);
                Assert.AreEqual(value.Exponent,recovered.Exponent,text);
                Assert.DoesNotContain(',',text);
            }
            var tiny=TernaryFloat.Finite(new FloatFormat(18,9),1,-9841);
            StringAssert.Contains(FloatDisplay.Decimal(tiny),"e-");
        }
        finally {CultureInfo.CurrentCulture=previous;}
    }
}
