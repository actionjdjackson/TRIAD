using System.Text;
using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm string operation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStringOperationTests
{
    private static readonly Utf9TEncoding Codec = Utf9TEncoding.Instance;
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly string[] Samples =
        ["", "A", "AB", "ABC", "AB😀", "A\0\u0CD0😀β", "é", "e\u0301", "\uE000", "\U00010000", "\U0010FFFF"];
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies create behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Create(ExpandedVmHeap heap, string text)
    {
        Assert.IsNull(heap.CreateString(Codec.Encode(text), out var reference));
        return reference;
    }
    /// <summary>Verifies exact text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="reference">The reference the scenario value supplied by this test or contract helper.</param>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    
    private static void ExactText(ExpandedVmHeap heap, TritNumber reference, string text)
    {
        var expected = Codec.Encode(text);
        Assert.IsNull(heap.ValidateStringReference(reference));
        Assert.IsNull(heap.StringCount(reference, out int count));
        Assert.AreEqual(expected.ScalarCount, count);
        if (text.Length == 0)
        {
            Assert.AreEqual(0L, ToInt64(reference));
            return;
        }
        Assert.IsTrue(heap.TryGetLiveHandle(reference, out var handle, out int words));
        Assert.AreEqual(3 + expected.Words.Length, words);
        Assert.AreEqual((long)expected.CodeUnitCount, ToInt64(heap.Read(handle, 1)));
        for (int i = 0; i < expected.Words.Length; i++)
            Assert.AreEqual(expected.Words[i], ToInt64(heap.Read(handle, i + 3)));
    }
    /// <summary>Verifies runes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Rune[] Runes(string text)
    {
        var runes = new List<Rune>();
        foreach (var rune in text.EnumerateRunes()) runes.Add(rune);
        return runes.ToArray();
    }
    /// <summary>Verifies comparisons and concatenations match unicode and canonical codec behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ComparisonsAndConcatenationsMatchUnicodeAndCanonicalCodec()
    {
        var heap = new ExpandedVmHeap();
        var references = Samples.Select(s => Create(heap, s)).ToArray();
        for (int i = 0; i < Samples.Length; i++)
            for (int j = 0; j < Samples.Length; j++)
            {
                string a = Samples[i], b = Samples[j];
                var x = references[i]; var y = references[j];
                var ar = Runes(a).Select(r => r.Value).ToArray();
                var br = Runes(b).Select(r => r.Value).ToArray();
                int expected = ar.Length.CompareTo(br.Length);
                for (int k = 0; k < Math.Min(ar.Length, br.Length); k++)
                    if (ar[k] != br[k]) { expected = ar[k].CompareTo(br[k]); break; }
                var before = State(heap);
                Assert.IsNull(heap.StringCompare(x, y, out int comparison));
                Assert.AreEqual(expected, comparison);
                Assert.AreEqual(before, State(heap));

                Assert.IsNull(heap.StringConcat(x, y, out var result));
                ExactText(heap, result, a + b);
                if (a.Length + b.Length != 0)
                {
                    Assert.AreNotEqual(x, result);
                    Assert.AreNotEqual(y, result);
                }
                ExactText(heap, x, a);
                ExactText(heap, y, b);
            }
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies all scalar slices repack every lane and preserve input behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllScalarSlicesRepackEveryLaneAndPreserveInput()
    {
        var heap = new ExpandedVmHeap();
        foreach (string source in Samples)
        {
            var reference = Create(heap, source);
            var runes = Runes(source);
            for (int start = 0; start <= runes.Length; start++)
                for (int count = 0; count <= runes.Length - start; count++)
                {
                    string expected = string.Concat(runes.Skip(start).Take(count).Select(r => r.ToString()));
                    Assert.IsNull(heap.StringSlice(reference, start, count, out var result));
                    ExactText(heap, result, expected);
                    if (count != 0) Assert.AreNotEqual(reference, result);
                }
            ExactText(heap, reference, source);
        }
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies cross page slices and concatenation keep zero payload pages sparse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CrossPageSlicesAndConcatenationKeepZeroPayloadPagesSparse()
    {
        var heap = new ExpandedVmHeap();
        string zero = new('\u0CD0', 6 * Page);
        var source = Create(heap, zero);
        Assert.AreEqual(1, heap.ResidentPages);
        Assert.IsNull(heap.StringConcat(source, source, out var doubled));
        ExactText(heap, doubled, zero + zero);
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.IsNull(heap.StringSlice(doubled, 1, 3 * Page, out var shifted));
        ExactText(heap, shifted, zero[..(3 * Page)]);
        Assert.AreEqual(3, heap.ResidentPages);
        string mixed = "AB😀" + zero + "Z😀";
        var input = Create(heap, mixed);
        Assert.IsNull(heap.StringSlice(input, 2, 6 * Page + 2, out var result));
        ExactText(heap, result, "😀" + zero + "Z");
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies invalid inputs and full width bounds are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidInputsAndFullWidthBoundsAreAtomic()
    {
        var heap = new ExpandedVmHeap();
        var a = Create(heap, "A");
        var malformed = Create(heap, "B");
        var stale = Create(heap, "C");
        Assert.IsTrue(heap.TryRelease(stale));
        Assert.IsTrue(heap.TryAllocate(4, out var wrongType));
        var handle = ExpandedVmHandle.Unpack(malformed);
        // Nonzero canonical padding, even after the earliest differing scalar.
        heap.Write(handle, 3, FromInt64(Codec.Encode("BC").Words[0]));
        var before = State(heap);
        foreach (var (bad, trap) in new[]
        {
            (malformed, TernaryVmTrap.InvalidEncoding),
            (stale, TernaryVmTrap.MemoryBounds),
            (wrongType.Pack(), TernaryVmTrap.BufferTypeMismatch)
        })
        {
            Assert.AreEqual(trap, heap.StringCompare(a, bad, out _));
            Assert.AreEqual(trap, heap.StringConcat(a, bad, out var failedConcat));
            Assert.AreEqual(0L, ToInt64(failedConcat));
            Assert.AreEqual(trap, heap.StringSlice(bad, 0, 0, out var failedSlice));
            Assert.AreEqual(0L, ToInt64(failedSlice));
            Assert.AreEqual(before, State(heap));
        }
        foreach (var (start, count) in new[] { (-1L, 0L), (0L, -1L), (2L, 0L),
            (1L, 1L), (4_294_967_296L, 0L), (0L, 4_294_967_296L) })
        {
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StringSlice(a, start, count, out var failure));
            Assert.AreEqual(0L, ToInt64(failure));
            Assert.AreEqual(before, State(heap));
        }
        ExactText(heap, a, "A");
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies logical and identifier exhaustion do not consume resources behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalAndIdentifierExhaustionDoNotConsumeResources()
    {
        foreach (var heap in new[] { new ExpandedVmHeap(0, 10, 3, 1), new ExpandedVmHeap(0, Page, 2, 1) })
        {
            var a = Create(heap, "A");
            var b = Create(heap, "B");
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StringConcat(a, b, out var concat));
            Assert.AreEqual(0L, ToInt64(concat));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StringSlice(a, 0, 1, out var slice));
            Assert.AreEqual(0L, ToInt64(slice));
            Assert.IsNull(heap.StringSlice(a, 1, 0, out var empty));
            Assert.AreEqual(0L, ToInt64(empty));
            Assert.AreEqual(before, State(heap));
            heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies physical exhaustion preserves live inputs and next generation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PhysicalExhaustionPreservesLiveInputsAndNextGeneration()
    {
        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 6 * Page,
            ExpandedVmMemoryProfile.LogicalWords));
        for (int i = 1; i < ExpandedVmMemoryProfile.FrameCount; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, FromInt64(0));
        }
        string text = new('A', 3 * (Page - 3));
        var source = Create(heap, text);
        Assert.AreEqual(0, heap.FreeFrames);
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StringSlice(source, 1, 1, out var failed));
        Assert.AreEqual(0L, ToInt64(failed));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StringConcat(source, source, out _));
        Assert.AreEqual(before, State(heap));
        ExactText(heap, source, text);
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.StringSlice(source, 1, 1, out var result));
        Assert.AreEqual(new ExpandedVmHandle(1, 1), ExpandedVmHandle.Unpack(result));
        ExactText(heap, result, "A");
        heap.ValidateAllocationInvariants();
    }
}
