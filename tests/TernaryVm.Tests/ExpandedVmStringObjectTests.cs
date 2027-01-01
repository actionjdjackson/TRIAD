using Triad.Text;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm string object behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmStringObjectTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly Utf9TEncoding Codec = Utf9TEncoding.Instance;
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies empty string uses zero without any allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyStringUsesZeroWithoutAnyAllocation()
    {
        var heap = new ExpandedVmHeap(0, Page, 1, 1);
        var before = State(heap);
        Assert.IsNull(heap.CreateString(Codec.Encode(""), out var empty));
        Assert.AreEqual(0L, ToInt64(empty));
        Assert.IsNull(heap.ValidateStringReference(empty));
        Assert.IsNull(heap.StringCount(empty, out int count));
        Assert.AreEqual(0, count);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StringAt(empty, 0, out _));
        Assert.AreEqual(before, State(heap));
        Assert.IsNull(heap.CreateString(Codec.Encode("A"), out var first));
        Assert.AreEqual(new ExpandedVmHandle(0, 1), ExpandedVmHandle.Unpack(first));
        // Empty strings remain available even with the identifier limit exhausted.
        Assert.IsNull(heap.CreateString(Codec.Encode(""), out var anotherEmpty));
        Assert.AreEqual(empty, anotherEmpty);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies unicode scalar indexing matches reference across word boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnicodeScalarIndexingMatchesReferenceAcrossWordBoundaries()
    {
        var heap = new ExpandedVmHeap();
        foreach (string source in new[] { "AB😀", "Aβ\0😀e\u0301", "é", "\u0CD0", char.ConvertFromUtf32(0x10FFFF) })
        {
            var text = Codec.Encode(source);
            Assert.IsNull(heap.CreateString(text, out var reference));
            Assert.IsTrue(heap.TryGetLiveHandle(reference, out var h, out int words));
            Assert.AreEqual(3 + text.Words.Length, words);
            Assert.AreEqual((long)text.ScalarCount, ToInt64(heap.Read(h, 0)));
            Assert.AreEqual((long)text.CodeUnitCount, ToInt64(heap.Read(h, 1)));
            Assert.AreEqual((long)ExpandedVmMemoryProfile.StringObjectTag, ToInt64(heap.Read(h, 2)));
            for (int i = 0; i < text.Words.Length; i++)
                Assert.AreEqual(text.Words[i], ToInt64(heap.Read(h, 3 + i)));
            var alias = reference;
            Assert.IsNull(heap.ValidateStringReference(alias));
            Assert.IsNull(heap.StringCount(alias, out int count));
            Assert.AreEqual(text.ScalarCount, count);
            for (int i = 0; i < count; i++)
            {
                Assert.IsNull(heap.StringAt(alias, i, out int scalar));
                Assert.AreEqual(Codec.GetScalar(text, i), scalar);
            }
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StringAt(alias, -1, out _));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StringAt(alias, count, out _));
        }
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies zero packed payload stays demand zero without meaning empty or nul behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ZeroPackedPayloadStaysDemandZeroWithoutMeaningEmptyOrNul()
    {
        var heap = new ExpandedVmHeap();
        var text = Codec.Encode(new string('\u0CD0', 6 * Page));
        Assert.AreEqual(2 * Page, text.Words.Length);
        Assert.AreEqual(0L, text.Words[0]);
        Assert.AreNotEqual(0L, Codec.Encode("\0").Words[0]);
        Assert.IsNull(heap.CreateString(text, out var reference));
        Assert.AreNotEqual(0L, ToInt64(reference));
        Assert.AreEqual(2 * Page + 3, heap.LiveWords);
        Assert.AreEqual(3, heap.MappedPages);
        Assert.AreEqual(1, heap.ResidentPages);
        Assert.IsNull(heap.StringCount(reference, out int count));
        Assert.AreEqual(6 * Page, count);
        Assert.IsNull(heap.StringAt(reference, count - 1, out int scalar));
        Assert.AreEqual(0x0CD0, scalar);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies physical preflight fails without allocating then succeeds with second frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PhysicalPreflightFailsWithoutAllocatingThenSucceedsWithSecondFrame()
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
        Assert.AreEqual(1, heap.FreeFrames);
        var text = Codec.Encode(new string('A', 3 * Page));
        var before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CreateString(text, out var failed));
        Assert.AreEqual(0L, ToInt64(failed));
        Assert.AreEqual(before, State(heap));
        heap.ValidateAllocationInvariants();
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.CreateString(text, out var reference));
        Assert.AreEqual(new ExpandedVmHandle(0, 1), ExpandedVmHandle.Unpack(reference));
        Assert.AreEqual(2, heap.ResidentPages);
        Assert.AreEqual(0, heap.FreeFrames);
        Assert.IsNull(heap.StringAt(reference, 3 * Page - 1, out int scalar));
        Assert.AreEqual((int)'A', scalar);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies logical and identifier exhaustion do not consume resources behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LogicalAndIdentifierExhaustionDoNotConsumeResources()
    {
        foreach (var heap in new[] { new ExpandedVmHeap(0, 4, 2, 1), new ExpandedVmHeap(0, Page, 1, 1) })
        {
            Assert.IsNull(heap.CreateString(Codec.Encode("A"), out var reference));
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CreateString(Codec.Encode("B"), out var failed));
            Assert.AreEqual(0L, ToInt64(failed));
            Assert.AreEqual(before, State(heap));
            Assert.IsNull(heap.ValidateStringReference(reference));
            heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies invalid descriptors are rejected before allocating behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidDescriptorsAreRejectedBeforeAllocating()
    {
        var heap = new ExpandedVmHeap(0, Page, 1, 1);
        var a = Codec.Encode("A");
        var malformed = new[]
        {
            new PackedTernaryText(2, 1, 1, a.Words),
            new PackedTernaryText(1, 2, 1, a.Words),
            new PackedTernaryText(1, 1, 1, [a.Words[0] + Utf9TCodeUnit.Radix]),
            new PackedTernaryText(1, 1, 2, [Utf9TWord.Pack([
                Utf9TCodeUnit.Create(Utf9TControl.Start, 0),
                Utf9TCodeUnit.Create(Utf9TControl.Continuation, 1)]).Value]),
            new PackedTernaryText(1, 1, 1, []),
        };
        var before = State(heap);
        foreach (var text in malformed)
        {
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.CreateString(text, out var failed));
            Assert.AreEqual(0L, ToInt64(failed));
            Assert.AreEqual(before, State(heap));
        }
        Assert.IsNull(heap.CreateString(a, out var reference));
        Assert.AreEqual(new ExpandedVmHandle(0, 1), ExpandedVmHandle.Unpack(reference));
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies malformed heap payload and wrong type are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedHeapPayloadAndWrongTypeAreRejected()
    {
        var heap = new ExpandedVmHeap();
        var text = Codec.Encode("ABCD");
        Assert.IsNull(heap.CreateString(text, out var reference));
        var h = ExpandedVmHandle.Unpack(reference);
        heap.Write(h, 4, FromInt64(text.Words[1] + Utf9TCodeUnit.Radix));
        // Even a valid first scalar cannot hide invalid trailing padding.
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.StringAt(reference, 0, out int scalar));
        Assert.AreEqual(0, scalar);
        heap.Write(h, 4, FromInt64(text.Words[1]));
        heap.Write(h, 1, FromInt64(3812798742493L));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.StringCount(reference, out int count));
        Assert.AreEqual(0, count);
        heap.Write(h, 1, FromInt64(text.CodeUnitCount));
        heap.Write(h, 0, FromInt64(0));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ValidateStringReference(reference));
        heap.Write(h, 0, FromInt64(text.ScalarCount));
        heap.Write(h, 2, FromInt64(ExpandedVmMemoryProfile.CharArrayTag));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ValidateStringReference(reference));
        heap.Write(h, 2, FromInt64(ExpandedVmMemoryProfile.StringObjectTag));
        Assert.IsNull(heap.ValidateStringReference(reference));
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies stale string handle cannot refer to reused object behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StaleStringHandleCannotReferToReusedObject()
    {
        var heap = new ExpandedVmHeap(0, Page, 1, 2);
        Assert.IsNull(heap.CreateString(Codec.Encode("Old"), out var old));
        // Only raw heap tests release string objects at this stage.
        heap.Release(ExpandedVmHandle.Unpack(old));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ValidateStringReference(old));
        Assert.IsNull(heap.CreateString(Codec.Encode("New"), out var fresh));
        Assert.AreEqual(new ExpandedVmHandle(0, 2), ExpandedVmHandle.Unpack(fresh));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StringAt(old, 0, out _));
        Assert.IsNull(heap.StringAt(fresh, 0, out int scalar));
        Assert.AreEqual((int)'N', scalar);
        heap.ValidateAllocationInvariants();
    }
}
