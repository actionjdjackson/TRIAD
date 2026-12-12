using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class CompactHeapReferenceTests
{
    private static void RoundTrip(HeapHandle handle)
    {
        var arithmetic = CompactHeapReference.PackArithmetic(handle);
        var fields = CompactHeapReference.PackFields(handle);
        Assert.AreEqual(27, fields.Width);
        Assert.AreEqual(arithmetic, fields);
        Assert.AreEqual(handle, CompactHeapReference.UnpackArithmetic(arithmetic));
        Assert.AreEqual(handle, CompactHeapReference.UnpackFields(fields));
    }

    [TestMethod]
    public void NullAndAddressZeroAreDistinct()
    {
        RoundTrip(default);
        Assert.AreEqual(new string('0', 27), CompactHeapReference.PackFields(default).ToString());
        RoundTrip(new HeapHandle(0, 1));
        Assert.AreNotEqual(CompactHeapReference.PackFields(default),
            CompactHeapReference.PackFields(new HeapHandle(0, 1)));
        Assert.AreEqual(new string('0', 18) + "+" + new string('0', 8),
            CompactHeapReference.PackFields(new HeapHandle(0, 1)).ToString());
        Assert.AreEqual(new string('0', 18) + "-" + new string('0', 8),
            CompactHeapReference.PackFields(new HeapHandle(0, CompactHeapReference.MaximumGeneration)).ToString());
        Assert.AreEqual(new string('0', 18) + "+" + new string('-', 8),
            CompactHeapReference.PackFields(new HeapHandle(3281, 1)).ToString());
    }

    [TestMethod]
    public void EveryAddressAtGenerationBoundaries()
    {
        long middle = CompactHeapReference.MaximumGeneration / 2;
        long[] generations = [1, 2, 3, middle - 1, middle, middle + 1,
            CompactHeapReference.MaximumGeneration - 1, CompactHeapReference.MaximumGeneration];
        foreach (long generation in generations)
            for (int address = 0; address < CompactHeapReference.AddressCount; address++)
                RoundTrip(new HeapHandle(address, generation));
    }

    [TestMethod]
    public void RandomizedHandlesAgreeAcrossCodecs()
    {
        var random = new Random(729);
        for (int i = 0; i < 20000; i++)
            RoundTrip(new HeapHandle(random.Next(CompactHeapReference.AddressCount),
                random.NextInt64(1, CompactHeapReference.GenerationRadix)));
    }

    // Independent construction of a field pattern from a centered residue.
    private static string Field(long value, int width)
    {
        long radix = 1;
        for (int i = 0; i < width; i++) radix *= 3;
        if (value > radix / 2) value -= radix;
        long biased = value + radix / 2;
        var digits = new char[width];
        for (int i = width - 1; i >= 0; i--)
        {
            digits[i] = "-0+"[(int)(biased % 3)];
            biased /= 3;
        }
        return new string(digits);
    }

    [TestMethod]
    public void EveryAddressPatternIsValidatedIncludingReservedPatterns()
    {
        foreach (long generation in new[] { 0L, 1L, CompactHeapReference.MaximumGeneration })
        {
            for (int address = 0; address < CompactHeapReference.AddressRadix; address++)
            {
                var word = TritNumber.Parse(Field(generation, 19) + Field(address, 8));
                if ((generation == 0 && address == 0) ||
                    (generation > 0 && address < CompactHeapReference.AddressCount))
                {
                    var expected = new HeapHandle(address, generation);
                    Assert.AreEqual(expected, CompactHeapReference.UnpackArithmetic(word));
                    Assert.AreEqual(expected, CompactHeapReference.UnpackFields(word));
                }
                else
                {
                    Assert.ThrowsExactly<FormatException>(() => CompactHeapReference.UnpackArithmetic(word));
                    Assert.ThrowsExactly<FormatException>(() => CompactHeapReference.UnpackFields(word));
                }
            }
        }
    }

    [TestMethod]
    public void InvalidHandlesAndWidthsAreRejected()
    {
        HeapHandle[] invalid = [new(-1, 1), new(4096, 1), new(1, 0), new(0, -1),
            new(0, CompactHeapReference.GenerationRadix), new(0, long.MaxValue)];
        foreach (var handle in invalid)
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => CompactHeapReference.PackArithmetic(handle));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => CompactHeapReference.PackFields(handle));
        }
        foreach (int width in new[] { 1, 26, 28, 256 })
        {
            var word = TritNumber.Parse(new string('0', width));
            Assert.ThrowsExactly<ArgumentException>(() => CompactHeapReference.UnpackArithmetic(word));
            Assert.ThrowsExactly<ArgumentException>(() => CompactHeapReference.UnpackFields(word));
        }
        Assert.ThrowsExactly<ArgumentNullException>(() => CompactHeapReference.UnpackArithmetic(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => CompactHeapReference.UnpackFields(null!));
    }

    [TestMethod]
    public void GenerationExhaustionNeverWraps()
    {
        Assert.AreEqual(1L, CompactHeapReference.NextGeneration(0));
        Assert.AreEqual(CompactHeapReference.MaximumGeneration,
            CompactHeapReference.NextGeneration(CompactHeapReference.MaximumGeneration - 1));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            CompactHeapReference.NextGeneration(CompactHeapReference.MaximumGeneration));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => CompactHeapReference.NextGeneration(-1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => CompactHeapReference.NextGeneration(long.MaxValue));
    }

    [TestMethod]
    public void DecodedStaleHandleIsRejectedByAllocator()
    {
        var heap = new TernaryHeapAllocator(0, 1);
        Assert.IsTrue(heap.TryAllocate(1, out var old));
        var encoded = CompactHeapReference.PackFields(old);
        Assert.IsTrue(heap.Release(old));
        Assert.IsTrue(heap.TryAllocate(1, out var current));
        Assert.AreEqual(old.Address, current.Address);
        Assert.AreNotEqual(encoded, CompactHeapReference.PackFields(current));
        var stale = CompactHeapReference.UnpackArithmetic(encoded);
        Assert.ThrowsExactly<InvalidOperationException>(() => heap.GetSize(stale));
        Assert.AreEqual(1, heap.GetSize(CompactHeapReference.UnpackFields(CompactHeapReference.PackArithmetic(current))));
        Assert.IsTrue(heap.Release(current));
        heap.ValidateInvariants();
    }
}
