using System.Text;
using System.Text.Json;
using Triad.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains m1 d above heap managed string guest differential behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1DAboveHeapManagedStringGuestDifferentialTests
{
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static TritNumber Zero => FromInt64(0);
    /// <summary>Contains guest call behavior and validates the documented test or verification contract.</summary>
    /// <param name="Pc">The pc the scenario value supplied by this test or contract helper.</param>
    /// <param name="CheckpointPc">The checkpoint pc the scenario value supplied by this test or contract helper.</param>
    /// <param name="Selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <param name="OutputRegisters">The output registers the scenario value supplied by this test or contract helper.</param>
    
    private sealed record GuestCall(int Pc, int CheckpointPc, int Selector,
        int[] OutputRegisters);
    /// <summary>Verifies managed string hia dispatch matches independent child ownership oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ManagedStringHiaDispatchMatchesIndependentChildOwnershipOracle()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "m1d-v1-string_workload.json")));
        var milestones = fixture.RootElement.GetProperty("milestones").EnumerateArray().ToArray();
        Assert.HasCount(13, milestones);

        var code = new StringBuilder();
        var calls = new List<GuestCall>();
        var assembler = new TernaryVmAssembler();
        // Appends guest instructions to the assembled differential workload.
        void Add(string instructions)
        {
            code.AppendLine(instructions);
        }
        // Records a guest service call and its instruction checkpoints in the workload trace.
        void AddService(int selector, string setup, string after = "",
            params int[] outputRegisters)
        {
            Add(setup);
            Add($"LI r5, {selector}");
            int pc = assembler.Assemble(code.ToString()).Words.Count;
            Add("SYS 13");
            Add(after);
            int checkpointPc = assembler.Assemble(code.ToString()).Words.Count;
            calls.Add(new(pc, checkpointPc, selector, outputRegisters));
        }
        // Emits stack setup and UTF-9T words for a guest string argument.
        void AddString(string text, int targetSlot)
        {
            var packed = Utf9TEncoding.Instance.Encode(text);
            Add($"ADJSP -{packed.Words.Length}");
            for (int index = 0; index < packed.Words.Length; index++)
            {
                Add($"LI r4, {packed.Words[index]}");
                Add($"STSP r4, {index}");
            }
            AddService(3655,
                $"LI r0, {packed.ScalarCount}\nLI r2, {packed.CodeUnitCount}\nLI r3, 0",
                $"ADJSP {packed.Words.Length}\nSTSP r0, {targetSlot}", 0);
        }

        Add("ADJSP -5");
        AddString("X", 0);
        AddString("Y", 1);
        AddService(3680, "LI r0, 2\nLI r2, 2\nLI r3, 82\nLI r4, 17",
            "STSP r0, 2", 0);
        AddService(3683, "LDSP r0, 2\nLI r2, 0\nLDSP r3, 0\nLI r4, -17");
        AddService(3683, "LDSP r0, 2\nLI r2, 1\nLDSP r3, 0\nLI r4, 99");
        AddService(3663, "LDSP r0, 2\nLI r2, 1\nLI r4, 101",
            "LDSP r4, 2\nSTSP r4, 3");
        AddService(3690, "LDSP r0, 2\nLI r4, -101",
            "STSP r0, 4", 0);
        AddService(3683, "LDSP r0, 3\nLI r2, 0\nLDSP r3, 1\nLI r4, 123");
        AddService(3663, "LDSP r0, 4\nLI r2, -1");
        AddService(3663, "LDSP r0, 2\nLI r2, -1");
        AddService(3663, "LDSP r0, 3\nLI r2, -1");
        AddService(3663, "LDSP r0, 0\nLI r2, -1");
        AddService(3663, "LDSP r0, 1\nLI r2, -1", "ADJSP 5");
        Add("HALT");

        var image = new TernaryVmImage(assembler.Assemble(code.ToString()).Words, version: 5);
        var vm = new ExpandedVmMachine(image,
            enableStringServices: true,
            enableStringOwnership: true,
            enableStringArrays: true,
            enableStringArrayBulkMutation: true,
            enableStringArrayIdentities: true);

        // Step() is a no-op on a terminal VM. These setup and capture
        // sequences are straight-line, so require progress on every step.
        void AdvanceTo(int target)
        {
            while (vm.ProgramCounter < target)
            {
                int pc = vm.ProgramCounter;
                vm.Step();
                Assert.AreEqual(TernaryVmState.Running, vm.State,
                    $"String replay stopped at PC {pc} before {target}: {vm.Trap}");
                Assert.AreEqual(pc + 1, vm.ProgramCounter);
            }
            Assert.AreEqual(target, vm.ProgramCounter);
        }

        Assert.HasCount(13, calls);
        var handles = new Dictionary<string, TritNumber>(StringComparer.Ordinal);
        foreach (var (call, expected) in calls.Zip(milestones))
        {
            AdvanceTo(call.Pc);
            var before = vm.Snapshot();
            vm.Step();
            var afterCall = vm.Snapshot();
            Assert.AreEqual(TernaryVmState.Running, afterCall.State,
                $"SYS {call.Selector}: {afterCall.Trap}");
            Assert.AreEqual(call.Pc + 1, afterCall.ProgramCounter);
            Assert.AreEqual(0L, ToInt64(afterCall.Registers[1]),
                $"SYS {call.Selector} status");
            foreach (int register in Enumerable.Range(0, before.Registers.Count)
                         .Except(call.OutputRegisters.Append(1)))
                Assert.AreEqual(before.Registers[register], afterCall.Registers[register],
                    $"SYS {call.Selector} changed r{register}.");

            AdvanceTo(call.CheckpointPc);
            if (call.Selector == 3655)
                handles[expected.GetProperty("stage").GetString() == "new_string_x" ? "x" : "y"] =
                    afterCall.Registers[0];
            else if (call.Selector == 3680)
                handles["a"] = afterCall.Registers[0];
            else if (call.Selector == 3663 && expected.GetProperty("stage").GetString() == "alias_a")
                handles["alias"] = handles["a"];
            else if (call.Selector == 3690)
                handles["saved"] = afterCall.Registers[0];

            CheckMilestone(vm, expected, handles);
        }

        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10),
            $"String guest replay: {vm.Trap}");
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies check milestone behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="handles">The handles the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckMilestone(ExpandedVmMachine vm, JsonElement expected,
        IReadOnlyDictionary<string, TritNumber> handles)
    {
        Assert.AreEqual(expected.GetProperty("live_allocations").GetInt32(), vm.Heap.LiveCount);
        Assert.AreEqual(expected.GetProperty("live_words").GetInt32(), vm.Heap.LiveWords);

        var strings = expected.GetProperty("string_references");
        CheckStringReference(vm, handles, "x", strings.GetProperty("x").GetInt64());
        CheckStringReference(vm, handles, "y", strings.GetProperty("y").GetInt64());

        var arrays = expected.GetProperty("arrays");
        var activeNames = arrays.EnumerateObject()
            .Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        Assert.HasCount(activeNames.Count, handles.Keys.Where(activeNames.Contains).ToArray());
        var activeHandles = activeNames.ToDictionary(name => name, name => handles[name],
            StringComparer.Ordinal);
        CheckGroups(expected.GetProperty("identity_equivalence_groups"), activeHandles);

        var backings = new Dictionary<string, TritNumber>(StringComparer.Ordinal);
        foreach (var array in arrays.EnumerateObject())
        {
            TritNumber identity = activeHandles[array.Name];
            var identityHandle = ExpandedVmHandle.Unpack(identity);
            TritNumber backing = vm.Heap.Read(identityHandle, 1);
            backings.Add(array.Name, backing);
            Assert.AreEqual(array.Value.GetProperty("identity_references").GetInt64(),
                ToInt64(vm.Heap.Read(identityHandle, 0)), array.Name);
            var backingHandle = ExpandedVmHandle.Unpack(backing);
            Assert.AreEqual(array.Value.GetProperty("backing_owners").GetInt64(),
                ToInt64(vm.Heap.Read(backingHandle, 0)), array.Name);
            Assert.AreEqual(array.Value.GetProperty("length").GetInt32(),
                ToInt64(vm.Heap.Read(backingHandle, 1)), array.Name);
            Assert.AreEqual(array.Value.GetProperty("capacity").GetInt32(),
                ToInt64(vm.Heap.Read(backingHandle, 2)), array.Name);
            Assert.AreEqual(array.Value.GetProperty("signed_tag").GetInt64(),
                ToInt64(vm.Heap.Read(backingHandle, 3)), array.Name);

            var values = array.Value.GetProperty("values").EnumerateArray().ToArray();
            for (int index = 0; index < values.Length; index++)
            {
                TritNumber expectedChild = values[index].GetString() switch
                {
                    "X" => handles["x"],
                    "Y" => handles["y"],
                    null => Zero,
                    string value => throw new AssertFailedException(
                        $"Unexpected managed-string oracle value: {value}"),
                };
                Assert.AreEqual(expectedChild,
                    vm.Heap.Read(backingHandle, 4 + index),
                    $"{array.Name}[{index}]");
            }
        }
        CheckGroups(expected.GetProperty("backing_sharing_groups"), backings);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies check string reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="handles">The handles the scenario value supplied by this test or contract helper.</param>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckStringReference(ExpandedVmMachine vm,
        IReadOnlyDictionary<string, TritNumber> handles, string name, long expected)
    {
        if (expected == 0)
        {
            if (!handles.TryGetValue(name, out var releasedHandle))
                return;
            Assert.IsFalse(vm.Heap.TryGetLiveHandle(releasedHandle, out _, out _), name);
            return;
        }
        Assert.IsTrue(vm.Heap.TryGetLiveHandle(handles[name], out var handle, out _), name);
        Assert.AreEqual(expected, ToInt64(vm.Heap.Read(handle, 0)), name);
    }
    /// <summary>Verifies check groups behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckGroups(JsonElement expected,
        IReadOnlyDictionary<string, TritNumber> actual)
    {
        var groups = expected.EnumerateArray()
            .Select(group => group.EnumerateArray().Select(item => item.GetString()!).ToArray())
            .ToArray();
        Assert.AreEqual(actual.Count, groups.Sum(group => group.Length));
        Assert.AreEqual(actual.Count, groups.SelectMany(group => group).Distinct().Count());
        Assert.AreEqual(groups.Length, actual.Values.Distinct().Count());
        foreach (var group in groups)
            foreach (string name in group)
                Assert.AreEqual(actual[group[0]], actual[name]);
    }
}
