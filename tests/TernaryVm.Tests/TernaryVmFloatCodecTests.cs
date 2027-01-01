using System.Numerics;
using Triad.Float;
using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm float codec behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmFloatCodecTests
{
    private const long H = 5_230_176_601;
    private const long L = 1_743_392_201;
    /// <summary>Verifies digits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Independent integer field conversion used only by tests.
    private static string Digits(long value, int width)
    {
        var chars = new char[width];
        for (int i = width-1; i >= 0; i--)
        {
            long remainder = value % 3;
            value /= 3;
            if (remainder == 2) { remainder = -1; value++; }
            if (remainder == -2) { remainder = 1; value--; }
            chars[i] = remainder == 0 ? '0' : remainder > 0 ? '+' : '-';
        }
        Assert.AreEqual(0,value);
        return new string(chars);
    }
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static BigInteger Number(TritNumber word)
    {
        BigInteger value = 0;
        for (int i = word.Width-1; i >= 0; i--) value = value*3+word.GetDigit(i);
        return value;
    }
    /// <summary>Verifies all exponent boundaries agree with reference canonical rules behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllExponentBoundariesAgreeWithReferenceCanonicalRules()
    {
        var reference = new FloatFormat(21,6);
        int accepted = 0, rejected = 0;
        foreach (int e in Enumerable.Range(-364,729))
        foreach (long m in new[] { -H, -L, -L+1, -1, 0, 1, L-1, L, H })
        {
            var word = TritNumber.Parse(Digits(e,6)+Digits(m,21));
            bool valid = e == 364 ? m is -H or 0 or H : e == -364 || Math.Abs(m) >= L;
            if (!valid)
            {
                var error = Assert.ThrowsExactly<TernaryVmDecodeException>(()=>TernaryVmFloatCodec.Decode(word));
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,error.Trap);
                rejected++;
                continue;
            }
            var decoded = TernaryVmFloatCodec.Decode(word);
            Assert.AreEqual(word,TernaryVmFloatCodec.Encode(decoded));
            Assert.AreEqual(e,decoded.Exponent);
            Assert.AreEqual(new BigInteger(m),Number(decoded.Significand));
            Assert.AreEqual(new BigInteger(e)*BigInteger.Pow(3,21)+m,Number(word));
            Assert.AreEqual(21,decoded.Format.Precision);
            Assert.AreEqual(6,decoded.Format.ExponentWidth);
            if (e != 364)
            {
                var expected = TernaryFloat.Finite(reference,m,e);
                Assert.AreEqual(TernaryFloatAluKind.Finite,decoded.Kind);
                Assert.AreEqual(expected.Significand,Number(decoded.Significand));
                Assert.AreEqual(expected.IsZero,decoded.IsZero);
            }
            else
                Assert.AreEqual(m == 0 ? TernaryFloatAluKind.NaN :
                    m > 0 ? TernaryFloatAluKind.PositiveInfinity : TernaryFloatAluKind.NegativeInfinity,decoded.Kind);
            accepted++;
        }
        Assert.AreEqual(6561,accepted+rejected);
        Console.WriteLine($"F27 boundary words: {accepted} canonical round trips, {rejected} rejected encodings.");
    }
    /// <summary>Verifies special words and exact thirds have specified field layout behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpecialWordsAndExactThirdsHaveSpecifiedFieldLayout()
    {
        var f = TernaryVmFloatCodec.Format;
        Assert.AreEqual(new string('+',27),TernaryVmFloatCodec.Encode(TernaryFloatValue.PositiveInfinity(f)).ToString());
        Assert.AreEqual(new string('+',6)+new string('-',21),TernaryVmFloatCodec.Encode(TernaryFloatValue.NegativeInfinity(f)).ToString());
        Assert.AreEqual(new string('+',6)+new string('0',21),TernaryVmFloatCodec.Encode(TernaryFloatValue.NaN(f)).ToString());
        var zero = TernaryFloatValue.Finite(f,TritNumber.Parse(new string('0',21)),-364);
        Assert.AreEqual(new string('-',6)+new string('0',21),TernaryVmFloatCodec.Encode(zero).ToString());
        Assert.IsTrue(TernaryVmFloatCodec.Decode(TernaryVmFloatCodec.Encode(zero)).IsZero);
        Assert.ThrowsExactly<TernaryVmDecodeException>(()=>TernaryVmFloatCodec.Decode(TritNumber.Parse(new string('0',27))));
        foreach (int e in new[] { -1, 0 })
        foreach (int sign in new[] { -1, 1 })
        {
            var value = TernaryFloatValue.Finite(f,TritNumber.Parse(Digits(sign*3_486_784_401L,21)),e);
            Assert.AreEqual(Digits(e,6)+Digits(sign*3_486_784_401L,21),TernaryVmFloatCodec.Encode(value).ToString());
        }
    }
    /// <summary>Verifies random canonical values round trip without rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RandomCanonicalValuesRoundTripWithoutRounding()
    {
        var random = new Random(216);
        for (int i=0; i<1000; i++)
        {
            int e = random.Next(-364,364);
            long m = e == -364 ? random.NextInt64(-H,H+1) :
                random.NextInt64(L,H+1)*(random.Next(2)==0 ? -1 : 1);
            var value = TernaryFloatValue.Finite(new TernaryFloatFormat(21,6),TritNumber.Parse(Digits(m,21)),e);
            var decoded = TernaryVmFloatCodec.Decode(TernaryVmFloatCodec.Encode(value));
            Assert.AreEqual(value.Significand,decoded.Significand);
            Assert.AreEqual(value.Exponent,decoded.Exponent);
        }
    }
    /// <summary>Verifies rejects other widths formats and null arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsOtherWidthsFormatsAndNullArguments()
    {
        foreach (int width in new[] {1,21,26,28,256})
        {
            var error = Assert.ThrowsExactly<TernaryVmDecodeException>(()=>
                TernaryVmFloatCodec.Decode(TritNumber.Parse(new string('0',width))));
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,error.Trap);
        }
        Assert.ThrowsExactly<ArgumentException>(()=>
            TernaryVmFloatCodec.Encode(TernaryFloatValue.NaN(new TernaryFloatFormat(18,9))));
        Assert.ThrowsExactly<ArgumentNullException>(()=>TernaryVmFloatCodec.Encode(null!));
        Assert.ThrowsExactly<ArgumentNullException>(()=>TernaryVmFloatCodec.Decode(null!));
    }
    /// <summary>Verifies integer moves and stack spills preserve packed float words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IntegerMovesAndStackSpillsPreservePackedFloatWords()
    {
        var f = TernaryVmFloatCodec.Format;
        TernaryFloatValue[] values = [
            TernaryFloatValue.PositiveInfinity(f),TernaryFloatValue.NegativeInfinity(f),TernaryFloatValue.NaN(f),
            TernaryFloatValue.Finite(f,TritNumber.Parse(Digits(0,21)),-364),
            TernaryFloatValue.Finite(f,TritNumber.Parse(Digits(1,21)),-364),
            TernaryFloatValue.Finite(f,TritNumber.Parse(Digits(-H,21)),363)];
        foreach (var value in values)
        {
            var word = TernaryVmFloatCodec.Encode(value);
            string source = $"""
                LI r0, {Number(word)}
                MOV r1, r0
                ADJSP -1
                STSP r1, 0
                LDSP r0, 0
                ADJSP 1
                HALT
                """;
            var image = new TernaryVmAssembler().Assemble(source,imageVersion:2);
            var machine = new TernaryVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image)));
            var result = machine.Run(100);
            Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
            Assert.AreEqual(word,result.Result);
            Assert.AreEqual(value.Kind,TernaryVmFloatCodec.Decode(result.Result).Kind);
            Assert.AreEqual(4096,result.Snapshot.StackPointer);
        }
    }
}
