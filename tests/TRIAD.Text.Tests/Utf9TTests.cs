using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Text;
using System.Text;

namespace Triad.Text.Tests;

/// <summary>Exercises exhaustive scalar and code-unit round trips, word packing, string indexing and malformed UTF-9T inputs.</summary>
[TestClass]
public class Utf9TTests
{
    /// <summary>Gets the shared UTF-9T encoder and decoder used by string-level tests.</summary>
    private static Utf9TEncoding Codec => Utf9TEncoding.Instance;
    /// <summary>Checks every valid Unicode scalar for a canonical one- or two-unit encoding and exact decode length.</summary>
    [TestMethod]
    public void EveryUnicodeScalarRoundTrips()
    {
        Span<Utf9TCodeUnit> units = stackalloc Utf9TCodeUnit[2];
        int total = 0;
        for (int scalar = 0; scalar <= UnicodeScalar.Maximum; scalar++)
        {
            if (!UnicodeScalar.IsValid(scalar)) continue;
            int n = Utf9TEncoding.EncodeScalar(scalar, units);
            if (n != (scalar < 6561 ? 1 : 2) || Utf9TEncoding.DecodeScalar(units[..n], out int consumed) != scalar || consumed != n)
                Assert.Fail($"Failed U+{scalar:X}");
            total++;
        }
        Assert.AreEqual(1112064, total);
    }
    /// <summary>Reconstructs all signed nine-trit unit patterns from their control and payload fields.</summary>
    [TestMethod]
    public void EveryUnitPatternRoundTrips()
    {
        for (int i = -9841; i <= 9841; i++)
        {
            var unit = new Utf9TCodeUnit(i);
            Assert.AreEqual(unit, Utf9TCodeUnit.Create(unit.Control, unit.Payload));
        }
    }
    /// <summary>Checks known encodings at zero, ASCII, the unit-count transition and the maximum Unicode scalar.</summary>
    [TestMethod]
    public void BoundariesAndKnownVectors()
    {
        Span<Utf9TCodeUnit> u = stackalloc Utf9TCodeUnit[2];
        Assert.AreEqual(1, Utf9TEncoding.EncodeScalar(0, u));
        Assert.AreEqual(-3280, u[0].Value);
        Assert.AreEqual(1, Utf9TEncoding.EncodeScalar(65, u));
        Assert.AreEqual(-3215, u[0].Value);
        Assert.AreEqual(1, Utf9TEncoding.EncodeScalar(6560, u));
        Assert.AreEqual(3280, u[0].Value);
        Assert.AreEqual(2, Utf9TEncoding.EncodeScalar(6561, u));
        Assert.AreEqual(3282, u[0].Value);
        Assert.AreEqual(-9841, u[1].Value);
        Assert.AreEqual(2, Utf9TEncoding.EncodeScalar(0x10FFFF, u));
        Assert.AreEqual(0x10FFFF, Utf9TEncoding.DecodeScalar(u, out _));
    }
    /// <summary>Checks all 27 triples of control trits and each permitted word padding length.</summary>
    [TestMethod]
    public void EveryControlTripleAndPaddingMask()
    {
        for (int a = -1; a <= 1; a++)
        for (int b = -1; b <= 1; b++)
        for (int c = -1; c <= 1; c++)
        {
            int[] controls = [a,b,c];
            var units = controls.Select(x => Utf9TCodeUnit.Create((Utf9TControl)x, 123)).ToArray();
            var word = Utf9TWord.Pack(units);
            for (int i = 0; i < 3; i++) Assert.AreEqual(units[i], word.GetUnit(i));
            for (int n = 0; n <= 3; n++)
            {
                int expected = 0;
                for (int i = 0; i < n; i++) if (controls[i] != -1) expected |= 1 << i;
                Assert.AreEqual(expected, word.ScalarStartMask(n));
                Assert.AreEqual(controls.Take(n).Count(x => x != -1), word.CountScalarStarts(n));
            }
        }
    }
    /// <summary>Checks word extrema and 10,000 seeded random triples for lossless unit packing.</summary>
    [TestMethod]
    public void WordExtremesAndRandomPacking()
    {
        foreach (long value in new[] {-Utf9TWord.Maximum, 0, Utf9TWord.Maximum})
        {
            var word = new Utf9TWord(value);
            Assert.AreEqual(word, Utf9TWord.Pack(Enumerable.Range(0,3).Select(word.GetUnit).ToArray()));
        }
        var random = new Random(729);
        for (int i = 0; i < 10000; i++)
        {
            var units = Enumerable.Range(0,3).Select(_ => new Utf9TCodeUnit(random.Next(-9841,9842))).ToArray();
            var word = Utf9TWord.Pack(units);
            CollectionAssert.AreEqual(units, Enumerable.Range(0,3).Select(word.GetUnit).ToArray());
        }
    }
    /// <summary>Checks whole-string round trips, scalar and unit counts, indexed scalar access and out-of-range rejection.</summary>
    /// <param name="original">Test string containing the selected Unicode scalar sequence.</param>
    [TestMethod]
    [DataRow("")]
    [DataRow("Hello, ternary world!")]
    [DataRow("ab😀πשלום世界")]
    [DataRow("a\u0301\0\uFEFF")]
    [DataRow("😀😀😀")]
    public void StringsRoundTripAndIndex(string original)
    {
        var packed = Codec.Encode(original);
        Assert.AreEqual(original, Codec.Decode(packed));
        var list = new List<int>();
        foreach (var rune in original.EnumerateRunes()) list.Add(rune.Value);
        int[] scalars = list.ToArray();
        Assert.AreEqual(scalars.Length, packed.ScalarCount);
        Assert.AreEqual(scalars.Sum(s => s < 6561 ? 1 : 2), packed.CodeUnitCount);
        for (int i = 0; i < scalars.Length; i++) Assert.AreEqual(scalars[i], Codec.GetScalar(packed,i));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Codec.GetScalar(packed, scalars.Length));
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(original), Encoding.UTF8.GetBytes(Codec.Decode(packed)));
    }
    /// <summary>Checks a two-unit scalar that crosses a word boundary and requires zero-valued trailing padding.</summary>
    [TestMethod]
    public void CrossWordSequenceAndCanonicalPadding()
    {
        var p = Codec.Encode("ab😀");
        Assert.AreEqual(4, p.CodeUnitCount);
        Assert.AreEqual(2, p.Words.Length);
        Assert.AreEqual(Utf9TControl.Start, new Utf9TWord(p.Words[0]).GetUnit(2).Control);
        var last = new Utf9TWord(p.Words[1]);
        Assert.AreEqual(Utf9TControl.Continuation,last.GetUnit(0).Control);
        Assert.AreEqual(0,last.GetUnit(1).Value);
        Assert.AreEqual(0,last.GetUnit(2).Value);
    }
    /// <summary>Rejects invalid control sequences, overlong encodings, invalid scalar values and unpaired UTF-16 surrogates.</summary>
    [TestMethod]
    public void RejectMalformedSequences()
    {
        var start = Utf9TControl.Start; var cont = Utf9TControl.Continuation;
        // Construct a test code unit from its control and payload fields.
        Utf9TCodeUnit U(Utf9TControl c,int p) => Utf9TCodeUnit.Create(c,p);
        foreach (var units in new[] {
            new[] { U(cont,0) }, new[] { U(start,1) },
            new[] { U(start,1), U(start,1) },
            new[] { U(start,0), U(cont,65) },
            new[] { U(start,0xD800/6561), U(cont,0xD800%6561) },
            new[] { U(start,0x110000/6561), U(cont,0x110000%6561) } })
            Assert.ThrowsExactly<FormatException>(() => Utf9TEncoding.DecodeScalar(units,out _));
        foreach (int bad in new[]{-1,0xD800,0xDFFF,0x110000})
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Utf9TEncoding.EncodeScalar(bad,new Utf9TCodeUnit[2]));
        Assert.ThrowsExactly<FormatException>(() => Codec.Encode(new string((char)0xD800,1)));
    }
    /// <summary>Rejects inconsistent counts, backing word lengths and noncanonical packed text descriptors.</summary>
    [TestMethod]
    public void RejectMalformedDescriptors()
    {
        var p = Codec.Encode("A");
        var bad = new[] {
            new PackedTernaryText(2,1,1,p.Words),
            new PackedTernaryText(1,1,1,Array.Empty<long>()),
            new PackedTernaryText(1,0,1,p.Words),
            new PackedTernaryText(1,1,1,new[]{p.Words[0]+19683}),
            new PackedTernaryText(1,1,2,Codec.Encode("AB").Words) };
        foreach (var item in bad) Assert.ThrowsExactly<FormatException>(() => Codec.Validate(item));
    }
}
