using Triad.TernaryAlu;
using Triad.TernaryAlu.PackedResearch;

namespace TernaryAlu.Tests;

[TestClass]
public sealed class PackedRepresentationCodecTests
{
    private static readonly IRepresentationCodec[] Codecs = [new UnpackedByteCodec(), new TwoBitCodec()];

    [TestMethod]
    public void BothRepresentationsRoundTripExhaustiveValuesThroughWidthSix()
    {
        foreach (var codec in Codecs)
        for (int width = 1; width <= 6; width++)
        {
            int count = 1;
            for (int i = 0; i < width; i++)
                count *= 3;
            for (int value = 0; value < count; value++)
            {
                var input = TritNumber.Parse(ToDigits(value, width));
                byte[] encoded = codec.Encode(input);
                Assert.HasCount(codec.StorageBytes(width), encoded, $"{codec.Name}, width={width}");
                Assert.AreEqual(input, codec.Decode(encoded, width), $"{codec.Name}, width={width}, value={input}");
            }
        }
    }

    [TestMethod]
    public void EncodersUseTheDocumentedDigitCodesAndLeastSignificantFirstLaneOrder()
    {
        var twoBit = new TwoBitCodec();
        var unpacked = new UnpackedByteCodec();

        CollectionAssert.AreEqual(new byte[] { 0b0110_0001 }, twoBit.Encode(TritNumber.Parse("+-0+")));
        CollectionAssert.AreEqual(new byte[] { 0b0001_1000 }, twoBit.Encode(TritNumber.Parse("+-0")));
        CollectionAssert.AreEqual(new byte[] { 0xff, 0x00, 0x01 }, unpacked.Encode(TritNumber.Parse("+0-")));
    }

    [TestMethod]
    public void TwoBitRepresentationRejectsReservedCodesAndNoncanonicalPartialBytes()
    {
        var codec = new TwoBitCodec();

        Assert.ThrowsExactly<FormatException>(() => codec.Decode([0b11], 1));
        Assert.ThrowsExactly<FormatException>(() => codec.Decode([0b0000_0100], 1));
        Assert.ThrowsExactly<FormatException>(() => codec.Decode([0b1000_0000], 3));
        Assert.ThrowsExactly<ArgumentException>(() => codec.Decode([0], 5));
    }

    [TestMethod]
    public void UnpackedRepresentationRejectsInvalidDigitBytes()
    {
        var codec = new UnpackedByteCodec();

        Assert.ThrowsExactly<FormatException>(() => codec.Decode([0x02], 1));
        Assert.ThrowsExactly<FormatException>(() => codec.Decode([0xfe], 1));
        Assert.ThrowsExactly<ArgumentException>(() => codec.Decode([0], 2));
    }

    [TestMethod]
    public void BothRepresentationsHandleEverySupportedWidthAndPartialStorageUnits()
    {
        foreach (var codec in Codecs)
        for (int width = 1; width <= TritNumber.MaximumWidth; width++)
        {
            string pattern = string.Concat(Enumerable.Repeat("+0-", (width + 2) / 3))[..width];
            var samples = new[]
            {
                TritNumber.Parse(new string('-', width)),
                TritNumber.Parse(new string('0', width)),
                TritNumber.Parse(new string('+', width)),
                TritNumber.Parse(pattern)
            };
            foreach (var sample in samples)
                Assert.AreEqual(sample, codec.Decode(codec.Encode(sample), width), $"{codec.Name}, width={width}");
        }
    }

    private static string ToDigits(int value, int width)
    {
        var digits = new char[width];
        for (int i = 0; i < width; i++)
        {
            digits[width - i - 1] = (value % 3) switch
            {
                0 => '-',
                1 => '0',
                _ => '+'
            };
            value /= 3;
        }
        return new string(digits);
    }
}
