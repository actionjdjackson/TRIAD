using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex array identity behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmComplexArrayIdentityTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly int[] Tags = [32, 33];
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Gets or sets the bad value used by the surrounding test scenario.</summary>
        private static TritNumber Bad => FromInt64(1); // Unnormalized nonzero F27 at exponent 0.
    /// <summary>Verifies format id behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static int FormatId(int tag) => tag == 32 ? TernaryVmFloatCodec.RangeFormatId : TernaryVmFloatCodec.PrecisionFormatId;
    /// <summary>Verifies values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryFloatValue[] Values(int tag)
    {
        var format = TernaryVmFloatCodec.GetFormat(FormatId(tag));
        // Executes a local helper step used by the surrounding test scenario.
                TernaryFloatValue Finite(long sign, int exp) => TernaryFloatValue.Finite(format, FromInt64(sign, format.Precision), exp);
        return [
            Finite(0, format.MinimumExponent), Finite(1, format.MinimumExponent),
            Finite(-1, format.MinimumExponent),
            Finite(ToInt64(format.MinimumNormalSignificand), 0),
            Finite(ToInt64(format.MaximumSignificand), format.MaximumExponent),
            Finite(-ToInt64(format.MaximumSignificand), format.MaximumExponent),
            TernaryFloatValue.NaN(format), TernaryFloatValue.PositiveInfinity(format),
            TernaryFloatValue.NegativeInfinity(format)
        ];
    }
    /// <summary>Verifies scalar behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="which">The which the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Scalar(int tag, int which) => TernaryVmFloatCodec.Encode(Values(tag)[which], FormatId(tag));
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="w">The w the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber w) => ExpandedVmHandle.Unpack(w);
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle Backing(ExpandedVmHeap h, TritNumber id) => H(h.Read(H(id), 1));
    /// <summary>Verifies heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="memory">The memory the scenario value supplied by this test or contract helper.</param>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="identifiers">The identifiers the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmHeap Heap(ExpandedVmMemory? memory = null, int words = 10 * Page, int identifiers = 256) =>
        new(memory ?? new ExpandedVmMemory(), 0, words, identifiers, ExpandedVmHandle.MaximumGeneration,
            enableStringOwnership: true, enableComplexArrayIdentities: true);
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (int, int, int, int, int, int) State(ExpandedVmHeap h) =>
        (h.LiveCount, h.LiveWords, h.MappedPages, h.ResidentPages, h.FreeFrames, h.ReservedTableEntries);
    /// <summary>Verifies create behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <param name="fixedCapacity">The fixed capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Create(ExpandedVmHeap heap, int tag, int length, int capacity, bool fixedCapacity = false)
    {
        Assert.IsNull(heap.CreateComplexArrayIdentity(length, capacity, tag, fixedCapacity, out var id));
        return id;
    }
    /// <summary>Verifies cell behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="real">The real the scenario value supplied by this test or contract helper.</param>
    /// <param name="imaginary">The imaginary the scenario value supplied by this test or contract helper.</param>
    
    private static void Cell(ExpandedVmHeap heap, TritNumber id, long index, int tag, TritNumber real, TritNumber imaginary)
    {
        Assert.IsNull(heap.LoadComplexArrayIdentity(id, index, tag, out var r, out var i));
        Assert.AreEqual(real, r);
        Assert.AreEqual(imaginary, i);
    }
    /// <summary>Verifies drop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="roots">The roots the scenario values supplied by this test or contract helper.</param>
    
    private static void Drop(ExpandedVmHeap heap, params TritNumber[] roots)
    {
        foreach (var id in roots)
        {
            Assert.IsNull(heap.ArrayIdentityReference(id, -1));
            heap.ValidateAllocationInvariants();
        }
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
    }
    /// <summary>Verifies limit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="memory">The memory the scenario value supplied by this test or contract helper.</param>
    /// <param name="free">The free the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Occupy external frames outside the tested heap. Return the last
    // blocker so retrying with one extra frame need not change the heap.
    private static int Limit(ExpandedVmMemory memory, int free)
    {
        int address = ExpandedVmMemoryProfile.LogicalWords;
        while (memory.FreeFrames > free)
        {
            address -= Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.AreEqual(free, memory.FreeFrames);
        return address;
    }
    /// <summary>Verifies codec preserves all component combinations and independent zero sentinels behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CodecPreservesAllComponentCombinationsAndIndependentZeroSentinels()
    {
        int cases = 0;
        foreach (int tag in Tags)
        {
            var codec = ProtectedComplexElementCodec.ForSignedTag(tag);
            Assert.AreSame(codec, ProtectedComplexElementCodec.ForSignedTag(-tag));
            Assert.AreEqual(2, codec.StorageWordCount);
            foreach (var r in Values(tag))
            foreach (var i in Values(tag))
            {
                var pair = new TernaryComplexValue(r, i);
                var words = new TritNumber[2];
                codec.Encode(pair, words);
                var rw = TernaryVmFloatCodec.Encode(r, FormatId(tag));
                var iw = TernaryVmFloatCodec.Encode(i, FormatId(tag));
                Assert.AreEqual(r.IsZero ? Zero : rw, words[0]);
                Assert.AreEqual(i.IsZero ? Zero : iw, words[1]);
                var decoded = codec.Decode(words);
                Assert.AreEqual(rw, TernaryVmFloatCodec.Encode(decoded.Real, FormatId(tag)));
                Assert.AreEqual(iw, TernaryVmFloatCodec.Encode(decoded.Imaginary, FormatId(tag)));
                var encoded = codec.EncodeStorageWordsFromScalars(rw, iw);
                Assert.AreEqual((words[0], words[1]), encoded);
                Assert.AreEqual((rw, iw), codec.DecodeScalarWordsFromStorage(words[0], words[1]));
                cases++;
            }
        }
        Assert.AreEqual(162, cases);
    }
    /// <summary>Verifies codec rejects malformed components and wrong width without output writes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CodecRejectsMalformedComponentsAndWrongWidthWithoutOutputWrites()
    {
        foreach (int tag in Tags)
        {
            var codec = ProtectedComplexElementCodec.ForSignedTag(tag);
            var valid = Scalar(tag, 3);
            foreach (var bad in new[] { Bad, FromInt64(1, 26) })
            {
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,
                    Assert.ThrowsExactly<TernaryVmDecodeException>(() => codec.Decode([valid, bad])).Trap);
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,
                    Assert.ThrowsExactly<TernaryVmDecodeException>(() => codec.Decode([bad, valid])).Trap);
            }
            foreach (var pair in new[] { (valid, Zero), (Zero, valid), (valid, Bad), (Bad, valid) })
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,
                    Assert.ThrowsExactly<TernaryVmDecodeException>(() => codec.EncodeStorageWordsFromScalars(pair.Item1, pair.Item2)).Trap);

            var other = Values(tag == 32 ? 33 : 32)[0];
            TritNumber[] output = [valid, valid];
            Assert.ThrowsExactly<ArgumentException>(() => codec.Encode(new(other, other), output));
            CollectionAssert.AreEqual(new[] { valid, valid }, output);
            Assert.ThrowsExactly<ArgumentException>(() => codec.Decode([valid]));
            Assert.ThrowsExactly<ArgumentException>(() => codec.Encode(new(Values(tag)[0], Values(tag)[0]), new TritNumber[1]));
        }
        foreach (long tag in new long[] { 0, 31, 34, 81, 82, long.MinValue })
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ProtectedComplexElementCodec.ForSignedTag(tag));
    }
    /// <summary>Verifies capability and legacy scalar string paths remain separated behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapabilityAndLegacyScalarStringPathsRemainSeparated()
    {
        var legacy = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, legacy.CreateComplexArrayIdentity(1, 1, 32, false, out var absent));
        Assert.AreEqual(Zero, absent);
        var heap = Heap();
        foreach (int tag in Tags)
        {
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.CreatePrimitiveArrayIdentity(1, 1, tag, false, out absent));
            var id = Create(heap, tag, 1, 2);
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.IsPrimitiveArrayIdentity(id, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.LoadPrimitiveArrayIdentity(id, 0, tag, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.StorePrimitiveArrayIdentity(id, 0, tag, Scalar(tag, 1)));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ReservePrimitiveArrayIdentity(id, 3, tag));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ArrayIdentitySize(id, out _, out _));
            Assert.IsFalse(heap.TryRelease(id));
            Assert.IsFalse(heap.TryRelease(Backing(heap, id).Pack()));
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, 30, false, out var scalar));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.LoadComplexArrayIdentity(scalar, 0, tag, out _, out _));
            Assert.IsNull(heap.CreateArrayIdentity(1, 1, false, out var strings));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.LoadComplexArrayIdentity(strings, 0, tag, out _, out _));
            Drop(heap, id, scalar, strings);
        }
    }
    /// <summary>Verifies demand zero layout uses element counts and width aware extent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DemandZeroLayoutUsesElementCountsAndWidthAwareExtent()
    {
        foreach (int tag in Tags)
        foreach (bool fixedCapacity in new[] { false, true })
        {
            var heap = Heap();
            const int capacity = 1500;
            var id = Create(heap, tag, 1100, capacity, fixedCapacity);
            var b = Backing(heap, id);
            Assert.AreEqual(6 + 2 * capacity, heap.LiveWords);
            Assert.IsTrue(heap.TryGetLiveHandle(b.Pack(), out _, out int words));
            Assert.AreEqual(4 + 2 * capacity, words);
            Assert.AreEqual(FromInt64(fixedCapacity ? -tag : tag), heap.Read(b, 3));
            Assert.IsNull(heap.ComplexArrayIdentitySize(id, tag, out int length, out int cap));
            Assert.AreEqual((1100, capacity), (length, cap));
            Assert.AreEqual(2, heap.ResidentPages);
            Cell(heap, id, 1099, tag, Scalar(tag, 0), Scalar(tag, 0));
            Assert.AreEqual(2, heap.ResidentPages);
            Assert.AreEqual(Zero, heap.Read(b, 4 + 2 * 1099));
            Assert.AreEqual(Zero, heap.Read(b, 5 + 2 * 1099));
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1099, tag, Scalar(tag, 4), Scalar(tag, 0)));
            Assert.AreEqual(Scalar(tag, 4), heap.Read(b, 4 + 2 * 1099));
            Assert.AreEqual(Zero, heap.Read(b, 5 + 2 * 1099));
            Cell(heap, id, 1099, tag, Scalar(tag, 4), Scalar(tag, 0));
            Drop(heap, id);
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.LoadComplexArrayIdentity(id, 0, tag, out _, out _));
        }
    }
    /// <summary>Verifies descriptor bounds allocation and format failures preserve state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DescriptorBoundsAllocationAndFormatFailuresPreserveState()
    {
        foreach (int tag in Tags)
        {
            var heap = Heap(words: 32);
            foreach (var (length, capacity, expected) in new (long, long, TernaryVmTrap)[]
            {
                (-1, 0, TernaryVmTrap.InvalidAllocationSize), (2, 1, TernaryVmTrap.InvalidAllocationSize),
                (0, long.MaxValue, TernaryVmTrap.MemoryLimitExceeded), (0, 14, TernaryVmTrap.MemoryLimitExceeded)
            })
            {
                var empty = State(heap);
                Assert.AreEqual(expected, heap.CreateComplexArrayIdentity(length, capacity, tag, false, out var result));
                Assert.AreEqual(Zero, result);
                Assert.AreEqual(empty, State(heap));
            }
            var id = Create(heap, tag, 1, 2);
            var backing = Backing(heap, id);
            var before = State(heap);
            foreach (long badTag in new long[] { 0, 30, 34, 81, 82 })
            {
                heap.Write(backing, 3, FromInt64(badTag));
                Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ComplexArrayIdentitySize(id, tag, out _, out _));
            }
            heap.Write(backing, 3, FromInt64(tag));
            foreach (long badCapacity in new long[] { -1, 1, 3, MaximumForWidth(27) })
            {
                heap.Write(backing, 2, FromInt64(badCapacity));
                Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.ComplexArrayIdentitySize(id, tag, out _, out _));
            }
            heap.Write(backing, 2, FromInt64(2));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.StoreComplexArrayIdentity(id, 0, tag == 32 ? 33 : 32, Zero, Zero));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StoreComplexArrayIdentity(id, 1, tag, Zero, Zero));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.LoadComplexArrayIdentity(id, long.MaxValue, tag, out _, out _));
            Assert.AreEqual(before, State(heap));
            Cell(heap, id, 0, tag, Scalar(tag, 0), Scalar(tag, 0));
            Drop(heap, id);
        }
    }
    /// <summary>Verifies malformed second word never publishes first or detaches behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedSecondWordNeverPublishesFirstOrDetaches()
    {
        foreach (int tag in Tags)
        {
            var heap = Heap();
            var id = Create(heap, tag, 2, 2);
            var r = Scalar(tag, 3); var i = Scalar(tag, 7);
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 0, tag, r, i));
            Assert.IsNull(heap.SnapshotComplexArrayIdentity(id, tag, out var snapshot));
            var b = Backing(heap, id);
            var before = State(heap);
            foreach (var word in new[] { Zero, Bad, FromInt64(1, 26) })
            {
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.StoreComplexArrayIdentity(id, 0, tag, r, word));
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.StoreComplexArrayIdentity(id, 0, tag, word, i));
                Assert.AreEqual(before, State(heap));
                Assert.AreEqual(b, Backing(heap, id));
                Cell(heap, id, 0, tag, r, i);
            }
            heap.Write(b, 5, Bad);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.LoadComplexArrayIdentity(id, 0, tag, out var outR, out var outI));
            Assert.AreEqual((Zero, Zero), (outR, outI));
            // Malformed unedited component in shared backing rejects before COW.
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.StoreComplexArrayIdentity(id, 1, tag, r, i));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(b, Backing(heap, snapshot));
            heap.Write(b, 5, i);
            Drop(heap, id, snapshot);
        }
    }
    /// <summary>Verifies both cold pages are preflighted before explicit pair store including zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BothColdPagesArePreflightedBeforeExplicitPairStoreIncludingZero()
    {
        foreach (int tag in Tags)
        foreach (bool nonzero in new[] { false, true })
        {
            var memory = new ExpandedVmMemory();
            var heap = Heap(memory);
            var id = Create(heap, tag, 1500, 1500);
            const int index = 1091; // Real offset 2186, imaginary 2187.
            int realAddress = 4 + 2 * index;
            Assert.AreEqual(Page - 1, realAddress % Page);
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(realAddress).State);
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(realAddress + 1).State);
            int blocker = Limit(memory, 1);
            var before = State(heap);
            var r = Scalar(tag, nonzero ? 3 : 0);
            var i = Scalar(tag, nonzero ? 8 : 0);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StoreComplexArrayIdentity(id, index, tag, r, i));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(realAddress).State);
            Assert.AreEqual(ExpandedVmPageState.Nonresident, memory.Lookup(realAddress + 1).State);
            Cell(heap, id, index, tag, Scalar(tag, 0), Scalar(tag, 0));
            memory.Unmap(blocker);
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, index, tag, r, i));
            Assert.AreEqual(0, heap.FreeFrames);
            Cell(heap, id, index, tag, r, i);
            Drop(heap, id);
        }
    }
    /// <summary>Verifies same page pair uses only one frame and resident to cold store is atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SamePagePairUsesOnlyOneFrameAndResidentToColdStoreIsAtomic()
    {
        foreach (int tag in Tags)
        {
            var memory = new ExpandedVmMemory();
            var heap = Heap(memory);
            var id = Create(heap, tag, 1500, 1500);
            int blocker = Limit(memory, 1);
            var r = Scalar(tag, 3); var i = Scalar(tag, 6);
            // Both words in page 2, then one in page 2 and one in page 3.
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1090, tag, r, i));
            Assert.AreEqual(0, heap.FreeFrames);
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StoreComplexArrayIdentity(id, 1091, tag, i, r));
            Assert.AreEqual(before, State(heap));
            Cell(heap, id, 1090, tag, r, i);
            Cell(heap, id, 1091, tag, Scalar(tag, 0), Scalar(tag, 0));
            memory.Unmap(blocker);
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1091, tag, i, r));
            Cell(heap, id, 1091, tag, i, r);
            Drop(heap, id);
        }
    }
    /// <summary>Verifies cow same value write detaches aliases and preserves sparse neighbors behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CowSameValueWriteDetachesAliasesAndPreservesSparseNeighbors()
    {
        foreach (int tag in Tags)
        {
            var heap = Heap();
            var id = Create(heap, tag, 1200, 1500);
            var r = Scalar(tag, 3); var i = Scalar(tag, 7); var z = Scalar(tag, 0);
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 0, tag, r, z));
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1091, tag, r, i));
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1199, tag, z, i));
            Assert.IsNull(heap.ArrayIdentityReference(id, 1));
            Assert.IsNull(heap.SnapshotComplexArrayIdentity(id, tag, out var snap));
            var old = Backing(heap, id);
            Assert.AreEqual(FromInt64(2), heap.Read(old, 0));
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1091, tag, r, i));
            var current = Backing(heap, id);
            Assert.AreNotEqual(old, current);
            Assert.AreEqual(old, Backing(heap, snap));
            Assert.AreEqual(FromInt64(1), heap.Read(old, 0));
            Assert.AreEqual(FromInt64(2), heap.Read(H(id), 0));
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1091, tag, z, z));
            Cell(heap, id, 1091, tag, z, z);
            Cell(heap, snap, 1091, tag, r, i);
            foreach (var root in new[] { id, snap })
            {
                Cell(heap, root, 0, tag, r, z);
                Cell(heap, root, 1199, tag, z, i);
            }
            Assert.AreEqual(Zero, heap.Read(current, 4 + 2 * 1200));
            Assert.AreEqual(Zero, heap.Read(current, 5 + 2 * 1200));
            Drop(heap, id, snap, id);
        }
    }
    /// <summary>Verifies identifier and extent cow failures do not consume state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentifierAndExtentCowFailuresDoNotConsumeState()
    {
        foreach (int tag in Tags)
        foreach (var heap in new[] { Heap(identifiers: 3), Heap(words: 16) })
        {
            var id = Create(heap, tag, 1, 3);
            Assert.IsNull(heap.SnapshotComplexArrayIdentity(id, tag, out var snap));
            var b = Backing(heap, id);
            var before = State(heap);
            var r = Scalar(tag, 1); var i = Scalar(tag, 7);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StoreComplexArrayIdentity(id, 0, tag, r, i));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(b, Backing(heap, id));
            Assert.AreEqual(b, Backing(heap, snap));
            Assert.AreEqual(FromInt64(2), heap.Read(b, 0));
            Cell(heap, id, 0, tag, Scalar(tag, 0), Scalar(tag, 0));
            Assert.IsNull(heap.ArrayIdentityReference(snap, -1));
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 0, tag, r, i));
            Assert.AreEqual(b, Backing(heap, id));
            Cell(heap, id, 0, tag, r, i);
            Drop(heap, id);
        }
    }
    /// <summary>Verifies cow frame failure preflights replacement before publishing and can retry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CowFrameFailurePreflightsReplacementBeforePublishingAndCanRetry()
    {
        foreach (int tag in Tags)
        {
            var memory = new ExpandedVmMemory();
            var heap = Heap(memory);
            var id = Create(heap, tag, 1100, 1100);
            var r = Scalar(tag, 3); var i = Scalar(tag, 7); var z = Scalar(tag, 0);
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 0, tag, r, i));
            Assert.IsNull(heap.SnapshotComplexArrayIdentity(id, tag, out var snap));
            var b = Backing(heap, id);
            int blocker = Limit(memory, 0);
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.StoreComplexArrayIdentity(id, 1091, tag, r, i));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(b, Backing(heap, id));
            Assert.AreEqual(b, Backing(heap, snap));
            Assert.AreEqual(FromInt64(2), heap.Read(b, 0));
            Cell(heap, id, 1091, tag, z, z);
            memory.Unmap(blocker);
            Assert.IsNull(heap.StoreComplexArrayIdentity(id, 1091, tag, r, i));
            Assert.AreNotEqual(b, Backing(heap, id));
            Cell(heap, id, 1091, tag, r, i);
            Cell(heap, snap, 1091, tag, z, z);
            Cell(heap, id, 0, tag, r, i);
            Drop(heap, snap, id);
        }
    }
    /// <summary>Verifies allocation and snapshot failure do not consume identifiers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllocationAndSnapshotFailureDoNotConsumeIdentifiers()
    {
        foreach (int tag in Tags)
        {
            var memory = new ExpandedVmMemory();
            var heap = Heap(memory, identifiers: 3);
            int blocker = Limit(memory, 1);
            var state = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.CreateComplexArrayIdentity(0, 400, tag, false, out var result));
            Assert.AreEqual(Zero, result);
            Assert.AreEqual(state, State(heap));
            memory.Unmap(blocker);
            var id = Create(heap, tag, 0, 400);
            var control = Heap(identifiers: 3);
            var controlId = Create(control, tag, 0, 400);
            Assert.AreEqual(controlId, id);
            Assert.AreEqual(Backing(control, controlId), Backing(heap, id));
            Assert.IsNull(heap.SnapshotComplexArrayIdentity(id, tag, out var snap));
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.SnapshotComplexArrayIdentity(id, tag, out result));
            Assert.AreEqual(Zero, result);
            Assert.AreEqual(before, State(heap));
            Drop(heap, id, snap);
            Drop(control, controlId);
        }
    }
}
