using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains packed heap descriptor codec behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class PackedHeapDescriptorCodecTests
{
    /// <summary>Verifies field behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        // Independent oracle: convert centered value to biased base-3 digits,
    // then map 0/1/2 to -/0/+. No production routing or conversion calls.
    private static string Field(ulong value, int width)
    {
        ulong radix = 1;
        for (int i = 0; i < width; i++) radix *= 3;
        ulong biased = (value + radix / 2) % radix;
        var digits = new char[width];
        for (int i = width - 1; i >= 0; i--)
        {
            digits[i] = "-0+"[(int)(biased % 3)];
            biased /= 3;
        }
        return new string(digits);
    }
    /// <summary>Verifies oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="state">The state the scenario value supplied by this test or contract helper.</param>
    /// <param name="refs">The refs the scenario value supplied by this test or contract helper.</param>
    /// <param name="gen">The gen the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static PackedHeapDescriptor Oracle(int address, int words, HeapBlockState state, ulong refs, ulong gen)
    {
        const ulong r = 59049, g = 7625597484987;
        return new(TritNumber.Parse(Field(refs % r, 10) + "-0+"[(int)state + 1] +
            Field((ulong)words, 8) + Field((ulong)address, 8)),
            TritNumber.Parse(Field(gen % g, 27)),
            TritNumber.Parse("0000" + Field(refs / r, 10) + Field(gen / g, 13)));
    }
    /// <summary>Verifies round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="block">The block the scenario value supplied by this test or contract helper.</param>
    
    private static void RoundTrip(HeapBlockSnapshot block)
    {
        var encoded = PackedHeapDescriptorCodec.Pack(block);
        Assert.AreEqual(Oracle(block.Address, block.Words, block.State, (ulong)block.References, (ulong)block.Generation), encoded);
        Assert.AreEqual(block, PackedHeapDescriptorCodec.Unpack(encoded));
    }
    /// <summary>Verifies every address and length round trips behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EveryAddressAndLengthRoundTrips()
    {
        for (int i = 0; i < 4096; i++)
        {
            RoundTrip(new(i, 1, HeapBlockState.Managed, 1, 1));
            RoundTrip(new(0, i + 1, HeapBlockState.Free, 0, 0));
            RoundTrip(new(i, 4096 - i, HeapBlockState.Pinned, 0, long.MaxValue));
        }
    }
    /// <summary>Verifies limb boundaries and semantic maxima match oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LimbBoundariesAndSemanticMaximaMatchOracle()
    {
        int[] refs = [1, 29524, 29525, 59048, 59049, 59050, 29524 * 59049, 29525 * 59049, int.MaxValue];
        long[] generations = [1, 1162261466, 3812798742493, 3812798742494, 7625597484986, 7625597484987,
            7625597484988, 797161L * 7625597484987L, 797162L * 7625597484987L, long.MaxValue];
        foreach (int reference in refs)
            foreach (long generation in generations)
                RoundTrip(new(3281, 815, HeapBlockState.Managed, reference, generation));
    }
    /// <summary>Verifies seeded random descriptors match oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SeededRandomDescriptorsMatchOracle()
    {
        var random = new Random(420);
        for (int i = 0; i < 10000; i++)
        {
            int address = random.Next(4096);
            var state = (HeapBlockState)random.Next(-1, 2);
            RoundTrip(new(address, random.Next(1, 4097 - address), state,
                state == HeapBlockState.Managed ? (int)random.NextInt64(1, (long)int.MaxValue + 1) : 0,
                state == HeapBlockState.Free ? 0 : random.NextInt64(1, long.MaxValue)));
        }
    }
    /// <summary>Verifies invalid semantic inputs and malformed words are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidSemanticInputsAndMalformedWordsAreRejected()
    {
        var b = new HeapBlockSnapshot(0, 1, HeapBlockState.Managed, 1, 1);
        foreach (var invalid in new[] { b with { Address = -1 }, b with { Address = 4096 }, b with { Words = 0 },
            b with { Words = 4097 }, b with { Address = 4095, Words = 2 }, b with { References = -1 },
            b with { References = 0 }, b with { Generation = 0 }, b with { Generation = -1 },
            b with { State = (HeapBlockState)2 }, b with { State = HeapBlockState.Pinned }, b with { State = HeapBlockState.Free } })
            Assert.ThrowsExactly<ArgumentException>(() => PackedHeapDescriptorCodec.Pack(invalid));
        var p = PackedHeapDescriptorCodec.Pack(b);
        var zero = TritNumber.Parse(new string('0', 27));
        Assert.ThrowsExactly<FormatException>(() => PackedHeapDescriptorCodec.Unpack(default));
        Assert.ThrowsExactly<FormatException>(() => PackedHeapDescriptorCodec.Unpack(new(zero, zero, zero)));
        Assert.ThrowsExactly<FormatException>(() => PackedHeapDescriptorCodec.Unpack(p with { Word1 = TritNumber.Parse("0") }));
        Assert.ThrowsExactly<FormatException>(() => PackedHeapDescriptorCodec.Unpack(p with { Word2 = TritFieldAlu.Insert(p.Word2, TritNumber.Parse("+"), 23, 1) }));
        foreach (var invalid in new[] { Oracle(4096, 1, HeapBlockState.Managed, 1, 1),
            Oracle(0, 4097, HeapBlockState.Managed, 1, 1), Oracle(4095, 2, HeapBlockState.Managed, 1, 1),
            Oracle(0, 1, HeapBlockState.Managed, (ulong)int.MaxValue + 1, 1),
            Oracle(0, 1, HeapBlockState.Managed, 1, (ulong)long.MaxValue + 1),
            Oracle(0, 1, HeapBlockState.Managed, 3486784400, 12157665459056928800UL),
            Oracle(0, 1, HeapBlockState.Free, 0, 1), Oracle(0, 1, HeapBlockState.Pinned, 1, 1),
            Oracle(0, 1, HeapBlockState.Pinned, 0, 0), Oracle(0, 1, HeapBlockState.Managed, 0, 1) })
            Assert.ThrowsExactly<FormatException>(() => PackedHeapDescriptorCodec.Unpack(invalid));
    }
    /// <summary>Verifies isolated behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="before">The before the scenario value supplied by this test or contract helper.</param>
    /// <param name="after">The after the scenario value supplied by this test or contract helper.</param>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <param name="secondWord">The second word the scenario value supplied by this test or contract helper.</param>
    /// <param name="secondStart">The second start the scenario value supplied by this test or contract helper.</param>
    /// <param name="secondWidth">The second width the scenario value supplied by this test or contract helper.</param>
    
    private static void Isolated(PackedHeapDescriptor before, PackedHeapDescriptor after, int word, int start, int width,
        int secondWord = -1, int secondStart = 0, int secondWidth = 0)
    {
        TritNumber[] a = [before.Word0, before.Word1, before.Word2], b = [after.Word0, after.Word1, after.Word2];
        for (int w = 0; w < 3; w++)
            for (int t = 0; t < 27; t++)
                if (!(w == word && t >= start && t < start + width) &&
                    !(w == secondWord && t >= secondStart && t < secondStart + secondWidth))
                    Assert.AreEqual(a[w].GetDigit(t), b[w].GetDigit(t));
    }
    /// <summary>Verifies updates preserve unrelated trits and reject overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UpdatesPreserveUnrelatedTritsAndRejectOverflow()
    {
        var b = new HeapBlockSnapshot(3280, 10, HeapBlockState.Managed, 59048, 7625597484986);
        var p = PackedHeapDescriptorCodec.Pack(b);
        var address = PackedHeapDescriptorCodec.WithAddress(p, 3281);
        Isolated(p, address, 0, 0, 8);
        Assert.AreEqual(b with { Address = 3281 }, PackedHeapDescriptorCodec.Unpack(address));
        var length = PackedHeapDescriptorCodec.WithLength(p, 20);
        Isolated(p, length, 0, 8, 8);
        Assert.AreEqual(b with { Words = 20 }, PackedHeapDescriptorCodec.Unpack(length));
        var references = PackedHeapDescriptorCodec.IncrementReferences(p);
        Isolated(p, references, 0, 17, 10, 2, 13, 10);
        Assert.AreEqual(b with { References = 59049 }, PackedHeapDescriptorCodec.Unpack(references));
        var generation = PackedHeapDescriptorCodec.WithGeneration(p, 7625597484987);
        Isolated(p, generation, 1, 0, 27, 2, 0, 13);
        Assert.AreEqual(b with { Generation = 7625597484987 }, PackedHeapDescriptorCodec.Unpack(generation));
        Assert.ThrowsExactly<OverflowException>(() => PackedHeapDescriptorCodec.IncrementReferences(PackedHeapDescriptorCodec.WithReferences(p, int.MaxValue)));
        Assert.ThrowsExactly<OverflowException>(() => PackedHeapDescriptorCodec.NextGeneration(long.MaxValue));
        Assert.AreEqual(1L, PackedHeapDescriptorCodec.NextGeneration(0));
        Assert.ThrowsExactly<ArgumentException>(() => PackedHeapDescriptorCodec.WithReferences(p, 0));
        Assert.ThrowsExactly<ArgumentException>(() => PackedHeapDescriptorCodec.WithGeneration(p, 0));
        Assert.ThrowsExactly<ArgumentException>(() => PackedHeapDescriptorCodec.WithAddress(p, 4095));
        Assert.ThrowsExactly<ArgumentException>(() => PackedHeapDescriptorCodec.WithLength(p, 817));
        Assert.AreEqual(b, PackedHeapDescriptorCodec.Unpack(p));
        var free = PackedHeapDescriptorCodec.Pack(b with { State = HeapBlockState.Free, References = 0, Generation = 0 });
        Assert.ThrowsExactly<InvalidOperationException>(() => PackedHeapDescriptorCodec.IncrementReferences(free));
        Assert.AreEqual(HeapBlockState.Free, PackedHeapDescriptorCodec.Unpack(free).State);
    }
}
