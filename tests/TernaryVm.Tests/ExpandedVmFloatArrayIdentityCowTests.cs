using System.Text.Json;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm float array identity cow behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmFloatArrayIdentityCowTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly int[] Tags = [30, 31];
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
        "tf<18,9>" => 30,
        "tf<21,6>" => 31,
        _ => 0 // Unregistered formats are explicitly outside this checkpoint.
    };
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Use the oracle's exact field strings, not the production float encoder,
    // to construct and compare the canonical scalar words.
    private static TritNumber Word(JsonElement value) =>
        TritNumber.Parse(value.GetProperty("field_trits").GetString()!);
    /// <summary>Verifies is zero value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static bool IsZeroValue(JsonElement value) =>
        value.GetProperty("kind").GetString() == "finite" &&
        value.GetProperty("significand").GetString() == "0";
    /// <summary>Verifies fixture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static JsonDocument Fixture(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name)));
    /// <summary>Verifies case tag behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="scenario">The scenario the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static int CaseTag(JsonElement scenario) =>
        Tag(scenario.GetProperty("steps")[0].GetProperty("operation")
            .GetProperty("format").GetProperty("type").GetString()!);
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
                long Index() => op.GetProperty("index").GetInt64();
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
                    Assert.AreEqual(tag, Tag(value.GetProperty("format").GetString()!));
                    // Oracle creation starts demand-zero and initializes only
                    // nonzero cells; this is not an atomic initialized-create API.
                    if (!IsZeroValue(value))
                        Assert.IsNull(heap.StorePrimitiveArrayIdentity(created, i, tag, Word(value)));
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
                var input = op.GetProperty("value");
                // The oracle carries a format alongside the word. Pass that
                // format as the expected tag, so wrong-format writes reach the
                // heap's real tag check, not an adapter-side simulated trap.
                return heap.StorePrimitiveArrayIdentity(names[Name()], Index(),
                    Tag(input.GetProperty("format").GetString()!), Word(input));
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
                throw new InvalidOperationException("Unknown float workload operation: " + Name("op"));
        }
    }
    /// <summary>Verifies replay registered float semantic workloads behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplayRegisteredFloatSemanticWorkloads()
    {
        using var fixture = Fixture("d7e-4e3-semantic.json");
        int cases = 0, steps = 0;
        foreach (var scenario in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            int tag = CaseTag(scenario);
            if (tag == 0) continue;
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var names = new Dictionary<string, TritNumber>();
            var external = new Dictionary<string, ExpandedVmHandle>();
            foreach (var step in scenario.GetProperty("steps").EnumerateArray())
            {
                Assert.IsNull(Apply(heap, names, external, step.GetProperty("operation"), tag, out var result),
                    scenario.GetProperty("case").GetString());
                var expected = step.GetProperty("expected_observable");
                var expectedResult = expected.GetProperty("result");
                if (expectedResult.ValueKind != JsonValueKind.Null) Assert.AreEqual(Word(expectedResult), result);
                var visible = expected.GetProperty("visible_arrays");
                Assert.HasCount(visible.EnumerateObject().Count(), names);
                foreach (var pair in visible.EnumerateObject())
                {
                    var id = names[pair.Name];
                    Assert.IsNull(heap.PrimitiveArrayIdentitySize(id, tag, out int length, out _));
                    Assert.AreEqual(pair.Value.GetArrayLength(), length);
                    int i = 0;
                    foreach (var value in pair.Value.EnumerateArray())
                    {
                        Assert.IsNull(heap.LoadPrimitiveArrayIdentity(id, i++, tag, out var actual));
                        Assert.AreEqual(Word(value), actual, pair.Name);
                    }
                }
                heap.ValidateAllocationInvariants();
                steps++;
            }
            Reclaimed(heap);
            cases++;
        }
        Assert.AreEqual(6, cases);
        Assert.AreEqual(50, steps);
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
    /// <summary>Verifies replay registered float architecture and exact storage fields behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplayRegisteredFloatArchitectureAndExactStorageFields()
    {
        using var fixture = Fixture("d7e-4e3-architecture.json");
        int cases = 0, steps = 0;
        foreach (var scenario in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name = scenario.GetProperty("case").GetString()!;
            int tag = CaseTag(scenario);
            // Physical exhaustion is replayed below using native 729-word pages
            // instead of pretending the eight-word model has the same geometry.
            if (tag == 0 || name == "transaction-physical-frame-exhaustion-retry") continue;
            var geometry = scenario.GetProperty("geometry");
            var heap = new ExpandedVmHeap(endExclusive: geometry.GetProperty("logical_words").GetInt32(),
                identifierCount: geometry.GetProperty("identifier_count").GetInt32(), enableStringOwnership: true);
            heap.SnapshotWork = new();
            var names = new Dictionary<string, TritNumber>();
            var external = new Dictionary<string, ExpandedVmHandle>();
            foreach (var step in scenario.GetProperty("steps").EnumerateArray())
            {
                var op = step.GetProperty("operation");
                var expected = step.GetProperty("expected_outcome");
                var expectedFault = expected.GetProperty("success").GetBoolean() ? (TernaryVmTrap?)null :
                    expected.GetProperty("failure").GetString() switch
                    {
                        "index_out_of_bounds" => TernaryVmTrap.IndexOutOfBounds,
                        "invalid_value" => TernaryVmTrap.BufferTypeMismatch,
                        "logical_exhaustion" or "identifier_exhaustion" => TernaryVmTrap.MemoryLimitExceeded,
                        _ => throw new InvalidOperationException("Unmapped float oracle failure")
                    };
                var before = State(heap);
                var oldLinks = names.ToDictionary(p => p.Key, p => Backing(heap, p.Value));
                Assert.AreEqual(expectedFault, Apply(heap, names, external, op, tag, out var result),
                    name + ": " + op.GetProperty("op").GetString());
                if (expectedFault is not null)
                {
                    Assert.AreEqual(before, State(heap));
                    Assert.AreEqual(Zero, result);
                    foreach (var pair in oldLinks)
                        Assert.AreEqual(pair.Value, Backing(heap, names[pair.Key]));
                }

                var state = step.GetProperty("expected_architecture");
                var backings = names.ToDictionary(p => p.Key, p => Backing(heap, p.Value));
                CheckGroups(state.GetProperty("identity_equivalence_groups"), names);
                CheckGroups(state.GetProperty("backing_sharing_groups"), backings);
                foreach (var pair in state.GetProperty("identity_reference_counts").EnumerateObject())
                    Assert.AreEqual(pair.Value.GetInt64(), Count(heap, names[pair.Name]));
                foreach (var pair in state.GetProperty("backing_reference_counts").EnumerateObject())
                    Assert.AreEqual(pair.Value.GetInt64(), Count(heap, backings[pair.Name]));
                foreach (var pair in state.GetProperty("array_metadata").EnumerateObject())
                {
                    var metadata = pair.Value;
                    Assert.IsNull(heap.PrimitiveArrayIdentitySize(names[pair.Name], tag, out int length, out int capacity));
                    Assert.AreEqual(metadata.GetProperty("length").GetInt32(), length);
                    Assert.AreEqual(metadata.GetProperty("capacity").GetInt32(), capacity);
                    Assert.AreEqual(metadata.GetProperty("signed_tag_if_registered").GetInt64(),
                        ToInt64(heap.Read(H(backings[pair.Name]), 3)));
                }
                // A null encoding in the oracle is the protected zero sentinel,
                // not the canonical nonzero scalar encoding of float zero.
                foreach (var pair in state.GetProperty("backing_payload_encodings").EnumerateObject())
                {
                    int i = 0;
                    foreach (var value in pair.Value.EnumerateArray())
                        Assert.AreEqual(value.ValueKind == JsonValueKind.Null ? Zero : Word(value),
                            heap.Read(H(backings[pair.Name]), 4 + i++), pair.Name);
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
        Assert.AreEqual(8, cases);
        Assert.AreEqual(72, steps);
    }
    /// <summary>Verifies minimum word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="significand">The significand the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Exact finite zero and tiny subnormal words constructed directly from
    // the registered field widths (no rounding or protected codec involved).
    private static TritNumber MinimumWord(int tag, int significand)
    {
        int exponentWidth = tag == 30 ? 9 : 6;
        int precision = 27 - exponentWidth;
        return TritNumber.Parse(new string('-', exponentWidth) + FromInt64(significand, precision));
    }
    /// <summary>Verifies malformed stored and scalar words cannot publish replacement behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedStoredAndScalarWordsCannotPublishReplacement()
    {
        foreach (int tag in Tags)
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var scalarZero = MinimumWord(tag, 0);
            var one = MinimumWord(tag, 1);
            var invalid = FromInt64(1); // unnormalized tiny significand at exponent zero
            Assert.AreNotEqual(Zero, scalarZero);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(2, 4, tag, true, out var a));
            Assert.IsNull(heap.CreateArrayIdentity(1, 1, false, out var text));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var b));
            var old = Backing(heap, a);
            var before = State(heap);
            int other = tag == 30 ? 31 : 30;

            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.StorePrimitiveArrayIdentity(a, 0, other, one));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.LoadPrimitiveArrayIdentity(text, 0, tag, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.LoadArrayIdentity(a, 0, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PrimitiveArrayIdentitySize(a, 32, out _, out _));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, heap.StorePrimitiveArrayIdentity(a, long.MaxValue, tag, Zero));
            foreach (var bad in new[] { Zero, invalid, FromInt64(0, 26) })
                Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.StorePrimitiveArrayIdentity(a, 0, tag, bad));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(old, Backing(heap, a));
            Assert.AreEqual(2L, Count(heap, old));

            // A privileged malformed live slot cannot be copied or loaded.
            heap.Write(H(old), 5, invalid);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.LoadPrimitiveArrayIdentity(a, 1, tag, out var failed));
            Assert.AreEqual(Zero, failed);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, heap.StorePrimitiveArrayIdentity(a, 0, tag, one));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(old, Backing(heap, a));
            Assert.AreEqual(invalid, heap.Read(H(old), 5));
            Assert.AreEqual(2L, Count(heap, old));

            // Forged canonical scalar zero is readable as zero. A COW copy
            // preserves the exact valid nonzero storage word in another slot.
            heap.Write(H(old), 5, scalarZero);
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(b, 1, tag, out var loaded));
            Assert.AreEqual(scalarZero, loaded);
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, tag, one));
            var next = Backing(heap, a);
            Assert.AreNotEqual(old, next);
            Assert.AreEqual(scalarZero, heap.Read(H(next), 5));
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 1, tag, scalarZero));
            Assert.AreEqual(Zero, heap.Read(H(next), 5));
            Assert.AreEqual(scalarZero, heap.Read(H(old), 5));
            Assert.IsNull(heap.ArrayIdentityReference(a, -1));
            Assert.IsNull(heap.ArrayIdentityReference(b, -1));
            Assert.IsNull(heap.ArrayIdentityReference(text, -1));
            Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.StorePrimitiveArrayIdentity(a, 0, tag, one));
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies shared scalar zero write detaches without materializing cold payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedScalarZeroWriteDetachesWithoutMaterializingColdPayload()
    {
        foreach (int tag in Tags)
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            var scalarZero = MinimumWord(tag, 0);
            var one = MinimumWord(tag, 1);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(2 * Page, 3 * Page, tag, true, out var a));
            var old = Backing(heap, a);
            // Privileged dirty spare storage must not become live or be copied.
            heap.Write(H(old), 4 + 2 * Page, one);
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var b));
            int before = heap.ResidentPages;
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, Page, tag, scalarZero));
            var updated = Backing(heap, a);
            Assert.AreNotEqual(old, updated);
            Assert.AreEqual(old, Backing(heap, b));
            Assert.AreEqual(-(long)tag, ToInt64(heap.Read(H(updated), 3)));
            Assert.AreEqual(Zero, heap.Read(H(updated), 4 + Page));
            Assert.AreEqual(Zero, heap.Read(H(updated), 4 + 2 * Page));
            Assert.AreEqual(one, heap.Read(H(old), 4 + 2 * Page));
            Assert.AreEqual(before, heap.ResidentPages);
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, Page, tag, out var result));
            Assert.AreEqual(scalarZero, result);
            Assert.IsNull(heap.ArrayIdentityReference(a, -1));
            Assert.IsNull(heap.ArrayIdentityReference(b, -1));
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies fill frames except behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="memory">The memory the scenario value supplied by this test or contract helper.</param>
    /// <param name="free">The free the scenario value supplied by this test or contract helper.</param>
    
    private static void FillFramesExcept(ExpandedVmMemory memory, int free)
    {
        for (int i = 1; i <= ExpandedVmMemoryProfile.FrameCount - free; i++)
        {
            int address = ExpandedVmMemoryProfile.LogicalWords - i * Page;
            memory.Map(address);
            memory.Write(address, Zero);
        }
    }
    /// <summary>Verifies native page frame exhaustion rolls back and retries for both formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NativePageFrameExhaustionRollsBackAndRetriesForBothFormats()
    {
        foreach (int tag in Tags)
        {
            var memory = new ExpandedVmMemory();
            var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 7 * Page,
                ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
            FillFramesExcept(memory, 2);
            var one = MinimumWord(tag, 1);
            var negative = MinimumWord(tag, -1);
            var scalarZero = MinimumWord(tag, 0);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(Page, Page, tag, false, out var a));
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, 0, tag, one));
            Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(a, tag, out var b));
            Assert.AreEqual(0, heap.FreeFrames);
            var old = Backing(heap, a);
            var before = State(heap);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
                heap.StorePrimitiveArrayIdentity(a, Page - 1, tag, negative));
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(old, Backing(heap, a));
            Assert.AreEqual(old, Backing(heap, b));
            Assert.AreEqual(2L, Count(heap, old));
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, Page - 1, tag, out var result));
            Assert.AreEqual(scalarZero, result);
            heap.ValidateAllocationInvariants();
            memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, Page - 1, tag, negative));
            Assert.AreNotEqual(old, Backing(heap, a));
            Assert.AreEqual(old, Backing(heap, b));
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, 0, tag, out result));
            Assert.AreEqual(one, result);
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, Page - 1, tag, out result));
            Assert.AreEqual(negative, result);
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(b, Page - 1, tag, out result));
            Assert.AreEqual(scalarZero, result);
            Assert.IsNull(heap.ArrayIdentityReference(a, -1));
            Assert.IsNull(heap.ArrayIdentityReference(b, -1));
            Reclaimed(heap);
        }
    }
    /// <summary>Verifies demand zero read does not attach frame and explicit zero store honors frame limit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DemandZeroReadDoesNotAttachFrameAndExplicitZeroStoreHonorsFrameLimit()
    {
        foreach (int tag in Tags)
        {
            var memory = new ExpandedVmMemory();
            var heap = new ExpandedVmHeap(memory, new ExpandedVmLayout(0, 7 * Page,
                ExpandedVmMemoryProfile.LogicalWords), enableStringOwnership: true);
            FillFramesExcept(memory, 2);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(2 * Page, 2 * Page, tag, true, out var a));
            Assert.AreEqual(0, heap.FreeFrames);
            var before = State(heap);
            var scalarZero = MinimumWord(tag, 0);
            // The header and identity occupy pages 0 and 2; the indexed
            // live cell in page 1 is demand-zero and not resident.
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, Page, tag, out var result));
            Assert.AreEqual(scalarZero, result);
            Assert.AreEqual(before, State(heap));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
                heap.StorePrimitiveArrayIdentity(a, Page, tag, scalarZero));
            Assert.AreEqual(before, State(heap));
            memory.Unmap(ExpandedVmMemoryProfile.LogicalWords - Page);
            Assert.IsNull(heap.StorePrimitiveArrayIdentity(a, Page, tag, scalarZero));
            Assert.AreEqual(Zero, heap.Read(H(Backing(heap, a)), 4 + Page));
            Assert.IsNull(heap.LoadPrimitiveArrayIdentity(a, Page, tag, out result));
            Assert.AreEqual(scalarZero, result);
            Assert.IsNull(heap.ArrayIdentityReference(a, -1));
            Reclaimed(heap);
        }
    }
}
