using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using Triad.Verification;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmComplexArrayAcceptanceTests
{
    private static TernaryVmArtifact Compile(ValidatedProgram p, bool lastUse = false, long budget = 100_000) =>
        ExpandedVmComplexArrayCompilerTests.Compile(p, lastUse, budget);

    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, int heapPages = 0, bool profile = false)
    {
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        int page = ExpandedVmMemoryProfile.PageWords;
        int start = ((image.Words.Count + page - 1) / page) * page;
        int limit = heapPages == 0 ? ExpandedVmLayout.DefaultStackLimit : start + (heapPages + 1) * page;
        int stackBase = heapPages == 0 ? ExpandedVmMemoryProfile.LogicalWords : limit + page;
        return new(image, limit, stackBase, profileGrowth: profile, enableAdaptivePush: true,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableStringArrayBulkMutation: true, enableStringArrayIdentities: true);
    }

    private static long Pow3(int n)
    {
        long value = 1;
        while (n-- > 0) value *= 3;
        return value;
    }

    // Independently pack exact small integers into canonical F27. Do not use
    // FloatRounder, the arithmetic library, or the VM codec for expected words.
    private static long Packed(int n, string type)
    {
        int p = type == "complex" ? 18 : 21;
        if (n == 0) return -(Pow3(27 - p) - 1) / 2 * Pow3(p);
        long m = Math.Abs(n);
        int exponent = p - 1;
        while (m < (Pow3(p - 1) + 1) / 2) { m *= 3; exponent--; }
        return exponent * Pow3(p) + Math.Sign(n) * m;
    }

    private static void Complete(ExpandedVmMachine vm, string type, int real, int imaginary, string context)
    {
        Assert.AreEqual(TernaryVmState.Halted, vm.State, $"{context}: {vm.Trap}");
        var s = vm.Snapshot();
        Assert.AreEqual(Packed(real, type), TernaryVmInteger.ToInt64(s.Registers[0]), context);
        Assert.AreEqual(Packed(imaginary, type), TernaryVmInteger.ToInt64(s.Registers[1]), context);
        Assert.AreEqual(0, vm.Heap.LiveCount, context);
        Assert.AreEqual(0, vm.Heap.LiveWords, context);
        Assert.AreEqual(0, s.HeapFrames, context);
        Assert.AreEqual(0, s.StackFrames, context);
        Assert.AreEqual(s.Layout.StackBase, s.StackPointer, context);
        vm.Heap.ValidateAllocationInvariants();
    }

    [TestMethod]
    public void GeneratedSourceOracleMatchesSerializedGuestWithAndWithoutLastUse()
    {
        var fixtures = ComplexArrayAcceptanceCases.All();
        Assert.HasCount(40, fixtures);
        foreach (var f in fixtures)
        foreach (bool lastUse in new[] { false, true })
        {
            var artifact = Compile(f.Compile().Validated, lastUse);
            Assert.AreEqual(6, artifact.Image.Version);
            Assert.AreEqual(f.Type == "complex" ? TernaryVmResultFormat.Complex : TernaryVmResultFormat.ComplexP,
                artifact.Image.ResultFormat, f.Name);
            var vm = Machine(artifact, profile: lastUse);
            string context = $"{f.Name}, last-use={lastUse}";
            var stop = vm.Run(4_000_000);
            if (f.Trap is not null)
            {
                Assert.AreEqual(TernaryVmStopReason.Trapped, stop, context);
                Assert.AreEqual(Enum.Parse<TernaryVmTrap>(f.Trap), vm.Trap, context);
            }
            else
            {
                Assert.AreEqual(TernaryVmStopReason.Halted, stop, context);
                Complete(vm, f.Type, f.Expected![0], f.Expected[1], context);
            }
            vm.Heap.ValidateAllocationInvariants();
            if (vm.GrowthMetrics is { } metrics)
            {
                Assert.AreEqual(0L, metrics.Requests, context);
                Assert.AreEqual(0L, metrics.Failures, context);
            }
        }
    }

    [DataRow("complex")]
    [DataRow("complexp")]
    [TestMethod]
    public void ExactTirBudgetAndLastUseUnderOnePageHeap(string type)
    {
        var snapshot = ComplexArrayAcceptanceCases.SnapshotProgram(type);
        var exact = Machine(Compile(snapshot, budget: 7));
        Assert.AreEqual(TernaryVmStopReason.Halted, exact.Run(100_000));
        Complete(exact, type, 0, 0, type);
        var shortBudget = Machine(Compile(snapshot, budget: 6));
        Assert.AreEqual(TernaryVmStopReason.Trapped, shortBudget.Run(100_000));
        Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, shortBudget.Trap);

        var p = TirParser.ParseAndValidate($$"""
            func @f() -> {{type}} { entry:
                %n: ti<27> = const 300
                %one: ti<27> = const 1
                %zero: ti<27> = const 0
                %a: buf<{{type}}> = mem.alloc.capacity %one, %n
                %old: {{type}} = mem.load %a, %zero
                %b: buf<{{type}}> = mem.alloc.capacity %one, %n
                %v: {{type}} = mem.load %b, %zero
                %out: {{type}} = cx.add %old, %v, evenrank
                ret %out
            }
            """);
        foreach (bool lastUse in new[] { false, true })
        foreach (int pages in new[] { 1, 2 })
        {
            var vm = Machine(Compile(p, lastUse), pages);
            var stop = vm.Run(100_000);
            if (pages == 1 && !lastUse)
            {
                Assert.AreEqual(TernaryVmStopReason.Trapped, stop);
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
                vm.Heap.ValidateAllocationInvariants();
            }
            else
            {
                Assert.AreEqual(TernaryVmStopReason.Halted, stop, vm.Trap.ToString());
                Complete(vm, type, 0, 0, $"{type}, heap={pages}, last-use={lastUse}");
            }
        }
    }

    [DataRow("complex", "tf<18,9>", 32)]
    [DataRow("complexp", "tf<21,6>", 33)]
    [TestMethod]
    public void CompiledCowFailureKeepsBothRootsAndRegistersUnchanged(string type, string component, int tag)
    {
        var p = TirParser.ParseAndValidate($$"""
            func @f() -> {{type}} { entry:
                %n: ti<27> = const 300
                %one: ti<27> = const 1
                %zero: ti<27> = const 0
                %a: buf<{{type}}> = mem.alloc.capacity %one, %n
                %s: buf<{{type}}> = mem.snapshot %a
                %r: {{component}} = fconst 3, 1, evenrank
                %i: {{component}} = fconst -4, 1, evenrank
                %v: {{type}} = cx.make %r, %i
                mem.store %a, %zero, %v
                %x: {{type}} = mem.load %s, %zero
                %y: {{type}} = mem.load %a, %zero
                %out: {{type}} = cx.add %x, %y, evenrank
                ret %out
            }
            """);
        foreach (bool lastUse in new[] { false, true })
        {
            var artifact = Compile(p, lastUse);
            var vm = Machine(artifact, heapPages: 1);
            var roots = new SortedDictionary<string, TritNumber>(StringComparer.Ordinal);
            bool examined = false;
            while (vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped))
            {
                Assert.IsLessThan(100_000L, vm.MachineSteps);
                if (TernaryVmInstructionCodec.Decode(artifact.Image.Words[vm.ProgramCounter], imageVersion: 6).Opcode != TernaryVmOpcode.SystemCall)
                {
                    vm.Step();
                    continue;
                }
                var before = vm.Snapshot();
                long selector = TernaryVmInteger.ToInt64(before.Registers[5]);
                if (selector is 3680 or 3690)
                {
                    vm.Step();
                    Assert.IsNull(vm.Trap);
                    roots.Add(selector == 3680 ? "a" : "s", vm.Snapshot().Registers[0]);
                    continue;
                }
                if (selector != 3683) { vm.Step(); continue; }
                Assert.HasCount(2, roots);
                string state = ExpandedVmComplexArrayIdentityDifferentialTests.State(vm.Heap, roots, tag, signedTag: true);
                vm.Step();
                var after = vm.Snapshot();
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
                Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
                Assert.AreEqual(before.StackPointer, after.StackPointer);
                Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
                CollectionAssert.AreEqual(before.Registers.Select(x => x.ToString()).ToArray(),
                    after.Registers.Select(x => x.ToString()).ToArray());
                Assert.AreEqual(state, ExpandedVmComplexArrayIdentityDifferentialTests.State(vm.Heap, roots, tag, signedTag: true));
                vm.Heap.ValidateAllocationInvariants();
                examined = true;
            }
            Assert.IsTrue(examined, "Must reach the failing compiled HIASTORE.");
            var fit = Machine(artifact, heapPages: 2);
            Assert.AreEqual(TernaryVmStopReason.Halted, fit.Run(100_000), fit.Trap.ToString());
            Complete(fit, type, 3, -4, $"{type}, last-use={lastUse}");
        }
    }
}
