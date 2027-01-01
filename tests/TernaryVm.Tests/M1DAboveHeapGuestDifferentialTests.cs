using System.Text.Json;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains m1 d above heap guest differential behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1DAboveHeapGuestDifferentialTests
{
    /// <summary>Contains sys call behavior and validates the documented test or verification contract.</summary>
    /// <param name="Pc">The pc the scenario value supplied by this test or contract helper.</param>
    /// <param name="Selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <param name="OutputRegisters">The output registers the scenario value supplied by this test or contract helper.</param>
    /// <param name="ExpectedOutputs">The expected outputs the scenario value supplied by this test or contract helper.</param>
    /// <param name="Succeeds">The succeeds the scenario value supplied by this test or contract helper.</param>
        private sealed record SysCall(int Pc, int Selector, int[] OutputRegisters,
        Dictionary<int, TritNumber> ExpectedOutputs, bool Succeeds = true);
    /// <summary>Contains capture behavior and validates the documented test or verification contract.</summary>
    /// <param name="Pc">The pc the scenario value supplied by this test or contract helper.</param>
    /// <param name="Slot">The slot the scenario value supplied by this test or contract helper.</param>
    /// <param name="Name">The name the scenario value supplied by this test or contract helper.</param>
    
    private sealed record Capture(int Pc, int Slot, string Name);
    /// <summary>Contains checkpoint behavior and validates the documented test or verification contract.</summary>
    /// <param name="Pc">The pc the scenario value supplied by this test or contract helper.</param>
    /// <param name="Architecture">The architecture the scenario value supplied by this test or contract helper.</param>
    /// <param name="Captures">The captures the scenario value supplied by this test or contract helper.</param>
    /// <param name="Message">The message the scenario value supplied by this test or contract helper.</param>
    
    private sealed record Checkpoint(int Pc, JsonElement Architecture,
        Capture[] Captures, string Message);
    /// <summary>Contains guest builder behavior and validates the documented test or verification contract.</summary>
    
    private sealed class GuestBuilder
    {
        private readonly List<string> lines = [];
        private readonly List<SysCall> calls = [];
        private readonly List<Checkpoint> checkpoints = [];
        private readonly Dictionary<string, int> slots;
        private readonly int tag;
        private int wordCount;
        /// <summary>Initializes the guest builder fixture used by the surrounding test scenario.</summary>
        /// <param name="scenario">The scenario the scenario value supplied by this test or contract helper.</param>
        /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
        
        internal GuestBuilder(JsonElement scenario, int tag)
        {
            this.tag = tag;
            slots = CollectNames(scenario).Select((name, slot) => (name, slot))
                .ToDictionary(item => item.name, item => item.slot);
            Add($"ADJSP -{slots.Count}");
            foreach (var step in scenario.GetProperty("steps").EnumerateArray())
                AddStep(step);
            Add("HALT");
        }
        /// <summary>Verifies build image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        
        internal TernaryVmImage BuildImage()
        {
            var words = new TernaryVmAssembler().Assemble(string.Join('\n', lines)).Words;
            Assert.HasCount(wordCount, words, "Guest builder instruction addresses.");
            return new(words, version: 5);
        }
        /// <summary>Gets or sets the word count value used by the surrounding test scenario.</summary>
        
        internal int WordCount => wordCount;
        /// <summary>Gets or sets the calls value used by the surrounding test scenario.</summary>
                internal IReadOnlyList<SysCall> Calls => calls;
        /// <summary>Gets or sets the checkpoints value used by the surrounding test scenario.</summary>
                internal IReadOnlyList<Checkpoint> Checkpoints => checkpoints;
        /// <summary>Gets or sets the lines value used by the surrounding test scenario.</summary>
                internal IReadOnlyList<string> Lines => lines;
        /// <summary>Verifies collect names behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="scenario">The scenario the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        
        private static IEnumerable<string> CollectNames(JsonElement scenario)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var step in scenario.GetProperty("steps").EnumerateArray())
            {
                var operation = step.GetProperty("operation");
                string op = operation.GetProperty("op").GetString()!;
                IEnumerable<string> fields = op switch
                {
                    "create" => ["name"],
                    "alias" or "snapshot" => ["source", "destination"],
                    "write" or "read" or "release" => ["name"],
                    "push_many" => ["destination", "source"],
                    "pop_many" or "slice" => ["source", "destination"],
                    "concat" => ["left", "right", "destination"],
                    _ => throw new InvalidOperationException($"Unsupported guest operation: {op}")
                };
                foreach (string field in fields)
                {
                    if (operation.TryGetProperty(field, out var value))
                        names.Add(value.GetString()!);
                }
            }
            return names.Order(StringComparer.Ordinal);
        }
        /// <summary>Verifies add step behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="step">The step the scenario value supplied by this test or contract helper.</param>
        
        private void AddStep(JsonElement step)
        {
            var operation = step.GetProperty("operation");
            string op = operation.GetProperty("op").GetString()!;
            var outcome = step.GetProperty("expected_outcome");
            if (!outcome.GetProperty("success").GetBoolean())
                throw new InvalidOperationException(
                    $"The generated guest fixture contains unsupported rejected operation {op}.");

            switch (op)
            {
                case "create":
                {
                    int length = operation.GetProperty("values").GetArrayLength();
                    int capacity = operation.GetProperty("capacity").GetInt32();
                    int signedTag = operation.GetProperty("fixed").GetBoolean() ? -tag : tag;
                    BeginSysCall();
                    Add($"LI r0, {length}");
                    Add($"LI r2, {capacity}");
                    Add($"LI r3, {signedTag}");
                    Add($"LI r4, {tag}");
                    AddSysCall(3680, [0], new Dictionary<int, TritNumber>());
                    Add($"STSP r0, {slots[operation.GetProperty("name").GetString()!]}");

                    int index = 0;
                    foreach (var value in operation.GetProperty("values").EnumerateArray())
                    {
                        if (!IsDemandZero(value, tag))
                        {
                            BeginSysCall();
                            AddArrayInput(operation.GetProperty("name").GetString()!, 0);
                            Add($"LI r2, {index}");
                            Add($"LI r3, {ToInt64(Word(value, tag))}");
                            Add($"LI r4, {tag}");
                            AddSysCall(3683, [], new Dictionary<int, TritNumber>());
                        }
                        index++;
                    }
                    break;
                }
                case "alias":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("source").GetString()!, 0);
                    Add("LI r2, 1");
                    AddSysCall(3663, [], new Dictionary<int, TritNumber>());
                    Add($"STSP r0, {slots[operation.GetProperty("destination").GetString()!]}");
                    break;
                case "snapshot":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("source").GetString()!, 0);
                    Add($"LI r4, {tag}");
                    AddSysCall(3690, [0], new Dictionary<int, TritNumber>());
                    Add($"STSP r0, {slots[operation.GetProperty("destination").GetString()!]}");
                    break;
                case "write":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("name").GetString()!, 0);
                    Add($"LI r2, {operation.GetProperty("index").GetInt64()}");
                    Add($"LI r3, {ToInt64(Word(operation.GetProperty("value"), tag))}");
                    Add($"LI r4, {tag}");
                    AddSysCall(3683, [], new Dictionary<int, TritNumber>());
                    break;
                case "read":
                {
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("name").GetString()!, 0);
                    Add($"LI r2, {operation.GetProperty("index").GetInt64()}");
                    Add($"LI r4, {tag}");
                    var expected = new Dictionary<int, TritNumber>();
                    if (outcome.GetProperty("result").ValueKind != JsonValueKind.Null)
                        expected.Add(3, Word(outcome.GetProperty("result"), tag));
                    AddSysCall(3682, [3], expected);
                    break;
                }
                case "push_many":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("destination").GetString()!, 0);
                    AddArrayInput(operation.GetProperty("source").GetString()!, 2);
                    Add($"LI r3, {operation.GetProperty("policy").GetInt64()}");
                    Add($"LI r4, {tag}");
                    AddSysCall(3691, [], new Dictionary<int, TritNumber>());
                    break;
                case "pop_many":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("source").GetString()!, 0);
                    Add($"LI r2, {operation.GetProperty("count").GetInt64()}");
                    Add($"LI r4, {tag}");
                    AddSysCall(3692, [3], new Dictionary<int, TritNumber>());
                    Add($"STSP r3, {slots[operation.GetProperty("destination").GetString()!]}");
                    break;
                case "slice":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("source").GetString()!, 0);
                    Add($"LI r2, {operation.GetProperty("start").GetInt64()}");
                    Add($"LI r3, {operation.GetProperty("count").GetInt64()}");
                    Add($"LI r4, {tag}");
                    AddSysCall(3693, [0], new Dictionary<int, TritNumber>());
                    Add($"STSP r0, {slots[operation.GetProperty("destination").GetString()!]}");
                    break;
                case "concat":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("left").GetString()!, 0);
                    AddArrayInput(operation.GetProperty("right").GetString()!, 2);
                    Add($"LI r4, {tag}");
                    AddSysCall(3694, [0], new Dictionary<int, TritNumber>());
                    Add($"STSP r0, {slots[operation.GetProperty("destination").GetString()!]}");
                    break;
                case "release":
                    BeginSysCall();
                    AddArrayInput(operation.GetProperty("name").GetString()!, 0);
                    Add("LI r2, -1");
                    AddSysCall(3663, [], new Dictionary<int, TritNumber>());
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported guest operation: {op}");
            }

            var architecture = step.GetProperty("expected_architecture");
            foreach (var array in architecture.GetProperty("arrays").EnumerateObject())
            {
                BeginSysCall();
                AddArrayInput(array.Name, 0);
                Add($"LI r4, {tag}");
                AddSysCall(3681, [2, 3],
                    new Dictionary<int, TritNumber>
                    {
                        [2] = FromInt64(array.Value.GetProperty("length").GetInt64()),
                        [3] = FromInt64(array.Value.GetProperty("capacity").GetInt64()),
                    });
            }

            var captures = new List<Capture>();
            foreach (var array in architecture.GetProperty("arrays").EnumerateObject())
            {
                Add($"LDSP r7, {slots[array.Name]}");
                captures.Add(new(wordCount, slots[array.Name], array.Name));
            }
            checkpoints.Add(new(wordCount, architecture, captures.ToArray(),
                $"{op} step {checkpoints.Count}"));
        }
        /// <summary>Verifies add array input behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
        /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
        
        private void AddArrayInput(string name, int register)
        {
            Add($"LDSP r{register}, {slots[name]}");
        }
        /// <summary>Verifies begin sys call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        
        private void BeginSysCall()
        {
            for (int register = 0; register < 8; register++)
                Add($"LI r{register}, {101 + register}");
        }
        /// <summary>Verifies add sys call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
        /// <param name="outputRegisters">The output registers the scenario value supplied by this test or contract helper.</param>
        /// <param name="expectedOutputs">The expected outputs the scenario value supplied by this test or contract helper.</param>
        
        private void AddSysCall(int selector, int[] outputRegisters,
            Dictionary<int, TritNumber> expectedOutputs)
        {
            Add($"LI r5, {selector}");
            int pc = wordCount;
            Add("SYS 13");
            calls.Add(new(pc, selector, outputRegisters, expectedOutputs));
        }
        /// <summary>Verifies add behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="line">The line the scenario value supplied by this test or contract helper.</param>
        
        private void Add(string line)
        {
            lines.Add(line);
            wordCount += InstructionCount(line);
        }
        /// <summary>Verifies instruction count behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="line">The line the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        
        private static int InstructionCount(string line)
        {
            if (!line.StartsWith("LI ", StringComparison.Ordinal)) return 1;
            int comma = line.IndexOf(',');
            long value = long.Parse(line.AsSpan(comma + 1),
                System.Globalization.CultureInfo.InvariantCulture);
            long maximum = MaximumForWidth(22);
            if (value >= -maximum && value <= maximum) return 1;

            string digits = FromInt64(value).ToString();
            int firstNonzero = 0;
            while (firstNonzero < digits.Length - 1 && digits[firstNonzero] == '0')
                firstNonzero++;
            int count = 1;
            for (int index = firstNonzero + 1; index < digits.Length; index++)
                count += digits[index] == '0' ? 1 : 2;
            return count;
        }
    }
    /// <summary>Verifies fixture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static JsonDocument Fixture() => JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "m1d-v1-guest_workloads.json")));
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
            : Word(value, tag).Equals(FromInt64(0));
    /// <summary>Verifies scalar zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber ScalarZero(int tag) => tag is 30 or 31
        ? TritNumber.Parse(new string('-', tag == 30 ? 9 : 6) +
            new string('0', tag == 30 ? 18 : 21))
        : FromInt64(0);
    /// <summary>Verifies replay behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="scenario">The scenario the scenario value supplied by this test or contract helper.</param>
    
    private static void Replay(JsonElement scenario)
    {
        int tag = Tag(scenario.GetProperty("element_type").GetString()!);
        var builder = new GuestBuilder(scenario, tag);
        var image = builder.BuildImage();
        var vm = new ExpandedVmMachine(image,
            enableAdaptivePush: true,
            enableStringServices: true,
            enableStringOwnership: true,
            enableStringArrays: true,
            enableStringArrayBulkMutation: true,
            enableStringArrayIdentities: true);
        // Instrumented guests may span pages. Account for the actual image
        // before executing any stack or heap instructions.
        int pages = 1 + (image.Words.Count - 1) / ExpandedVmMemoryProfile.PageWords;
        var initial = vm.Snapshot();
        Assert.AreEqual(pages, initial.ImageFrames);
        Assert.AreEqual(ExpandedVmMemoryProfile.FrameCount - pages, initial.FreeFrames);
        vm.Heap.SnapshotWork = new SnapshotServiceWork();
        var callsByPc = builder.Calls.ToDictionary(call => call.Pc);
        var checkpointsByPc = builder.Checkpoints.ToDictionary(checkpoint => checkpoint.Pc);
        var captureByPc = builder.Checkpoints
            .SelectMany(checkpoint => checkpoint.Captures.Select(capture => (checkpoint, capture)))
            .ToLookup(item => item.capture.Pc);
        var actualNames = new Dictionary<string, TritNumber>(StringComparer.Ordinal);
        long limit = Math.Max(1, builder.WordCount + 1);

        for (long stepCount = 0; stepCount < limit && vm.State is not
                 (TernaryVmState.Halted or TernaryVmState.Trapped); stepCount++)
        {
            int pc = vm.ProgramCounter;
            if (callsByPc.TryGetValue(pc, out var call))
            {
                var before = vm.Snapshot();
                vm.Step();
                var after = vm.Snapshot();
                Assert.AreEqual(TernaryVmState.Running, after.State,
                    $"{scenario.GetProperty("name").GetString()}, SYS {call.Selector}: {after.Trap}");
                Assert.AreEqual(pc + 1, after.ProgramCounter);
                Assert.AreEqual(0L, ToInt64(after.Registers[1]),
                    $"{scenario.GetProperty("name").GetString()}, SYS {call.Selector} at pc {pc}");
                foreach (int register in Enumerable.Range(0, before.Registers.Count)
                             .Except(call.OutputRegisters.Append(1)))
                    Assert.AreEqual(before.Registers[register], after.Registers[register],
                        $"SYS {call.Selector} modified r{register}.");
                foreach (var expected in call.ExpectedOutputs)
                    Assert.AreEqual(expected.Value, after.Registers[expected.Key],
                        $"SYS {call.Selector} result r{expected.Key}.");
            }
            else
            {
                vm.Step();
            }

            foreach (var item in captureByPc[vm.ProgramCounter])
                actualNames[item.capture.Name] = vm.Snapshot().Registers[7];

            if (checkpointsByPc.TryGetValue(vm.ProgramCounter, out var checkpoint))
                CheckArchitecture(vm, actualNames, checkpoint.Architecture, tag,
                    $"{scenario.GetProperty("name").GetString()}: {checkpoint.Message}");
        }

        Assert.AreEqual(TernaryVmState.Halted, vm.State,
            $"{scenario.GetProperty("name").GetString()}: {vm.Trap}");
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        var final = scenario.GetProperty("final");
        Assert.AreEqual(final.GetProperty("allocated_words").GetInt64(),
            vm.Heap.SnapshotWork!.AllocatedWords);
        Assert.AreEqual(final.GetProperty("reclaimed_words").GetInt64(),
            vm.Heap.SnapshotWork.ReleasedWords);
        Assert.AreEqual(final.GetProperty("detachment_count").GetInt64(),
            vm.Heap.SnapshotWork.Detachments);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies check architecture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="names">The names the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="message">The message the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckArchitecture(ExpandedVmMachine vm,
        Dictionary<string, TritNumber> names, JsonElement expected, int tag, string message)
    {
        var expectedArrays = expected.GetProperty("arrays");
        var activeNames = expectedArrays.EnumerateObject()
            .Select(array => array.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string released in names.Keys.Where(name => !activeNames.Contains(name)).ToArray())
            names.Remove(released);
        Assert.HasCount(expectedArrays.EnumerateObject().Count(), names, message);
        CheckGroups(expected.GetProperty("identity_equivalence_groups"), names, message,
            pair => pair.Value);
        var backings = names.ToDictionary(pair => pair.Key,
            pair => vm.Heap.Read(ExpandedVmHandle.Unpack(pair.Value), 1));
        CheckGroups(expected.GetProperty("backing_sharing_groups"), backings, message,
            pair => pair.Value);

        foreach (var array in expectedArrays.EnumerateObject())
        {
            TritNumber identity = names[array.Name];
            TritNumber backing = backings[array.Name];
            Assert.IsNull(vm.Heap.PrimitiveArrayIdentitySize(
                identity, tag, out int length, out int capacity), message);
            var metadata = array.Value;
            Assert.AreEqual(metadata.GetProperty("length").GetInt32(), length, message);
            Assert.AreEqual(metadata.GetProperty("capacity").GetInt32(), capacity, message);
            Assert.AreEqual(metadata.GetProperty("signed_tag").GetInt64(),
                ToInt64(vm.Heap.Read(ExpandedVmHandle.Unpack(backing), 3)), message);
            Assert.AreEqual(metadata.GetProperty("identity_references").GetInt64(),
                ToInt64(vm.Heap.Read(ExpandedVmHandle.Unpack(identity), 0)), message);
            Assert.AreEqual(metadata.GetProperty("backing_owners").GetInt64(),
                ToInt64(vm.Heap.Read(ExpandedVmHandle.Unpack(backing), 0)), message);

            var cells = metadata.GetProperty("nonzero_values").EnumerateArray()
                .ToDictionary(cell => cell[0].GetInt32(), cell => Word(cell[1], tag));
            for (int index = 0; index < length; index++)
            {
                Assert.IsNull(vm.Heap.LoadPrimitiveArrayIdentity(identity, index, tag, out var actual), message);
                Assert.AreEqual(cells.GetValueOrDefault(index, ScalarZero(tag)), actual,
                    $"{message}; {array.Name}[{index}]");
            }
        }

        Assert.AreEqual(expected.GetProperty("live_allocations").GetInt32(),
            vm.Heap.LiveCount, message);
        Assert.AreEqual(expected.GetProperty("live_words").GetInt32(),
            vm.Heap.LiveWords, message);
        Assert.AreEqual(expected.GetProperty("mapped_pages").GetInt32(),
            vm.Heap.MappedPages, message);
        Assert.AreEqual(expected.GetProperty("resident_frames").GetInt32(),
            vm.Heap.ResidentPages, message);
        int expectedFreeFrames = ExpandedVmMemoryProfile.FrameCount -
            vm.Snapshot().ImageFrames - vm.Snapshot().StackFrames -
            expected.GetProperty("resident_frames").GetInt32();
        Assert.AreEqual(expectedFreeFrames, vm.Snapshot().FreeFrames, message);
        Assert.AreEqual(expected.GetProperty("detachment_count").GetInt64(),
            vm.Heap.SnapshotWork!.Detachments, message);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies check groups behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="message">The message the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <typeparam name="T">The t value type used by this test or contract helper.</typeparam>
    
    private static void CheckGroups<T>(JsonElement expected,
        Dictionary<string, T> actual, string message, Func<KeyValuePair<string, T>, T> value)
    {
        var groups = expected.EnumerateArray()
            .Select(group => group.EnumerateArray().Select(item => item.GetString()!).ToArray())
            .ToArray();
        Assert.AreEqual(actual.Count, groups.Sum(group => group.Length), message);
        Assert.AreEqual(actual.Count, groups.SelectMany(group => group).Distinct().Count(), message);
        Assert.AreEqual(groups.Length, actual.Values.Distinct().Count(), message);
        foreach (var group in groups)
            foreach (string name in group)
                Assert.AreEqual(value(new(group[0], actual[group[0]])),
                    value(new(name, actual[name])), message);
    }
    /// <summary>Verifies generated sys13 replay matches independent model for every primitive type behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GeneratedSys13ReplayMatchesIndependentModelForEveryPrimitiveType()
    {
        using var fixture = Fixture();
        var scenarios = fixture.RootElement.GetProperty("scenarios").EnumerateArray().ToArray();
        Assert.HasCount(64, scenarios);
        Assert.HasCount(32, scenarios.Select(item =>
                item.GetProperty("element_type").GetString()).Distinct().ToArray());
        int operations = 0;
        foreach (var scenario in scenarios)
        {
            operations += scenario.GetProperty("steps").GetArrayLength();
            Replay(scenario);
        }
        Assert.AreEqual(1512, operations);
    }
    /// <summary>Verifies typed guest mismatch traps without changing registers or heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedGuestMismatchTrapsWithoutChangingRegistersOrHeap()
    {
        const string assembly = """
            LI r0, 1
            LI r2, 1
            LI r3, 29
            LI r5, 3680
            SYS 13
            LI r4, 28
            LI r5, 3681
            SYS 13
            """;
        var image = new TernaryVmImage(new TernaryVmAssembler().Assemble(assembly).Words, version: 5);
        var vm = new ExpandedVmMachine(image,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableStringArrayIdentities: true);
        vm.Heap.SnapshotWork = new SnapshotServiceWork();
        for (int i = 0; i < 7; i++) vm.Step();
        var before = vm.Snapshot();
        int liveCount = vm.Heap.LiveCount;
        int liveWords = vm.Heap.LiveWords;
        vm.Step();
        var after = vm.Snapshot();
        Assert.AreEqual(TernaryVmState.Trapped, after.State);
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, after.Trap);
        Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
        Assert.AreEqual(liveCount, vm.Heap.LiveCount);
        Assert.AreEqual(liveWords, vm.Heap.LiveWords);
        vm.Heap.ValidateAllocationInvariants();
    }
}
