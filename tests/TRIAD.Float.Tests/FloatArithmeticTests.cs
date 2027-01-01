using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Triad.Float.Tests;
/// <summary>Contains float arithmetic behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class FloatArithmeticTests
{
    private static readonly FloatFormat Small=new(2,2);
    private static readonly Func<TernaryFloat,TernaryFloat,TieMode,TernaryFloat>[] Operations=
        [FloatArithmetic.Add,FloatArithmetic.Subtract,FloatArithmetic.Multiply,FloatArithmetic.Divide];
    /// <summary>Verifies r behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryFloat R(long n,long d=1,FloatFormat? f=null)=>FloatRounder.Round(new(n,d),f??Small,TieMode.EvenRank);
    /// <summary>Verifies same behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
        private static void Same(TernaryFloat expected,TernaryFloat actual)
    {
        Assert.AreEqual(expected.Format,actual.Format);
        Assert.AreEqual(expected.Kind,actual.Kind);
        Assert.AreEqual(expected.Significand,actual.Significand);
        Assert.AreEqual(expected.Exponent,actual.Exponent);
    }
    /// <summary>Verifies exact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Rational Exact(int op,Rational a,Rational b)=>op switch{0=>a+b,1=>a-b,2=>a*b,_=>a/b};
    /// <summary>Verifies nonnegative behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static List<TernaryFloat> Nonnegative(FloatFormat f)
    {
        var values=new List<TernaryFloat>{TernaryFloat.Finite(f,0,f.Emin)};
        for(int e=f.Emin;e<=f.Emax;e++)for(BigInteger m=e==f.Emin?1:f.L;m<=f.H;m++)
            values.Add(TernaryFloat.Finite(f,m,e));
        return values;
    }
    /// <summary>Verifies oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="exact">The exact the scenario value supplied by this test or contract helper.</param>
    /// <param name="finite">The finite the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        // Independent nearest-value oracle: exhaustive ordered encodings, including
    // one hypothetical value beyond the finite exponent range. Does not call
    // FloatRounder or its exponent search / rank formula.
    private static TernaryFloat Oracle(Rational exact,List<TernaryFloat> finite,TieMode mode)
    {
        var f=finite[0].Format;int sign=exact.Numerator.Sign;
        var magnitude=new Rational(BigInteger.Abs(exact.Numerator),exact.Denominator).Normalize();
        var candidates=finite.Select(v=>v.ToExactRational()).ToList();
        int power=f.Emax+1-(f.P-1);
        candidates.Add(power>=0?Rational.FromInteger(f.L*BigInteger.Pow(3,power)):new Rational(f.L,BigInteger.Pow(3,-power)));
        int best=0;Rational? distance=null;
        for(int i=0;i<candidates.Count;i++)
        {
            var delta=(magnitude-candidates[i]).Normalize();delta=new(BigInteger.Abs(delta.Numerator),delta.Denominator);
            int comparison=distance is null?-1:delta.CompareTo(distance.Value);
            if(comparison<0||(comparison==0&&mode==TieMode.EvenRank&&i%2==0)){best=i;distance=delta;}
        }
        if(best==finite.Count)return sign<0?TernaryFloat.NegativeInfinity(f):TernaryFloat.PositiveInfinity(f);
        return TernaryFloat.Finite(f,sign*finite[best].Significand,finite[best].Exponent);
    }
    /// <summary>Verifies every finite pair in small format matches independent oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EveryFinitePairInSmallFormatMatchesIndependentOracle()
    {
        var positive=Nonnegative(Small);
        var values=positive.Concat(positive.Skip(1).Select(v=>TernaryFloat.Finite(Small,-v.Significand,v.Exponent))).ToArray();
        foreach(var a in values)foreach(var b in values)foreach(var mode in Enum.GetValues<TieMode>())
        for(int op=0;op<Operations.Length;op++)
        {
            if(op==3&&b.IsZero)continue;
            Same(Oracle(Exact(op,a.ToExactRational(),b.ToExactRational()),positive,mode),Operations[op](a,b,mode));
        }
    }
    /// <summary>Verifies special values follow explicit tables in both modes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SpecialValuesFollowExplicitTablesInBothModes()
    {
        // Ordered representatives: -inf, -1, 0, +1, +inf, NaN.
        var f=Small;var values=new[]{TernaryFloat.NegativeInfinity(f),R(-1),R(0),R(1),TernaryFloat.PositiveInfinity(f),TernaryFloat.NaN(f)};
        string[][] tables=[
            ["-i -i -i -i nan nan","-i -2 -1 0 +i nan","-i -1 0 1 +i nan","-i 0 1 2 +i nan","nan +i +i +i +i nan","nan nan nan nan nan nan"],
            ["nan -i -i -i -i nan","+i 0 -1 -2 -i nan","+i 1 0 -1 -i nan","+i 2 1 0 -i nan","+i +i +i +i nan nan","nan nan nan nan nan nan"],
            ["+i +i nan -i -i nan","+i 1 0 -1 -i nan","nan 0 0 0 nan nan","-i -1 0 1 +i nan","-i -i nan +i +i nan","nan nan nan nan nan nan"],
            ["nan +i -i -i nan nan","0 1 -i -1 0 nan","0 0 nan 0 0 nan","0 -1 +i 1 0 nan","nan -i +i +i nan nan","nan nan nan nan nan nan"]
        ];
        for(int op=0;op<4;op++)for(int a=0;a<6;a++)for(int b=0;b<6;b++)foreach(var mode in Enum.GetValues<TieMode>())
        {
            string cell=tables[op][a].Split(' ')[b];
            var expected=cell switch{"-i"=>values[0],"+i"=>values[4],"nan"=>values[5],_=>R(int.Parse(cell))};
            Same(expected,Operations[op](values[a],values[b],mode));
        }
    }
    /// <summary>Verifies arithmetic rounds once across ties underflow and overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ArithmeticRoundsOnceAcrossTiesUnderflowAndOverflow()
    {
        Same(R(6),FloatArithmetic.Add(R(4),R(1),TieMode.EvenRank));
        Same(R(4),FloatArithmetic.Add(R(4),R(1),TieMode.TowardZero));
        Same(R(-6),FloatArithmetic.Subtract(R(-4),R(1),TieMode.EvenRank));
        var min=R(1,243);var two=R(2);
        Same(R(0),FloatArithmetic.Divide(min,two,TieMode.EvenRank));
        Same(min,FloatArithmetic.Multiply(min,R(1),TieMode.EvenRank));
        Same(R(0),FloatArithmetic.Subtract(min,min,TieMode.EvenRank));
        // Maximum finite is 36; hypothetical successor is 54; midpoint is 45.
        Same(TernaryFloat.PositiveInfinity(Small),FloatArithmetic.Add(R(36),R(9),TieMode.EvenRank));
        Same(R(36),FloatArithmetic.Add(R(36),R(9),TieMode.TowardZero));
        Same(TernaryFloat.PositiveInfinity(Small),FloatArithmetic.Multiply(R(36),two,TieMode.EvenRank));
        Same(TernaryFloat.NegativeInfinity(Small),FloatArithmetic.Multiply(R(-36),two,TieMode.TowardZero));
    }
    /// <summary>Verifies default format exact thirds and random operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DefaultFormatExactThirdsAndRandomOperands()
    {
        var f=new FloatFormat(18,9);var third=R(1,3,f);var mode=TieMode.EvenRank;
        Same(R(1,1,f),FloatArithmetic.Add(FloatArithmetic.Add(third,third,mode),third,mode));
        var random=new Random(20261204);
        foreach(var format in new[]{new FloatFormat(3,2),new FloatFormat(4,3),f})
        foreach(var rounding in Enum.GetValues<TieMode>())for(int i=0;i<100;i++)
        {
            var a=R(random.Next(-10000,10001),random.Next(1,10001),format);
            var b=R(random.Next(-10000,10001),random.Next(1,10001),format);
            if(a.Kind!=FloatKind.Finite||b.Kind!=FloatKind.Finite)continue;
            for(int op=0;op<4;op++)
            {
                if(op==3&&b.IsZero)continue;
                Same(FloatRounder.Round(Exact(op,a.ToExactRational(),b.ToExactRational()),format,rounding),Operations[op](a,b,rounding));
            }
        }
    }
    /// <summary>Verifies default format extreme exponents do not use host floating point behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DefaultFormatExtremeExponentsDoNotUseHostFloatingPoint()
    {
        var f=new FloatFormat(18,9);
        var largest=TernaryFloat.Finite(f,f.H,f.Emax);
        var negative=TernaryFloat.Finite(f,-f.H,f.Emax);
        var smallest=TernaryFloat.Finite(f,1,f.Emin);
        foreach(var mode in Enum.GetValues<TieMode>())
        {
            Same(R(0,1,f),FloatArithmetic.Add(largest,negative,mode));
            Same(R(1,1,f),FloatArithmetic.Divide(largest,largest,mode));
            Same(largest,FloatArithmetic.Add(largest,smallest,mode));
            Same(TernaryFloat.PositiveInfinity(f),FloatArithmetic.Divide(largest,smallest,mode));
            Same(R(0,1,f),FloatArithmetic.Multiply(smallest,smallest,mode));
        }
    }
    /// <summary>Verifies invalid arguments fail even for special value shortcuts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void InvalidArgumentsFailEvenForSpecialValueShortcuts()
    {
        Same(R(2),FloatArithmetic.Add(R(1),R(1,1,new(2,2)),TieMode.EvenRank));
        foreach(var operation in Operations)
        {
            Assert.ThrowsExactly<ArgumentNullException>(()=>operation(null!,R(1),TieMode.EvenRank));
            Assert.ThrowsExactly<ArgumentNullException>(()=>operation(R(1),null!,TieMode.EvenRank));
            Assert.ThrowsExactly<ArgumentException>(()=>operation(TernaryFloat.NaN(Small),TernaryFloat.NaN(new(3,2)),TieMode.EvenRank));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>operation(TernaryFloat.NaN(Small),R(0),(TieMode)99));

        }
    }
}
