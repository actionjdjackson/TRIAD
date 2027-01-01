using Triad.TernaryAlu;

namespace TernaryAlu.Tests;
/// <summary>Contains trit field alu behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TritFieldAluTests
{
    /// <summary>Verifies known patterns preserve orientation and signed digits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void KnownPatternsPreserveOrientationAndSignedDigits()
    {
        var word = TritNumber.Parse("+-0-++");
        Assert.AreEqual(TritNumber.Parse("0000-+"), TritFieldAlu.Extract(word, 1, 2));
        Assert.AreEqual(TritNumber.Parse("+-0+0+"), TritFieldAlu.Insert(word, TritNumber.Parse("+0"), 1, 2));
        Assert.AreEqual(TritNumber.Parse("+-0-++"), TritFieldAlu.Pack(TritNumber.Parse("-++"), TritNumber.Parse("+-0")));
        var (low, high) = TritFieldAlu.Unpack(word, 3);
        Assert.AreEqual(TritNumber.Parse("-++"), low);
        Assert.AreEqual(TritNumber.Parse("+-0"), high);
        Assert.AreEqual(TritNumber.Parse("+-000+"), TritFieldAlu.Insert(word, TritNumber.Parse("0"), 1, 3));
    }
    /// <summary>Verifies patterns behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static IEnumerable<string> Patterns(int width)
    {
        if (width == 0) { yield return ""; yield break; }
        foreach (string prefix in Patterns(width - 1))
        foreach (char digit in "-0+")
            yield return prefix + digit;
    }
    /// <summary>Verifies exhaustive small fields match independent string oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExhaustiveSmallFieldsMatchIndependentStringOracle()
    {
        for (int n = 1; n <= 5; n++)
        foreach (string text in Patterns(n))
        {
            var word = TritNumber.Parse(text);
            for (int start = 0; start < n; start++)
            for (int width = 1; width <= n - start; width++)
            {
                int left = n - start - width;
                var extracted = TritFieldAlu.Extract(word, start, width);
                Assert.AreEqual(TritNumber.Parse(new string('0', n - width) + text.Substring(left, width)), extracted);
                Assert.AreEqual(word, TritFieldAlu.Insert(word, extracted, start, width));
                foreach (string field in Patterns(width))
                {
                    var inserted = TritFieldAlu.Insert(word, TritNumber.Parse(field), start, width);
                    Assert.AreEqual(TritNumber.Parse(text[..left] + field + text[(left + width)..]), inserted);
                }
            }
            for (int split = 1; split < n; split++)
            {
                var (low, high) = TritFieldAlu.Unpack(word, split);
                Assert.AreEqual(TritNumber.Parse(text[(n - split)..]), low);
                Assert.AreEqual(TritNumber.Parse(text[..(n - split)]), high);
                Assert.AreEqual(word, TritFieldAlu.Pack(low, high));
            }
        }
    }
    /// <summary>Verifies every supported width and split round trips behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EverySupportedWidthAndSplitRoundTrips()
    {
        var random = new Random(30601);
        for (int n = 1; n <= TritNumber.MaximumWidth; n++)
        {
            string text = new string(Enumerable.Range(0, n).Select(_ => "-0+"[random.Next(3)]).ToArray());
            var word = TritNumber.Parse(text);
            Assert.AreEqual(word, TritFieldAlu.Extract(word, 0, n));
            for (int split = 1; split < n; split++)
            {
                var (low, high) = TritFieldAlu.Unpack(word, split);
                Assert.AreEqual(split, low.Width);
                Assert.AreEqual(n - split, high.Width);
                Assert.AreEqual(word, TritFieldAlu.Pack(low, high));
                Assert.AreEqual(TritNumber.Parse(new string('0', split) + text[..(n - split)]),
                    TritFieldAlu.Extract(word, split, n - split));
            }
        }
    }
    /// <summary>Verifies compact reference field split and recomposition are exact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactReferenceFieldSplitAndRecompositionAreExact()
    {
        foreach (string high in new[] { new string('-', 19), new string('0', 19), new string('+', 19) })
        foreach (string low in Patterns(8))
        {
            var word = TritNumber.Parse(high + low);
            var fields = TritFieldAlu.Unpack(word, 8);
            Assert.AreEqual(TritNumber.Parse(low), fields.Low);
            Assert.AreEqual(TritNumber.Parse(high), fields.High);
            Assert.AreEqual(word, TritFieldAlu.Pack(fields.Low, fields.High));
            var zero = TritNumber.Parse(new string('0', 27));
            Assert.AreEqual(word, TritFieldAlu.Insert(TritFieldAlu.Insert(zero, fields.Low, 0, 8), fields.High, 8, 19));
        }
    }
    /// <summary>Verifies invalid ranges and truncation are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidRangesAndTruncationAreRejected()
    {
        var word = TritNumber.Parse("+-0");
        var one = TritNumber.Parse("+");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Extract(word, -1, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Extract(word, 3, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Extract(word, 0, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Extract(word, 1, int.MaxValue));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Insert(word, one, 2, 2));
        Assert.ThrowsExactly<ArgumentException>(() => TritFieldAlu.Insert(word, TritNumber.Parse("-0"), 0, 1));
        Assert.AreEqual(TritNumber.Parse("+-+"), TritFieldAlu.Insert(word, TritNumber.Parse("00+"), 0, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Unpack(word, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Unpack(word, 3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritFieldAlu.Pack(TritNumber.Parse(new string('0', 256)), one));
        Assert.ThrowsExactly<ArgumentNullException>(() => TritFieldAlu.Extract(null!, 0, 1));
        Assert.ThrowsExactly<ArgumentNullException>(() => TritFieldAlu.Insert(word, null!, 0, 1));
        Assert.ThrowsExactly<ArgumentNullException>(() => TritFieldAlu.Pack(null!, one));
        Assert.ThrowsExactly<ArgumentNullException>(() => TritFieldAlu.Unpack(null!, 1));
        Assert.AreEqual(TritNumber.Parse("+-0"), word);
    }
}
