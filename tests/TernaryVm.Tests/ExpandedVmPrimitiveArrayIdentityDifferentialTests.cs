using System.Text.Json;
using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm primitive array identity differential behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmPrimitiveArrayIdentityDifferentialTests
{
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Verifies h behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmHandle H(TritNumber word) => ExpandedVmHandle.Unpack(word);
    /// <summary>Verifies backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Backing(ExpandedVmHeap heap, TritNumber identity) => heap.Read(H(identity), 1);
    /// <summary>Verifies count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="reference">The reference the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Count(ExpandedVmHeap heap, TritNumber reference) => ToInt64(heap.Read(H(reference), 0));
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int LiveCount, int LiveWords, int MappedPages, int ResidentPages,
        int FreeFrames, int ReservedTableEntries) State(ExpandedVmHeap heap) =>
        (heap.LiveCount, heap.LiveWords, heap.MappedPages, heap.ResidentPages,
            heap.FreeFrames, heap.ReservedTableEntries);
    /// <summary>Verifies tag behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static int Tag(string type) => type switch
    {
        "trit" => 28,
        "bool" => 29,
        "tf<18,9>" => 30,
        "tf<21,6>" => 31,
        "char" => 81,
        _ => int.Parse(type.AsSpan(3, type.Length - 4),
            System.Globalization.CultureInfo.InvariantCulture)
    };
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Word(JsonElement value, int tag) => tag switch
    {
        29 => FromInt64(value.GetBoolean() ? 1 : 0),
        30 or 31 => TritNumber.Parse(value.GetProperty("field_trits").GetString()!),
        81 => FromInt64(char.ConvertToUtf32(value.GetString()!, 0)),
        _ => FromInt64(value.GetInt64())
    };
    /// <summary>Verifies is demand zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static bool IsDemandZero(JsonElement value, int tag) =>
        tag is 30 or 31
            ? value.GetProperty("kind").GetString() == "finite" &&
              value.GetProperty("significand").GetString() == "0"
            : Word(value, tag).Equals(Zero);
    /// <summary>Verifies scalar zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber ScalarZero(int tag) => tag is 30 or 31
        ? TritNumber.Parse(new string('-', tag == 30 ? 9 : 6) +
            new string('0', tag == 30 ? 18 : 21))
        : Zero;
    /// <summary>Verifies fixture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static JsonDocument Fixture() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "d7e-4e4cd-vm-differential.json")));
    /// <summary>Verifies failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="reason">The reason the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmTrap? Failure(string? reason) => reason switch
    {
        null => null,
        "bounds" or "invalid_range" => TernaryVmTrap.IndexOutOfBounds,
        "invalid_policy" => TernaryVmTrap.InvalidSystemCall,
        "type_mismatch" => TernaryVmTrap.BufferTypeMismatch,
        "invalid_handle" => TernaryVmTrap.MemoryBounds,
        "logical_exhaustion" or "fragmentation" or "physical_frame_exhaustion" or
            "identifier_exhaustion" or "memory_limit_exceeded" or "arithmetic_overflow" =>
            TernaryVmTrap.MemoryLimitExceeded,
        _ => throw new InvalidOperationException($"Unmapped model rejection: {reason}")
    };
    /// <summary>Verifies apply behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="arrays">The arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="external">The external the scenario value supplied by this test or contract helper.</param>
    /// <param name="operation">The operation the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the value produced by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmTrap? Apply(ExpandedVmHeap heap,
        Dictionary<string, TritNumber> arrays,
        Dictionary<string, ExpandedVmHandle> external,
        JsonElement operation, int tag, out TritNumber result)
    {
        result = Zero;
        // Executes a local helper step used by the surrounding test scenario.
                string Text(string name) => operation.GetProperty(name).GetString()!;
        switch (Text("op"))
        {
            case "create":
            {
                var values = operation.GetProperty("values");
                if (heap.CreatePrimitiveArrayIdentity(
                    values.GetArrayLength(),
                    operation.GetProperty("capacity").GetInt32(),
                    tag,
                    operation.GetProperty("fixed").GetBoolean(),
                    out var created) is { } fault)
                    return fault;
                arrays.Add(Text("name"), created);
                int index = 0;
                foreach (var value in values.EnumerateArray())
                {
                    var word = Word(value, tag);
                    if (!IsDemandZero(value, tag) &&
                        heap.StorePrimitiveArrayIdentity(created, index, tag, word) is { } storeFault)
                        return storeFault;
                    index++;
                }
                return null;
            }
            case "alias":
            {
                var source = arrays[Text("source")];
                if (heap.ArrayIdentityReference(source, 1) is { } fault) return fault;
                arrays.Add(Text("destination"), source);
                return null;
            }
            case "snapshot":
            {
                if (heap.SnapshotPrimitiveArrayIdentity(
                    arrays[Text("source")], tag, out var saved) is { } fault)
                    return fault;
                arrays.Add(Text("destination"), saved);
                return null;
            }
            case "write":
                return heap.StorePrimitiveArrayIdentity(
                    arrays[Text("name")],
                    operation.GetProperty("index").GetInt64(),
                    tag,
                    Word(operation.GetProperty("value"), tag));
            case "read":
                return heap.LoadPrimitiveArrayIdentity(
                    arrays[Text("name")],
                    operation.GetProperty("index").GetInt64(),
                    tag,
                    out result);
            case "push_many":
                return heap.PushManyPrimitiveArrayIdentity(
                    arrays[Text("destination")], arrays[Text("source")], tag,
                    operation.GetProperty("policy").GetInt64());
            case "pop_many":
            {
                var fault = heap.PopManyPrimitiveArrayIdentity(
                    arrays[Text("source")],
                    operation.GetProperty("count").GetInt64(),
                    tag,
                    out var suffix);
                if (fault is null) arrays.Add(Text("destination"), suffix);
                return fault;
            }
            case "slice":
            {
                var fault = heap.SlicePrimitiveArrayIdentity(
                    arrays[Text("source")],
                    operation.GetProperty("start").GetInt64(),
                    operation.GetProperty("count").GetInt64(),
                    tag,
                    out var slice);
                if (fault is null) arrays.Add(Text("destination"), slice);
                return fault;
            }
            case "concat":
            {
                var fault = heap.ConcatPrimitiveArrayIdentities(
                    arrays[Text("left")], arrays[Text("right")], tag, out var joined);
                if (fault is null) arrays.Add(Text("destination"), joined);
                return fault;
            }
            case "release":
            {
                string name = Text("name");
                var fault = heap.ArrayIdentityReference(arrays[name], -1);
                if (fault is null) arrays.Remove(name);
                return fault;
            }
            case "external_alloc":
            {
                if (!heap.TryAllocate(operation.GetProperty("words").GetInt32(), out var handle))
                    return TernaryVmTrap.MemoryLimitExceeded;
                external.Add(Text("name"), handle);
                if (operation.TryGetProperty("resident_offsets", out var residentOffsets))
                    foreach (var offset in residentOffsets.EnumerateArray())
                        heap.Write(handle, offset.GetInt32(), FromInt64(1));
                return null;
            }
            case "external_release":
            {
                string name = Text("name");
                heap.Release(external[name]);
                external.Remove(name);
                return null;
            }
            default:
                throw new InvalidOperationException($"Unknown workload operation: {Text("op")}");
        }
    }
    /// <summary>Verifies check groups behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="message">The message the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckGroups(JsonElement expected,
        Dictionary<string, TritNumber> actual, string message)
    {
        var groups = expected.EnumerateArray()
            .Select(group => group.EnumerateArray().Select(name => name.GetString()!).ToArray())
            .ToArray();
        Assert.AreEqual(actual.Count, groups.Sum(group => group.Length), message);
        Assert.AreEqual(actual.Count, groups.SelectMany(group => group).Distinct().Count(), message);
        Assert.AreEqual(groups.Length, actual.Values.Distinct().Count(), message);
        foreach (var group in groups)
            foreach (string name in group)
                Assert.AreEqual(actual[group[0]], actual[name], message);
    }
    /// <summary>Verifies check architecture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="arrays">The arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="message">The message the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckArchitecture(ExpandedVmHeap heap,
        Dictionary<string, TritNumber> arrays,
        JsonElement expected, int tag, string message)
    {
        var expectedArrays = expected.GetProperty("arrays");
        Assert.HasCount(expectedArrays.EnumerateObject().Count(), arrays, message);
        CheckGroups(expected.GetProperty("identity_equivalence_groups"), arrays, message);
        var backings = arrays.ToDictionary(pair => pair.Key, pair => Backing(heap, pair.Value));
        CheckGroups(expected.GetProperty("backing_sharing_groups"), backings, message);

        foreach (var pair in expectedArrays.EnumerateObject())
        {
            var identity = arrays[pair.Name];
            var backing = backings[pair.Name];
            var metadata = pair.Value;
            Assert.IsNull(heap.PrimitiveArrayIdentitySize(
                identity, tag, out int length, out int capacity), message);
            Assert.AreEqual(metadata.GetProperty("length").GetInt32(), length, message);
            Assert.AreEqual(metadata.GetProperty("capacity").GetInt32(), capacity, message);
            Assert.AreEqual(metadata.GetProperty("signed_tag").GetInt64(),
                ToInt64(heap.Read(H(backing), 3)), message);
            Assert.AreEqual(metadata.GetProperty("identity_references").GetInt64(),
                Count(heap, identity), message);
            Assert.AreEqual(metadata.GetProperty("backing_owners").GetInt64(),
                Count(heap, backing), message);

            var cells = new Dictionary<int, TritNumber>();
            foreach (var cell in metadata.GetProperty("nonzero_values").EnumerateArray())
                cells.Add(cell[0].GetInt32(), Word(cell[1], tag));
            for (int index = 0; index < length; index++)
            {
                Assert.IsNull(heap.LoadPrimitiveArrayIdentity(identity, index, tag, out var actual), message);
                Assert.AreEqual(cells.GetValueOrDefault(index, ScalarZero(tag)), actual,
                    $"{message}; {pair.Name}[{index}]");
            }
        }

        Assert.AreEqual(expected.GetProperty("live_allocations").GetInt32(), heap.LiveCount, message);
        Assert.AreEqual(expected.GetProperty("live_words").GetInt32(), heap.LiveWords, message);
        Assert.AreEqual(expected.GetProperty("mapped_pages").GetInt32(), heap.MappedPages, message);
        Assert.AreEqual(expected.GetProperty("resident_frames").GetInt32(), heap.ResidentPages, message);
        Assert.AreEqual(expected.GetProperty("free_frames").GetInt32(), heap.FreeFrames, message);
        Assert.AreEqual(expected.GetProperty("detachment_count").GetInt64(),
            heap.SnapshotWork!.Detachments, message);
        heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies capture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="arrays">The arrays the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (Dictionary<string, TritNumber> Names,
        Dictionary<string, TritNumber> Links,
        Dictionary<string, TritNumber[]> Contents,
        (int, int, int, int, int, int) State) Capture(
            ExpandedVmHeap heap, Dictionary<string, TritNumber> arrays)
    {
        var names = arrays.ToDictionary(pair => pair.Key, pair => pair.Value);
        var links = arrays.ToDictionary(pair => pair.Key, pair => Backing(heap, pair.Value));
        var contents = arrays.ToDictionary(pair => pair.Key, pair =>
        {
            var backing = links[pair.Key];
            int length = (int)ToInt64(heap.Read(H(backing), 1));
            return Enumerable.Range(0, length)
                .Select(index => heap.Read(H(backing), 4 + index)).ToArray();
        });
        return (names, links, contents, State(heap));
    }
    /// <summary>Verifies replay independent model bulk and cow workloads against production heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplayIndependentModelBulkAndCowWorkloadsAgainstProductionHeap()
    {
        using var fixture = Fixture();
        int scenarioCount = 0;
        int operationCount = 0;
        int rejectedCount = 0;
        var observedFailures = new HashSet<string>();

        foreach (var scenario in fixture.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            string name = scenario.GetProperty("name").GetString()!;
            int tag = Tag(scenario.GetProperty("element_type").GetString()!);
            var geometry = scenario.GetProperty("geometry");
            var heap = new ExpandedVmHeap(
                endExclusive: geometry.GetProperty("logical_words").GetInt32(),
                identifierCount: geometry.GetProperty("identifier_count").GetInt32(),
                enableStringOwnership: true)
            {
                SnapshotWork = new(),
            };
            var arrays = new Dictionary<string, TritNumber>();
            var external = new Dictionary<string, ExpandedVmHandle>();

            foreach (var step in scenario.GetProperty("steps").EnumerateArray())
            {
                var operation = step.GetProperty("operation");
                var expectedOutcome = step.GetProperty("expected_outcome");
                string? expectedFailure = expectedOutcome.GetProperty("failure").ValueKind ==
                    JsonValueKind.Null
                    ? null
                    : expectedOutcome.GetProperty("failure").GetString();
                var before = expectedFailure is null ? default : Capture(heap, arrays);
                var fault = Apply(heap, arrays, external, operation, tag, out var result);
                Assert.AreEqual(Failure(expectedFailure), fault,
                    $"{name}: {operation.GetProperty("op").GetString()}");
                if (expectedFailure is not null)
                {
                    rejectedCount++;
                    observedFailures.Add(expectedFailure);
                    Assert.AreEqual(before.State, State(heap), name);
                    Assert.HasCount(before.Names.Count, arrays, name);
                    foreach (var pair in before.Names)
                    {
                        Assert.AreEqual(pair.Value, arrays[pair.Key], name);
                        var backing = Backing(heap, pair.Value);
                        Assert.AreEqual(before.Links[pair.Key], backing, name);
                        for (int index = 0; index < before.Contents[pair.Key].Length; index++)
                            Assert.AreEqual(before.Contents[pair.Key][index],
                                heap.Read(H(backing), 4 + index), $"{name}: {pair.Key}[{index}]");
                    }
                }
                var expectedResult = expectedOutcome.GetProperty("result");
                if (expectedResult.ValueKind != JsonValueKind.Null)
                    Assert.AreEqual(Word(expectedResult, tag), result, name);
                CheckArchitecture(heap, arrays,
                    step.GetProperty("expected_architecture"), tag, name);
                operationCount++;
            }

            Assert.IsEmpty(arrays, name);
            Assert.IsEmpty(external, name);
            var final = scenario.GetProperty("final");
            Assert.AreEqual(0, final.GetProperty("live_allocations").GetInt32(), name);
            Assert.AreEqual(0, final.GetProperty("live_words").GetInt32(), name);
            Assert.AreEqual(final.GetProperty("allocated_words").GetInt64(),
                final.GetProperty("reclaimed_words").GetInt64(), name);
            Assert.AreEqual(0, heap.LiveCount, name);
            Assert.AreEqual(0, heap.LiveWords, name);
            Assert.AreEqual(0, heap.MappedPages, name);
            Assert.AreEqual(0, heap.ResidentPages, name);
            Assert.AreEqual(final.GetProperty("detachment_count").GetInt64(),
                heap.SnapshotWork!.Detachments, name);
            heap.ValidateAllocationInvariants();
            scenarioCount++;
        }

        Assert.AreEqual(fixture.RootElement.GetProperty("scenario_count").GetInt32(), scenarioCount);
        Assert.AreEqual(fixture.RootElement.GetProperty("operation_count").GetInt32(), operationCount);
        Assert.IsGreaterThanOrEqualTo(4, rejectedCount);
        CollectionAssert.AreEquivalent(
            new[] { "fragmentation", "identifier_exhaustion", "physical_frame_exhaustion" },
            observedFailures.ToArray());
    }
    /// <summary>Verifies primitive bulk operations do not adjust string child multiplicity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PrimitiveBulkOperationsDoNotAdjustStringChildMultiplicity()
    {
        var heap = new ExpandedVmHeap(enableStringOwnership: true)
        {
            SnapshotWork = new(),
        };
        Assert.IsNull(heap.CreateString(Utf9TEncoding.Instance.Encode("child"), out var child));
        Assert.IsNull(heap.CreateArrayIdentity(2, 4, false, out var strings));
        Assert.IsNull(heap.StoreArrayIdentity(strings, 0, child));
        Assert.IsNull(heap.StoreArrayIdentity(strings, 1, child));
        Assert.AreEqual(3L, Count(heap, child));

        Assert.IsNull(heap.ArrayIdentityReference(strings, 1));
        var stringAlias = strings;
        Assert.IsNull(heap.SnapshotArrayIdentity(strings, out var stringSnapshot));
        Assert.AreEqual(3L, Count(heap, child));

        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, 12, false, out var destination));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(destination, 0, 12, FromInt64(1)));
        Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 1, 12, false, out var incoming));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(incoming, 0, 12, FromInt64(2)));
        Assert.IsNull(heap.SnapshotPrimitiveArrayIdentity(destination, 12, out var primitiveSnapshot));
        Assert.IsNull(heap.StorePrimitiveArrayIdentity(destination, 0, 12, FromInt64(1)));
        Assert.IsNull(heap.PushManyPrimitiveArrayIdentity(destination, incoming, 12, -1));
        Assert.IsNull(heap.PopManyPrimitiveArrayIdentity(destination, 1, 12, out var suffix));
        Assert.IsNull(heap.SlicePrimitiveArrayIdentity(destination, 0, 1, 12, out var slice));
        Assert.IsNull(heap.ConcatPrimitiveArrayIdentities(destination, incoming, 12, out var joined));
        Assert.AreEqual(3L, Count(heap, child));

        foreach (var primitive in new[]
        {
            destination, primitiveSnapshot, incoming, suffix, slice, joined,
        })
            Assert.IsNull(heap.ArrayIdentityReference(primitive, -1));

        Assert.AreEqual(3L, Count(heap, child));
        Assert.IsNull(heap.ArrayIdentityReference(strings, -1));
        Assert.AreEqual(3L, Count(heap, child));
        Assert.IsNull(heap.ArrayIdentityReference(stringAlias, -1));
        Assert.AreEqual(3L, Count(heap, child));
        Assert.IsNull(heap.ArrayIdentityReference(stringSnapshot, -1));
        Assert.AreEqual(1L, Count(heap, child));
        Assert.IsNull(heap.StringReference(child, -1));
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, heap.ValidateStringReference(child));
        Assert.AreEqual(0, heap.LiveCount);
        Assert.AreEqual(0, heap.LiveWords);
        Assert.AreEqual(0, heap.MappedPages);
        Assert.AreEqual(0, heap.ResidentPages);
        heap.ValidateAllocationInvariants();
    }
}
