using System.Text.Json;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm primitive array identity cow behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmPrimitiveArrayIdentityCowTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber word) => ExpandedVmHandle.Unpack(word);
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Backing(ExpandedVmHeap heap, TritNumber id) => heap.Read(H(id), 1);
    /// <summary>Verifies count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Count(ExpandedVmHeap heap, TritNumber id) => ToInt64(heap.Read(H(id), 0));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int, int, int, int, int, int) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages, heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    
    private static void Reclaimed(ExpandedVmHeap heap)
    {
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies tag behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static int Tag(string type) => type switch
    {
        "trit" => 28,
        "bool" => 29,
        "char" => 81,
        _ => int.Parse(type.AsSpan(3, type.Length - 4), System.Globalization.CultureInfo.InvariantCulture)
    };
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // JSON value kinds are preserved by the adapter. The VM receives a raw
    // word and a type tag, not a source-language or JSON type discriminator.
    private static TritNumber Word(JsonElement value, int tag) => tag switch
    {
        29 => FromInt64(value.GetBoolean() ? 1 : 0),
        81 => FromInt64(char.ConvertToUtf32(value.GetString()!, 0)),
        _ => FromInt64(value.GetInt64())
    };
    /// <summary>Verifies fixture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="file">The file the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static JsonDocument Fixture(string file) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));
    /// <summary>Verifies apply behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="names">The names the scenario value supplied by this test or contract helper.</param>
    /// <param name="external">The external the scenario value supplied by this test or contract helper.</param>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the value produced by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmTrap? Apply(ExpandedVmHeap heap, Dictionary<string, TritNumber> names,
        Dictionary<string, ExpandedVmHandle> external, JsonElement op, int tag, out TritNumber result)
    {
        result = Zero;
        // Executes a local helper step used by the surrounding test scenario.
                string Name(string property = "name") => op.GetProperty(property).GetString()!;
        // Executes a local helper step used by the surrounding test scenario.
                int Index() => op.GetProperty("index").GetInt32();
        switch (Name("op"))
        {
            case "create":
                var values = op.GetProperty("values");
                Assert.IsNull(heap.CreatePrimitiveArrayIdentity(values.GetArrayLength(),
                    op.GetProperty("capacity").GetInt32(), tag, op.GetProperty("fixed").GetBoolean(), out var created));
                names.Add(Name(), created);
                int i = 0;
                foreach (var value in values.EnumerateArray())
                {
                    var word = Word(value, tag);
                    // Creation in the oracle writes only nonzero live slots.
                    if (!word.Equals(Zero))
                        Assert.IsNull(heap.StorePrimitiveArrayIdentity(created, i, tag, word));
                    i++;
                }
                return null;
            case "alias":
                var alias = names[Name("source")];
                var retain = heap.ArrayIdentityReference(alias, 1);
                if (retain is null) names.Add(Name("destination"), alias);
                return retain;
            case "snapshot":
                var snapshot = heap.SnapshotPrimitiveArrayIdentity(names[Name("source")], tag, out var saved);
                if (snapshot is null) names.Add(Name("destination"), saved);
                return snapshot;
            case "read":
                return heap.LoadPrimitiveArrayIdentity(names[Name()], Index(), tag, out result);
            case "write":
                return heap.StorePrimitiveArrayIdentity(names[Name()], Index(), tag, Word(op.GetProperty("value"), tag));
            case "release":
                var release = heap.ArrayIdentityReference(names[Name()], -1);
                if (release is null) names.Remove(Name());
                return release;
            case "reserve_external":
                Assert.IsTrue(heap.TryAllocate(op.GetProperty("words").GetInt32(), out var raw));
                external.Add(Name(), raw);
                return null;
            case "release_external":
                heap.Release(external[Name()]);
                external.Remove(Name());
                return null;
            default:
                throw new InvalidOperationException("Unknown verification workload operation: " + Name("op"));
        }
    }
    /// <summary>Verifies replay copilot semantic baseline all thirty types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplayCopilotSemanticBaselineAllThirtyTypes()
    {
        using var fixture = Fixture("d7e-4e2b-semantic.json");
        int steps = 0, cases = 0;
        foreach (var scenario in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            int tag = Tag(scenario.GetProperty("type").GetString()!);
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var names = new Dictionary<string, TritNumber>();
            var external = new Dictionary<string, ExpandedVmHandle>();
            foreach (var op in scenario.GetProperty("operations").EnumerateArray())
            {
                Assert.IsNull(Apply(heap, names, external, op, tag, out var result), scenario.GetProperty("name").GetString());
                var expected = op.GetProperty("expected");
                var expectedResult = expected.GetProperty("result");
                if (expectedResult.ValueKind != JsonValueKind.Null) Assert.AreEqual(Word(expectedResult, tag), result);
                var visible = expected.GetProperty("visible");
                Assert.HasCount(visible.EnumerateObject().Count(), names);
                foreach (var pair in visible.EnumerateObject())
                {
                    var id = names[pair.Name];
                    Assert.IsNull(heap.PrimitiveArrayIdentitySize(id, tag, out int size, out _));
                    Assert.AreEqual(pair.Value.GetArrayLength(), size);
                    int i = 0;
                    foreach (var expectedWord in pair.Value.EnumerateArray())
                    {
                        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(id, i++, tag, out var actual));
                        Assert.AreEqual(Word(expectedWord, tag), actual, pair.Name);
                    }
                }
                heap.ValidateAllocationInvariants();
                steps++;
            }
            Reclaimed(heap);
            cases++;
        }
        Assert.AreEqual(30, cases);
        Assert.AreEqual(510, steps);
    }
    /// <summary>Verifies check groups behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckGroups(JsonElement expected, Dictionary<string, TritNumber> actual)
    {
        var groups = expected.EnumerateArray().Select(g => g.EnumerateArray().Select(n => n.GetString()!).ToArray()).ToArray();
        Assert.AreEqual(actual.Count, groups.Sum(g => g.Length));
        Assert.AreEqual(actual.Count, groups.SelectMany(g => g).Distinct().Count());
        Assert.AreEqual(groups.Length, actual.Values.Distinct().Count());
        foreach (var group in groups)
            foreach (string name in group)
                Assert.AreEqual(actual[group[0]], actual[name]);
    }
    /// <summary>Verifies replay copilot architectural topology and resource outcomes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplayCopilotArchitecturalTopologyAndResourceOutcomes()
    {
        using var fixture = Fixture("d7e-4e2b-architecture.json");
        int cases = 0, steps = 0;
        foreach (var scenario in fixture.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            string name = scenario.GetProperty("name").GetString()!;
            // The oracle's numeric JSON 1 is not Boolean, but VM word 1
            // is a valid bool. Test invalid raw bool words separately.
            // Frame pressure at eight-word pages is likewise tested below
            // with a real 729-word-page heap, not asserted as exact replay.
            if (name is "invalid-value-bool" or "physical-frame-exhaustion-retry") continue;
            int tag = Tag(scenario.GetProperty("element_type").GetString()!);
            var geometry = scenario.GetProperty("geometry");
            var heap = new ExpandedVmHeap(endExclusive: geometry.GetProperty("logical_words").GetInt32(),
                identifierCount: geometry.GetProperty("identifier_count").GetInt32(), enableStringOwnership: true);
            heap.SnapshotWork = new();
            var names = new Dictionary<string, TritNumber>();
            var external = new Dictionary<string, ExpandedVmHandle>();
            foreach (var op in scenario.GetProperty("operations").EnumerateArray())
            {
                var expected = op.GetProperty("expected_architecture");
                var expectedFault = expected.GetProperty("failure_class").GetString() switch
                {
                    null => (TernaryVmTrap?)null,
                    "out_of_bounds" => TernaryVmTrap.IndexOutOfBounds,
                    "invalid_value" => tag <= 27 ? TernaryVmTrap.ArithmeticOverflow : TernaryVmTrap.InvalidEncoding,
                    "logical_exhaustion" or "identifier_exhaustion" or "fragmentation" => TernaryVmTrap.MemoryLimitExceeded,
                    _ => throw new InvalidOperationException("Unmapped oracle failure")
                };
                var before = State(heap);
                var oldLinks = names.ToDictionary(p => p.Key, p => Backing(heap, p.Value));
                var oldPayload = new Dictionary<string, TritNumber[]>();
                if (expectedFault is not null)
                    foreach (var pair in names)
                    {
                        Assert.IsNull(heap.PrimitiveArrayIdentitySize(pair.Value, tag, out int length, out _));
                        oldPayload.Add(pair.Key, Enumerable.Range(0, length)
                            .Select(i => heap.Read(H(oldLinks[pair.Key]), 4 + i)).ToArray());
                    }
                Assert.AreEqual(expectedFault, Apply(heap, names, external, op, tag, out _),
                    name + ": " + op.GetProperty("label").GetString());
                if (expectedFault is not null)
                {
                    Assert.AreEqual(before, State(heap));
                    foreach (var pair in oldLinks)
                    {
                        Assert.AreEqual(pair.Value, Backing(heap, names[pair.Key]));
                        for (int i = 0; i < oldPayload[pair.Key].Length; i++)
                            Assert.AreEqual(oldPayload[pair.Key][i], heap.Read(H(pair.Value), 4 + i));
                    }
                }
                var state = expected.GetProperty("architecture");
                var backings = names.ToDictionary(p => p.Key, p => Backing(heap, p.Value));
                CheckGroups(state.GetProperty("identity_equivalence_groups"), names);
                CheckGroups(state.GetProperty("backing_sharing_groups"), backings);
                foreach (var pair in state.GetProperty("identity_reference_counts").EnumerateObject())
                    Assert.AreEqual(pair.Value.GetInt64(), Count(heap, names[pair.Name]));
                foreach (var pair in state.GetProperty("backing_owner_counts").EnumerateObject())
                    Assert.AreEqual(pair.Value.GetInt64(), Count(heap, backings[pair.Name]));
                foreach (var pair in state.GetProperty("array_metadata").EnumerateObject())
                {
                    var metadata = pair.Value;
                    Assert.IsNull(heap.PrimitiveArrayIdentitySize(names[pair.Name], tag, out int length, out int capacity));
                    Assert.AreEqual(metadata.GetProperty("length").GetInt32(), length);
                    Assert.AreEqual(metadata.GetProperty("capacity").GetInt32(), capacity);
                    Assert.AreEqual(metadata.GetProperty("signed_tag").GetInt64(), ToInt64(heap.Read(H(backings[pair.Name]), 3)));
                }
                Assert.AreEqual(state.GetProperty("live_allocations").GetInt32(), heap.LiveCount);
                Assert.AreEqual(state.GetProperty("live_words").GetInt32(), heap.LiveWords);
                Assert.AreEqual(state.GetProperty("detachment_count").GetInt64(), heap.SnapshotWork!.Detachments);
                if (geometry.GetProperty("page_words").GetInt32() == Page)
                    Assert.AreEqual(state.GetProperty("resident_frame_count").GetInt32(), heap.ResidentPages);
                heap.ValidateAllocationInvariants();
                steps++;
            }
            Reclaimed(heap);
            cases++;
        }
        Assert.AreEqual(44, cases);
        Assert.AreEqual(356, steps);
    }
    /// <summary>Verifies typed access checks raw domains before detaching behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedAccessChecksRawDomainsBeforeDetaching()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        foreach (var (tag, invalid, trap) in new (int, long, TernaryVmTrap)[]
        {
            (1, 2, TernaryVmTrap.ArithmeticOverflow),
            (28, 2, TernaryVmTrap.InvalidEncoding),
            (29, -1, TernaryVmTrap.InvalidEncoding),
            (29, 2, TernaryVmTrap.InvalidEncoding),
            (81, -1, TernaryVmTrap.InvalidEncoding),
            (81, 0xD800, TernaryVmTrap.InvalidEncoding),
            (81, 0xDFFF, TernaryVmTrap.InvalidEncoding),
            (81, 0x110000, TernaryVmTrap.InvalidEncoding)
        })
        {
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(2, 4, tag, true, out var a));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var b));
            var old = Backing(heap, a);
            var before = State(heap);
            Assert.AreEqual(trap, heap.StorePrimitiveArrayIdentity(a, 0, tag, FromInt64(invalid)));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StorePrimitiveArrayIdentity(a, 2, tag, Zero));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, heap.StorePrimitiveArrayIdentity(a, 0, tag, FromInt64(1, 1)));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.SnapshotPrimitiveArrayIdentity(a, 30, out var failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.LoadPrimitiveArrayIdentity(old, 0, tag, out _));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(old, Backing(heap, a));
            Assert.AreEqual(2L, Count(heap, old));
            // Inject a malformed live cell through privileged test inspection:
            // neither typed reads nor shared copy may propagate that encoding.
            heap.Write(H(old), 5, FromInt64(invalid));
            Assert.AreEqual(trap, heap.LoadPrimitiveArrayIdentity(b, 1, tag, out failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(trap, heap.StorePrimitiveArrayIdentity(a, 0, tag, Zero));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(old, Backing(heap, a));
            heap.Write(H(old), 5, Zero);
            Assert.IsNull(heap.ArrayIdentityReference(b, -1));
            Assert.IsNull(heap.ArrayIdentityReference(a, -1));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StorePrimitiveArrayIdentity(a, 0, tag, Zero));
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies sparse shared write frame failure and retry at native page width behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SparseSharedWriteFrameFailureAndRetryAtNativePageWidth()
    {
        var memory = new ExpandedVmMemory();
        var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 7 * Page,
            ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
        // Leave only two frames: original header and identity occupy them.
        for (int i = 1; i <= ExpandedVmMemoryProfile.FrameCount - 2; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(Page, Page, 27, false, out var a));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, 27, FromInt64(7)));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, 27, out var b));
        Assert.AreEqual(0, heap.FreeFrames);
        var old = Backing(heap, a);
        var before = State(heap);
        // Replacement begins in the resident identity page, but its last
        // live slot would require a new cold page. No partial allocation.
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
            heap.StorePrimitiveArrayIdentity(a, Page - 1, 27, FromInt64(9)));
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(old, Backing(heap, a));
        Assert.AreEqual(2L, Count(heap, old));
        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, Page - 1, 27, out var untouched));
        Assert.AreEqual(Zero, untouched);
        heap.ValidateAllocationInvariants();
        memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, Page - 1, 27, FromInt64(9)));
        Assert.AreNotEqual(old, Backing(heap, a));
        Assert.AreEqual(old, Backing(heap, b));
        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, 0, 27, out var copied));
        Assert.AreEqual(FromInt64(7), copied);
        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, Page - 1, 27, out var changed));
        Assert.AreEqual(FromInt64(9), changed);
        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(b, Page - 1, 27, out untouched));
        Assert.AreEqual(Zero, untouched);
        Assert.IsNull(heap.ArrayIdentityReference(a, -1));
        Assert.IsNull(heap.ArrayIdentityReference(b, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies shared zero write does not copy spare cells or materialize cold payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedZeroWriteDoesNotCopySpareCellsOrMaterializeColdPayload()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(2 * Page, 3 * Page, 81, true, out var a));
        var old = Backing(heap, a);
        // A dirty spare slot is outside logical length and must not be copied.
        heap.Write(H(old), 4 + 2 * Page, FromInt64(42));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, 81, out var b));
        int before = heap.ResidentPages;
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, Page, 81, Zero));
        var updated = Backing(heap, a);
        Assert.AreNotEqual(old, updated);
        Assert.AreEqual(old, Backing(heap, b));
        Assert.AreEqual(-81L, ToInt64(heap.Read(H(updated), 3)));
        Assert.AreEqual(Zero, heap.Read(H(updated), 4 + 2 * Page));
        Assert.AreEqual(FromInt64(42), heap.Read(H(old), 4 + 2 * Page));
        // The new header shares an already-resident page with the identities.
        Assert.AreEqual(before, heap.ResidentPages);
        Assert.IsNull(heap.ArrayIdentityReference(a, -1));
        Assert.IsNull(heap.ArrayIdentityReference(b, -1));
        Reclaimed(heap);
    }
    /// <summary>Verifies snapshot overflow and failed identifier reservation are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SnapshotOverflowAndFailedIdentifierReservationAreAtomic()
    {
        var heap = new ExpandedVmHeap(identifierCount: 3, enableStringOwnership: true);
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(0, 0, 28, true, out var a));
        var backing = Backing(heap, a);
        var before = State(heap);
        heap.Write(H(backing), 0, FromInt64(ExpandedVmOwnershipWord.MaximumCount));
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, heap.SnapshotPrimitiveArrayIdentity(a, 28, out var failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(ExpandedVmOwnershipWord.MaximumCount, Count(heap, backing));
        heap.Write(H(backing), 0, FromInt64(1));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, 28, out var b));
        before = State(heap);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, heap.SnapshotPrimitiveArrayIdentity(a, 28, out failed));
        Assert.AreEqual(Zero, failed);
        Assert.AreEqual(before, State(heap));
        Assert.AreEqual(2L, Count(heap, backing));
        Assert.IsNull(heap.ArrayIdentityReference(b, -1));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, 28, out var retry));
        Assert.AreNotEqual(b, retry);
        Assert.IsNull(heap.ArrayIdentityReference(a, -1));
        Assert.IsNull(heap.ArrayIdentityReference(retry, -1));
        Reclaimed(heap);
    }
}
