using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex array guest behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmComplexArrayGuestTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Contains operation behavior and validates the documented test or verification contract.</summary>
    /// <param name="Case">The case the scenario value supplied by this test or contract helper.</param>
    /// <param name="Tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="Op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="Root">The root the scenario value supplied by this test or contract helper.</param>
    /// <param name="Other">The other the scenario value supplied by this test or contract helper.</param>
    /// <param name="Target">The target the scenario value supplied by this test or contract helper.</param>
    /// <param name="A">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="B">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="C">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="Trap">The trap the scenario value supplied by this test or contract helper.</param>
    /// <param name="Real">The real the scenario value supplied by this test or contract helper.</param>
    /// <param name="Imag">The imag the scenario value supplied by this test or contract helper.</param>
    /// <param name="Digest">The digest the scenario value supplied by this test or contract helper.</param>
    
    private sealed record Operation(int Case, int Tag, string Op, string Root, string Other,
        string Target, long A, long B, long C, TernaryVmTrap? Trap, long Real, long Imag, string Digest)
    {
        /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="line">The line the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                internal static Operation Parse(string line)
        {
            string[] p = line.Split('\t');
            // Executes a local helper step used by the surrounding test scenario.
                        long N(int i) => long.Parse(p[i], CultureInfo.InvariantCulture);
            return new((int)N(0), (int)N(1), p[2], p[3], p[4], p[5], N(6), N(7), N(8),
                p[9] == "-" ? null : Enum.Parse<TernaryVmTrap>(p[9]), N(10), N(11), p[12]);
        }
        /// <summary>Gets or sets the selector value used by the surrounding test scenario.</summary>
        
        internal int Selector => Op switch
        {
            "create" => 3680, "info" => 3681, "load" or "wrongload" => 3682,
            "store" or "wrong" => 3683, "append" => 3684, "pop" => 3685,
            "reserve" => 3686, "adaptive" => 3687, "copy" => 3688, "deepcopy" => 3689,
            "snapshot" => 3690, "bulk" => 3691, "popmany" => 3692,
            "slice" => 3693, "concat" => 3694, "alias" or "release" => 3663,
            _ => throw new InvalidOperationException(Op)
        };
        /// <summary>Gets or sets the handle output value used by the surrounding test scenario.</summary>
                internal int? HandleOutput => Op switch
        {
            "create" or "copy" or "deepcopy" or "snapshot" or "slice" or "concat" => 0,
            "popmany" => 3, _ => null
        };
        /// <summary>Gets or sets the outputs value used by the surrounding test scenario.</summary>
                internal int[] Outputs => Op switch
        {
            "info" => [2, 3], "load" or "pop" or "wrongload" => [3, 6],
            _ => HandleOutput is int r ? [r] : []
        };
    }
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="version">The version the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmImage Image(string source, int version = 6) =>
        new(new TernaryVmAssembler().Assemble(source).Words, version: version);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="identities">The identities the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="bulk">The bulk the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="heapPages">The heap pages the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmImage image, bool identities = true,
        bool adaptive = true, bool bulk = true, bool profile = false, int heapPages = 12)
    {
        int imagePages = (image.Words.Count + Page - 1) / Page;
        return new(image, stackLimit: (imagePages + heapPages + 1) * Page,
            stackBase: (imagePages + heapPages + 2) * Page, profileGrowth: profile,
            enableAdaptivePush: adaptive, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableStringArrayBulkMutation: bulk,
            enableStringArrayIdentities: identities);
    }
    /// <summary>Verifies build behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="operations">The operations the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmImage Build(IEnumerable<Operation> operations)
    {
        var ops = operations.ToArray();
        var slots = ops.SelectMany(op => new[] { op.Root, op.Other, op.Target })
            .Where(name => name != "-").Distinct().Order(StringComparer.Ordinal)
            .Select((name, slot) => (name, slot)).ToDictionary(pair => pair.name, pair => pair.slot);
        var lines = new List<string> { $"ADJSP -{slots.Count}" };
        // Executes a local helper step used by the surrounding test scenario.
                void Li(int r, long value) => lines.Add(FormattableString.Invariant($"LI r{r}, {value}"));
        // Executes a local helper step used by the surrounding test scenario.
                void Ld(int r, string name) => lines.Add($"LDSP r{r}, {slots[name]}");
        // Executes a local helper step used by the surrounding test scenario.
                void St(int r, string name) => lines.Add($"STSP r{r}, {slots[name]}");

        foreach (var op in ops)
        {
            for (int r = 0; r < 9; r++) Li(r, 101 + r);
            if (op.Op == "create")
            {
                Li(0, op.A); Li(2, op.B); Li(3, op.C == 0 ? op.Tag : -op.Tag);
            }
            else
            {
                Ld(0, op.Root);
                Li(4, op.Op is "wrong" or "wrongload" ? 65 - op.Tag : op.Tag);
                switch (op.Op)
                {
                    case "store": case "wrong": Li(2, op.A); Li(3, op.B); Li(6, op.C); break;
                    case "append": case "adaptive": Li(2, op.B); Li(6, op.C); break;
                    case "load": case "wrongload": case "reserve": case "popmany": Li(2, op.A); break;
                    case "bulk": Ld(2, op.Other); Li(3, op.A); break;
                    case "slice": Li(2, op.A); Li(3, op.B); break;
                    case "concat": Ld(2, op.Other); break;
                    case "alias": Li(2, 1); break;
                    case "release": Li(2, -1); break;
                }
            }
            Li(5, op.Selector);
            lines.Add("SYS 13");
            if (op.HandleOutput is int output && op.Trap is null)
                St(output, op.Op == "create" ? op.Root : op.Target);
            if (op.Op == "alias") St(0, op.Target);
        }
        lines.Add("HALT");
        return Image(string.Join('\n', lines));
    }
    /// <summary>Verifies check result behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="before">The before the scenario value supplied by this test or contract helper.</param>
    /// <param name="after">The after the scenario value supplied by this test or contract helper.</param>
    /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
    /// <param name="outputs">The outputs the scenario value supplied by this test or contract helper.</param>
    /// <param name="context">The context the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckResult(ExpandedVmSnapshot before, ExpandedVmSnapshot after,
        TernaryVmTrap? trap, int[] outputs, string context)
    {
        Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps, context);
        Assert.AreEqual(trap, after.Trap, context);
        Assert.AreEqual(before.StackPointer, after.StackPointer, context);
        Assert.AreEqual(before.ProgramCounter + (trap is null ? 1 : 0), after.ProgramCounter, context);
        Assert.AreEqual(trap is null ? TernaryVmState.Running : TernaryVmState.Trapped, after.State, context);
        foreach (int r in Enumerable.Range(0, before.Registers.Count))
        {
            if (trap is null && (r == 1 || outputs.Contains(r))) continue;
            Assert.AreEqual(before.Registers[r], after.Registers[r], $"{context}: r{r}");
        }
        if (trap is null) Assert.AreEqual(0L, ToInt64(after.Registers[1]), context);
        else
        {
            Assert.AreEqual(before.HeapFrames, after.HeapFrames, context);
            Assert.AreEqual(before.HeapPages, after.HeapPages, context);
            Assert.AreEqual(before.FreeFrames, after.FreeFrames, context);
            Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries, context);
        }
    }
    /// <summary>Verifies replay behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="operations">The operations the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    private static void Replay(IReadOnlyList<Operation> operations, bool profile)
    {
        var image = Build(operations);
        var vm = Machine(image, profile: profile);
        var roots = new SortedDictionary<string, TritNumber>(StringComparer.Ordinal);
        int next = 0;
        while (vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped))
        {
            Assert.IsLessThan(image.Words.Count + 1L, vm.MachineSteps, "Guest must terminate.");
            if (TernaryVmInstructionCodec.Decode(image.Words[vm.ProgramCounter], imageVersion: 6).Opcode != TernaryVmOpcode.SystemCall)
            {
                vm.Step();
                continue;
            }
            var op = operations[next++];
            var before = vm.Snapshot();
            Assert.AreEqual((long)op.Selector, ToInt64(before.Registers[5]), op.ToString());
            vm.Step();
            var after = vm.Snapshot();
            CheckResult(before, after, op.Trap, op.Outputs, op.ToString());
            if (op.Trap is null)
            {
                if (op.HandleOutput is int output)
                    roots.Add(op.Op == "create" ? op.Root : op.Target, after.Registers[output]);
                if (op.Op == "alias") roots.Add(op.Target, roots[op.Root]);
                if (op.Op == "release") roots.Remove(op.Root);
                if (op.Op is "load" or "pop" or "info")
                {
                    Assert.AreEqual(op.Real, ToInt64(after.Registers[op.Op == "info" ? 2 : 3]), op.ToString());
                    Assert.AreEqual(op.Imag, ToInt64(after.Registers[op.Op == "info" ? 3 : 6]), op.ToString());
                }
            }
            vm.Heap.ValidateAllocationInvariants();
            string state = ExpandedVmComplexArrayIdentityDifferentialTests.State(vm.Heap, roots, op.Tag, signedTag: true);
            string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(state)));
            Assert.AreEqual(op.Digest, digest, $"{op}\nObserved state:\n{state}");
            if (vm.GrowthMetrics is { } metrics)
            {
                Assert.AreEqual(0L, metrics.Requests, op.ToString());
                Assert.AreEqual(0L, metrics.Failures, op.ToString());
            }
        }
        Assert.AreEqual(operations.Count, next);
        Assert.AreEqual(operations[^1].Trap, vm.Trap);
        if (vm.Trap is null)
        {
            Assert.AreEqual(TernaryVmState.Halted, vm.State);
            Assert.IsEmpty(roots);
            Assert.AreEqual(0, vm.Heap.LiveCount);
            Assert.AreEqual(0, vm.Heap.LiveWords);
            Assert.AreEqual(0, vm.Heap.MappedPages);
            Assert.AreEqual(0, vm.Heap.ResidentPages);
        }
    }
    /// <summary>Verifies generated sys13 replay matches independent pair model behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    
    [DataRow(32)]
    [DataRow(33)]
    [TestMethod]
    public void GeneratedSys13ReplayMatchesIndependentPairModel(int tag)
    {
        var scenarios = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "cx6-guest-vectors.tsv"))
            .Skip(1).Select(Operation.Parse).Where(op => op.Tag == tag).GroupBy(op => op.Case).ToArray();
        Assert.HasCount(12, scenarios);
        var selectors = new HashSet<int>();
        int accepted = 0, rejected = 0;
        foreach (var scenario in scenarios)
        {
            var prefix = new List<Operation>();
            bool profile = scenario.Key % 4 < 2;
            foreach (var op in scenario)
            {
                selectors.Add(op.Selector);
                if (op.Trap is null)
                {
                    prefix.Add(op);
                    accepted++;
                }
                else
                {
                    // A guest trap is terminal. Re-execute the accepted prefix
                    // in a fresh image and end on this rejection; no resume hook.
                    Replay([.. prefix, op], profile);
                    rejected++;
                }
            }
            Replay(prefix, profile);
        }
        CollectionAssert.AreEquivalent(Enumerable.Range(3680, 15).Append(3663).ToArray(), selectors.ToArray());
        Assert.AreEqual(tag == 32 ? 671 : 658, accepted);
        Assert.AreEqual(tag == 32 ? 75 : 87, rejected);
    }
    /// <summary>Verifies new behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="capacity">The capacity the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string New(int tag, int length = 1, int capacity = 2) =>
        $"LI r0, {length}\nLI r2, {capacity}\nLI r3, {tag}\nLI r5, 3680\nSYS 13\n";
    /// <summary>Verifies select behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Select(int selector) => $"LI r5, {selector}\nSYS 13\n";
    /// <summary>Verifies inputs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Inputs(int tag, long index = 0) =>
        $"LI r1, 102\nLI r2, {index}\nLI r3, 104\nLI r4, {tag}\nLI r6, 107\nLI r8, 109\n";
    /// <summary>Verifies scalar zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long ScalarZero(int tag) => ToInt64(TritNumber.Parse(
        new string('-', tag == 32 ? 9 : 6) + new string('0', tag == 32 ? 18 : 21)));
    /// <summary>Verifies to sys behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmSnapshot ToSys(ExpandedVmMachine vm, TernaryVmImage image)
    {
        while (TernaryVmInstructionCodec.Decode(image.Words[vm.ProgramCounter], imageVersion: image.Version == 5 ? 4 : image.Version).Opcode != TernaryVmOpcode.SystemCall)
        {
            Assert.IsLessThan(image.Words.Count + 1L, vm.MachineSteps);
            vm.Step();
            Assert.AreEqual(TernaryVmState.Running, vm.State);
        }
        return vm.Snapshot();
    }
    /// <summary>Verifies call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
    /// <param name="outputs">The outputs the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmSnapshot Call(ExpandedVmMachine vm, TernaryVmImage image,
        TernaryVmTrap? trap = null, params int[] outputs)
    {
        var before = ToSys(vm, image);
        vm.Step();
        var after = vm.Snapshot();
        CheckResult(before, after, trap, outputs, $"SYS {ToInt64(before.Registers[5])}");
        return after;
    }
    /// <summary>Verifies only version6 with array identity capability admits complex tags behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OnlyVersion6WithArrayIdentityCapabilityAdmitsComplexTags()
    {
        foreach (int tag in new[] { 32, -32, 33, -33 })
        {
            string source = New(tag) + "HALT";
            foreach (int version in new[] { 1, 2, 3, 4 })
            {
                var old = new TernaryVmMachine(Image(source, version)).Run(30).Snapshot;
                Assert.AreEqual(version == 1 ? TernaryVmTrap.InvalidEncoding : TernaryVmTrap.InvalidSystemCall, old.Trap);
            }
            var oldImage = Image(source, 5);
            var oldVm = Machine(oldImage);
            Call(oldVm, oldImage, TernaryVmTrap.BufferTypeMismatch);
            Assert.AreEqual(0, oldVm.Heap.LiveWords);
            var image = Image(source);
            var disabled = Machine(image, identities: false);
            Call(disabled, image, TernaryVmTrap.InvalidSystemCall);
            Assert.AreEqual(0, disabled.Heap.LiveWords);
            var enabled = Machine(image);
            var result = Call(enabled, image, null, 0);
            var backing = ExpandedVmHandle.Unpack(enabled.Heap.Read(ExpandedVmHandle.Unpack(result.Registers[0]), 1));
            Assert.AreEqual((long)tag, ToInt64(enabled.Heap.Read(backing, 3)));
            Assert.AreEqual(10, enabled.Heap.LiveWords);
        }
        foreach (int tag in new[] { -34, 34, 80, 83 })
        {
            var image = Image(New(tag) + "HALT");
            var vm = Machine(image);
            Call(vm, image, TernaryVmTrap.BufferTypeMismatch);
            Assert.AreEqual(0, vm.Heap.LiveWords);
        }
    }
    /// <summary>Verifies independent adaptive and bulk capabilities still gate complex calls behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentAdaptiveAndBulkCapabilitiesStillGateComplexCalls()
    {
        foreach (int tag in new[] { 32, 33 })
        foreach (var (selector, policy, adaptive, bulk) in new[]
        {
            (3687, 0, false, true), (3691, -1, false, true),
            (3691, 0, true, false), (3692, 0, true, false)
        })
        {
            var image = Image(New(tag) + Inputs(tag) + $"LI r3, {policy}\n" + Select(selector) + "HALT");
            var vm = Machine(image, adaptive: adaptive, bulk: bulk);
            Call(vm, image, null, 0);
            Call(vm, image, TernaryVmTrap.InvalidSystemCall);
            Assert.AreEqual(10, vm.Heap.LiveWords);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies legacy scalar and string load and pop preserve r6 in both expanded versions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LegacyScalarAndStringLoadAndPopPreserveR6InBothExpandedVersions()
    {
        foreach (int version in new[] { 5, 6 })
        foreach (int tag in new[] { 12, 28, 29, 30, 31, 81, 82 })
        {
            // String demand-zero cells return the established empty-string handle.
            var image = Image(New(tag) + Inputs(tag == 82 ? -999 : tag) +
                Select(3682) + Select(3685) + "LI r2, -1\n" + Select(3663) + "HALT", version);
            var vm = Machine(image);
            Call(vm, image, null, 0);
            var loaded = Call(vm, image, null, 3);
            var popped = Call(vm, image, null, 3);
            Assert.AreEqual(loaded.Registers[3], popped.Registers[3]);
            Assert.AreEqual(107L, ToInt64(popped.Registers[6]));
            Call(vm, image);
            Assert.AreEqual(0, vm.Heap.LiveWords);
        }
    }
    /// <summary>Verifies mixed formats and legacy raw or string services cannot access complex payloads behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedFormatsAndLegacyRawOrStringServicesCannotAccessComplexPayloads()
    {
        foreach (int tag in new[] { 32, 33 })
        {
            foreach (int selector in new[] { 3648, 3649, 3647, 3666, 3667 })
            {
                var image = Image(New(tag) + Inputs(tag) + Select(selector) + "HALT");
                var vm = Machine(image);
                Call(vm, image, null, 0);
                Call(vm, image, TernaryVmTrap.BufferTypeMismatch);
                Assert.AreEqual(10, vm.Heap.LiveWords);
                vm.Heap.ValidateAllocationInvariants();
            }
            foreach (int selector in new[] { 3691, 3694 })
            {
                var image = Image(New(tag) + "MOV r7, r0\n" + New(65-tag) +
                    "MOV r2, r0\nMOV r0, r7\nLI r3, -1\n" +
                    $"LI r4, {tag}\n" + Select(selector) + "HALT");
                var vm = Machine(image);
                Call(vm, image, null, 0);
                Call(vm, image, null, 0);
                Call(vm, image, TernaryVmTrap.BufferTypeMismatch);
                Assert.AreEqual(20, vm.Heap.LiveWords);
                vm.Heap.ValidateAllocationInvariants();
            }
        }
    }
    /// <summary>Verifies malformed imaginary read and pop do not publish either result register behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedImaginaryReadAndPopDoNotPublishEitherResultRegister()
    {
        foreach (int tag in new[] { 32, 33 })
        foreach (int selector in new[] { 3682, 3685 })
        {
            var image = Image(New(tag) + Inputs(tag) + Select(selector) + "HALT");
            var vm = Machine(image);
            var created = Call(vm, image, null, 0);
            var backing = ExpandedVmHandle.Unpack(vm.Heap.Read(ExpandedVmHandle.Unpack(created.Registers[0]), 1));
            // Host fault-injection only: guest raw writes are blocked.
            vm.Heap.Write(backing, 5, FromInt64(1));
            Call(vm, image, TernaryVmTrap.InvalidFloatEncoding);
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(backing, 1)));
            Assert.AreEqual(0L, ToInt64(vm.Heap.Read(backing, 4)));
            Assert.AreEqual(1L, ToInt64(vm.Heap.Read(backing, 5)));
        }
    }
    /// <summary>Verifies page crossing store preflights both cold frames through guest dispatch behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    
    [DataRow(32)]
    [DataRow(33)]
    [TestMethod]
    public void PageCrossingStorePreflightsBothColdFramesThroughGuestDispatch(int tag)
    {
        foreach (int free in new[] { 1, 2 })
        {
            long zero = ScalarZero(tag);
            var image = Image(New(tag, 1500, 1500) + Inputs(tag, 1091) +
                $"LI r3, {zero}\nLI r6, {zero}\n" + Select(3683) + "HALT");
            var vm = Machine(image, heapPages: 750);
            var result = Call(vm, image, null, 0);
            var id = result.Registers[0];
            var backing = ExpandedVmHandle.Unpack(vm.Heap.Read(ExpandedVmHandle.Unpack(id), 1));
            // Consume frames with a separate raw allocation, without touching
            // any cold complex-payload page. The test owns this blocker.
            int words = vm.Heap.FreeFrames * Page;
            Assert.IsTrue(vm.Heap.TryAllocate(words, out var blocker));
            for (int offset = 0; vm.Heap.FreeFrames > free; offset += Page)
                Assert.IsTrue(vm.Heap.TryWrite(blocker, offset, FromInt64(1)));
            Assert.AreEqual(free, vm.Heap.FreeFrames);
            var before = vm.Snapshot();
            Call(vm, image, free == 1 ? TernaryVmTrap.MemoryLimitExceeded : null);
            Assert.AreEqual(free == 1 ? 1 : 0, vm.Heap.FreeFrames);
            Assert.AreEqual(before.HeapFrames + (free == 1 ? 0 : 2), vm.Heap.ResidentPages);
            Assert.AreEqual(0L, ToInt64(vm.Heap.Read(backing, 2186)));
            Assert.AreEqual(0L, ToInt64(vm.Heap.Read(backing, 2187)));
            Assert.AreEqual(1500L, ToInt64(vm.Heap.Read(backing, 1)));
            vm.Heap.ValidateAllocationInvariants();
            vm.Heap.Release(blocker);
        }
    }
    /// <summary>Verifies href validation and release reject stale identity without changing heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void HrefValidationAndReleaseRejectStaleIdentityWithoutChangingHeap()
    {
        foreach (int tag in new[] { 32, 33 })
        {
            var image = Image(New(tag) + "LI r2, 0\n" + Select(3663) +
                "LI r2, -1\n" + Select(3663) + "LI r2, 0\n" + Select(3663) + "HALT");
            var vm = Machine(image);
            Call(vm, image, null, 0);
            Call(vm, image);
            Assert.AreEqual(10, vm.Heap.LiveWords);
            Call(vm, image);
            Assert.AreEqual(0, vm.Heap.LiveWords);
            Call(vm, image, TernaryVmTrap.MemoryBounds);
            Assert.AreEqual(0, vm.Heap.LiveCount);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
}
