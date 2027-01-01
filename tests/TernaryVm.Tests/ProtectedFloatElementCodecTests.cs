using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains protected float element codec behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ProtectedFloatElementCodecTests
{
    private static readonly (int Tag, int FormatId)[] Formats =
    [
        (ProtectedFloatElementCodec.RangeFormatProtectedTag, TernaryVmFloatCodec.RangeFormatId),
        (ProtectedFloatElementCodec.PrecisionFormatProtectedTag, TernaryVmFloatCodec.PrecisionFormatId)
    ];
    /// <summary>Verifies finite behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <param name="significand">The significand the scenario value supplied by this test or contract helper.</param>
    /// <param name="exponent">The exponent the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloatValue Finite(TernaryFloatFormat format, long significand, int exponent) =>
        TernaryFloatValue.Finite(
            format,
            TernaryVmInteger.FromInt64(significand, format.Precision),
            exponent);
    /// <summary>Verifies exact values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloatValue[] ExactValues(TernaryFloatFormat format) =>
    [
        TernaryFloatValue.Finite(
            format, TritNumber.Parse(new string('0', format.Precision)), format.MinimumExponent),
        Finite(format, 1, format.MinimumExponent),
        Finite(format, TernaryVmInteger.ToInt64(format.MinimumNormalSignificand) - 1, format.MinimumExponent),
        Finite(format, TernaryVmInteger.ToInt64(format.MinimumNormalSignificand), format.MinimumExponent),
        Finite(format, TernaryVmInteger.ToInt64(format.MinimumNormalSignificand), 0),
        Finite(format, TernaryVmInteger.ToInt64(format.MaximumSignificand), format.MaximumExponent),
        Finite(format, -TernaryVmInteger.ToInt64(format.MaximumSignificand), format.MaximumExponent),
        TernaryFloatValue.PositiveInfinity(format),
        TernaryFloatValue.NegativeInfinity(format),
        TernaryFloatValue.NaN(format)
    ];
    /// <summary>Verifies signed tags select only the two existing formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SignedTagsSelectOnlyTheTwoExistingFormats()
    {
        foreach (var (tag, formatId) in Formats)
        {
            var positive = ProtectedFloatElementCodec.ForSignedTag(tag);
            var negative = ProtectedFloatElementCodec.ForSignedTag(-tag);
            var format = TernaryVmFloatCodec.GetFormat(formatId);
            Assert.AreSame(positive, negative);
            Assert.AreEqual(tag, positive.ProtectedTag);
            Assert.AreEqual(1, positive.StorageWordCount);
            Assert.AreEqual(format.Precision, positive.Format.Precision);
            Assert.AreEqual(format.ExponentWidth, positive.Format.ExponentWidth);
        }

        foreach (long tag in new long[] { 0, 29, 32, -32, 80, 81, long.MinValue })
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => ProtectedFloatElementCodec.ForSignedTag(tag));
    }
    /// <summary>Verifies array zero sentinel and canonical scalar zero remain distinct behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArrayZeroSentinelAndCanonicalScalarZeroRemainDistinct()
    {
        foreach (var (tag, formatId) in Formats)
        {
            var codec = ProtectedFloatElementCodec.ForSignedTag(tag);
            var format = TernaryVmFloatCodec.GetFormat(formatId);
            var zero = ExactValues(format)[0];
            var words = new TritNumber[codec.StorageWordCount];
            codec.Encode(zero, words);

            var sentinel = TritNumber.Parse(new string('0', TernaryVmFloatCodec.WordWidth));
            var canonicalScalarZero = TernaryVmFloatCodec.Encode(zero, formatId);
            Assert.AreEqual(sentinel, words[0]);
            Assert.AreNotEqual(canonicalScalarZero, words[0]);
            Assert.IsTrue(TernaryVmFloatCodec.Decode(canonicalScalarZero, formatId).IsZero);

            var decoded = codec.Decode(words);
            Assert.IsTrue(decoded.IsZero);
            Assert.AreEqual(format.MinimumExponent, decoded.Exponent);
            Assert.AreEqual(new string('0', format.Precision), decoded.Significand.ToString());
        }
    }
    /// <summary>Verifies finite boundaries subnormals and specials round trip without changing words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FiniteBoundariesSubnormalsAndSpecialsRoundTripWithoutChangingWords()
    {
        foreach (var (tag, formatId) in Formats)
        {
            var codec = ProtectedFloatElementCodec.ForSignedTag(tag);
            var format = TernaryVmFloatCodec.GetFormat(formatId);
            foreach (var value in ExactValues(format))
            {
                var words = new TritNumber[codec.StorageWordCount];
                codec.Encode(value, words);
                var expectedWord = value.IsZero
                    ? TernaryVmInteger.FromInt64(0)
                    : TernaryVmFloatCodec.Encode(value, formatId);
                Assert.AreEqual(expectedWord, words[0], $"{value.Kind} at tag {tag}");

                var decoded = codec.Decode(words);
                Assert.AreEqual(value.Kind, decoded.Kind);
                Assert.AreEqual(value.Exponent, decoded.Exponent);
                Assert.AreEqual(value.Significand, decoded.Significand);
            }
        }
    }
    /// <summary>Verifies invalid f27 words and wrong element widths are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidF27WordsAndWrongElementWidthsAreRejected()
    {
        foreach (var (tag, _) in Formats)
        {
            var codec = ProtectedFloatElementCodec.ForSignedTag(tag);
            var malformedFinite = TritNumber.Parse(new string('0', TernaryVmFloatCodec.WordWidth - 1) + "+");
            var malformedSpecial = TritNumber.Parse(
                TernaryVmInteger.FromInt64(
                    codec.Format.MaximumExponent + 1, codec.Format.ExponentWidth).ToString()
                + TernaryVmInteger.FromInt64(1, codec.Format.Precision));
            foreach (var malformed in new[]
                     {
                         malformedFinite,
                         malformedSpecial,
                         TritNumber.Parse(new string('0', TernaryVmFloatCodec.WordWidth - 1))
                     })
            {
                var error = Assert.ThrowsExactly<TernaryVmDecodeException>(
                    () => codec.Decode(new[] { malformed }));
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, error.Trap);
            }

            Assert.ThrowsExactly<ArgumentException>(() => codec.Decode(Array.Empty<TritNumber>()));
            Assert.ThrowsExactly<ArgumentException>(
                () => codec.Decode([TernaryVmInteger.FromInt64(0), TernaryVmInteger.FromInt64(0)]));
        }
    }
    /// <summary>Verifies encoding rejects mismatched types and destination widths before writing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EncodingRejectsMismatchedTypesAndDestinationWidthsBeforeWriting()
    {
        var codec = ProtectedFloatElementCodec.ForSignedTag(
            ProtectedFloatElementCodec.RangeFormatProtectedTag);
        var mismatched = TernaryFloatValue.NaN(TernaryVmFloatCodec.Format);
        var original = TernaryVmInteger.FromInt64(7);
        var oneWord = new[] { original };
        Assert.ThrowsExactly<ArgumentException>(() => codec.Encode(mismatched, oneWord));
        Assert.AreEqual(original, oneWord[0]);

        var zero = ExactValues(codec.Format)[0];
        Assert.ThrowsExactly<ArgumentException>(() => codec.Encode(zero, Array.Empty<TritNumber>()));
        Assert.ThrowsExactly<ArgumentException>(
            () => codec.Encode(zero, new TritNumber[2]));
    }
}
