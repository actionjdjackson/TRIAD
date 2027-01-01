using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmCompilerTests
{
    /// <summary>Verifies range loops agree with interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("var s: ti<12> = 0; for n in 1...24 { s += n; } return s;",300)]
    [DataRow("var s: ti<12> = 0; for n in 1..<24 { s += n; } return s;",276)]
    [DataRow("var s: ti<12> = 0; let hi: ti<1> = 1; for n in -1...hi { s++; continue; } return s;",3)]
    [DataRow("var s: ti<12> = 0; for n in 3...1 { s++; } for n in 3..<3 { s++; } return s;",0)]
    [DataRow("var s: ti<12> = 0; for n in 1...4 { if n == 2 { continue } s += n; if n == 3 { break } } return s;",4)]
    public void RangeLoopsAgreeWithInterpreter(string source,int expected)
    {
        var p=TriadCompiler.Compile(source).Validated;
        Assert.AreEqual(new BigInteger(expected),new TirInterpreter().Run(p).Number);
        Compare(p);
    }
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="legacy">The legacy the scenario value supplied by this test or contract helper.</param>
    
    private static void Compare(ValidatedProgram program, long budget = 1000, bool legacy = true)
    {
        TirValue? expected = null;
        TernaryVmTrap? trap = null;
        try { expected = new TirInterpreter().Run(program, budget); }
        catch (OverflowException) { trap = TernaryVmTrap.ArithmeticOverflow; }
        catch (DivideByZeroException) { trap = TernaryVmTrap.DivideByZero; }
        catch (ExecutionLimitExceededException) { trap = TernaryVmTrap.TirInstructionLimit; }
        var artifact = TernaryVmBackend.Compile(program, budget, expandedV5: true);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        Assert.AreEqual(5, image.Version);
        var machine = new ExpandedVmMachine(image);
        var stop = machine.Run(200_000);
        var snapshot = machine.Snapshot();
        Assert.AreEqual(trap, snapshot.Trap);
        Assert.AreEqual(trap is null ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, stop);
        Assert.IsNull(snapshot.UnsupportedOpcode);
        Assert.IsNull(snapshot.AccessFault);
        if (trap is null)
        {
            Assert.AreEqual(expected!.Value.Type == TirType.Void ? BigInteger.Zero : expected.Value.Number,
                new BigInteger(TernaryVmInteger.ToInt64(snapshot.Registers[0])));
            Assert.AreEqual(snapshot.Layout.StackBase, snapshot.StackPointer);
            Assert.AreEqual(0, snapshot.StackFrames);
        }
        if (legacy)
        {
            var old = TernaryVmBackend.Compile(program, budget);
            Assert.AreEqual(old.Assembly, artifact.Assembly);
            var result = new TernaryVmMachine(old.Image).Run(200_000);
            Assert.AreEqual(stop, result.StopReason);
            Assert.AreEqual(trap, result.Snapshot.Trap);
            if (trap is null) Assert.AreEqual(TernaryVmInteger.ToInt64(result.Result), TernaryVmInteger.ToInt64(snapshot.Registers[0]));
        }
    }
    /// <summary>Verifies source and scalar traps match both references behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceAndScalarTrapsMatchBothReferences()
    {
        foreach (string source in new[] {
            "func main() -> ti<12> { var s: ti<12> = 0; for (var i: ti<12> = 1; i <= 10; i++) { s += i; } return s; }",
            "func main() -> bool { return false && (1 / 0 == 0); }",
            "func main() -> void { return; }" })
            Compare(TriadCompiler.Compile(source).Validated);
        foreach (int condition in new[] { -1, 0, 1 })
            Compare(TriadCompiler.Compile($"func main() -> ti<12> {{ let c: trit = {condition}; var r: ti<12> = 0; if c {{ -=> r = -7; 0=> r = 11; +=> r = 23; }} return r; }}").Validated);
        Compare(TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %a: ti<27> = const -3812798742493 ret %a }"));
        var overflow = TirParser.ParseAndValidate("func @f() -> ti<2> { entry: %a: ti<2> = const 4 %b: ti<2> = const 1 %r: ti<2> = tadd.checked %a,%b ret %r }");
        foreach (int budget in new[] { 1, 2, 3, 4 }) Compare(overflow, budget);
    }
    /// <summary>Verifies expanded image and frame exceed legacy limit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExpandedImageAndFrameExceedLegacyLimit()
    {
        string defs = string.Join(" ", Enumerable.Range(0, 4100).Select(i => $"%a{i}: ti<2> = const 0"));
        var p = TirParser.ParseAndValidate($"func @f() -> ti<2> {{ entry: {defs} ret %a0 }}");
        var artifact = TernaryVmBackend.Compile(p, expandedV5: true);
        Assert.IsGreaterThan(4096, artifact.StackWords);
        Assert.IsGreaterThan(4096, artifact.Image.Words.Count);
        Compare(p, 5000, legacy: false);
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
    }
    /// <summary>Verifies rotation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="visits">The visits the scenario value supplied by this test or contract helper.</param>
    /// <param name="observed">The observed the scenario value supplied by this test or contract helper.</param>
    /// <param name="reverse">The reverse the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Rotation(int count, int visits, int observed, bool reverse)
    {
        string defs = string.Join(" ", Enumerable.Range(0,count).Select(i=>$"%v{i}: ti<12> = const {i+1}"));
        string args = string.Join(",", Enumerable.Range(0,count).Select(i=>$"%v{i}"));
        string pars = string.Join(",", Enumerable.Range(0,count).Select(i=>$"%p{i}: ti<12>"));
        string rotated = string.Join(",", Enumerable.Range(0,count).Select(i=>$"%p{(i+(reverse ? count-1 : 1))%count}"));
        return TirParser.ParseAndValidate($"func @f() -> ti<12> {{ entry: {defs} %n: ti<12> = const {visits} %one: ti<12> = const 1 %zero: ti<12> = const 0 br loop({args},%n) loop({pars},%left: ti<12>): %c: trit = tcmp3 %left,%zero switch3 %c,done,done,body body: %next: ti<12> = tsub.checked %left,%one br loop({rotated},%next) done: br result(%p{observed},%p{observed}) result(%a: ti<12>,%b: ti<12>): %sum: ti<12> = tadd.checked %a,%b ret %sum }}");
    }
    /// <summary>Verifies cyclic backedges preserve every home and duplicate arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CyclicBackedgesPreserveEveryHomeAndDuplicateArguments()
    {
        foreach (int count in new[] { 2, 3, 20 })
        foreach (int visits in new[] { 0, 1, count, count+3 })
        foreach (bool reverse in new[] { false, true })
        foreach (int observed in Enumerable.Range(0,count))
        {
            var p = Rotation(count, visits, observed, reverse);
            int shift = visits % count;
            int expected = 2 * (1 + (observed + (reverse ? count-shift : shift)) % count);
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(p, 1000).Number);
            Compare(p);
        }
    }
    /// <summary>Verifies multi page spill frame survives instruction budget resumption behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MultiPageSpillFrameSurvivesInstructionBudgetResumption()
    {
        const int count = 400;
        var p = Rotation(count, 3, count-2, false);
        var artifact = TernaryVmBackend.Compile(p, expandedV5: true);
        Assert.IsGreaterThan(ExpandedVmMemoryProfile.PageWords, artifact.StackWords);
        StringAssert.Contains(artifact.Assembly, "STSP");
        StringAssert.Contains(artifact.Assembly, "LDSP");
        Compare(p, legacy: false);
        var machine = new ExpandedVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)));
        int peak = 0;
        TernaryVmStopReason stop = TernaryVmStopReason.VmInstructionLimit;
        for (int i = 0; i < 2000 && stop == TernaryVmStopReason.VmInstructionLimit; i++)
        {
            stop = machine.Run(100);
            var snapshot = machine.Snapshot();
            peak = Math.Max(peak, snapshot.StackFrames);
            Assert.IsNull(snapshot.AccessFault);
            Assert.IsNull(snapshot.Trap);
        }
        Assert.AreEqual(TernaryVmStopReason.Halted, stop);
        Assert.IsGreaterThan(1, peak);
        var final = machine.Snapshot();
        Assert.AreEqual(4L, TernaryVmInteger.ToInt64(final.Registers[0]));
        Assert.AreEqual(final.Layout.StackBase, final.StackPointer);
        Assert.AreEqual(0, final.StackFrames);
        Assert.AreEqual(0, final.StackPages);
    }
    /// <summary>Verifies compiled spills at exact physical capacity and one frame short behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompiledSpillsAtExactPhysicalCapacityAndOneFrameShort()
    {
        const int page = ExpandedVmMemoryProfile.PageWords;
        const int frames = ExpandedVmMemoryProfile.FrameCount;
        var program = Rotation(400, 3, 398, false);
        var artifact = TernaryVmBackend.Compile(program, expandedV5: true);
        var baseline = new ExpandedVmMachine(artifact.Image);
        int peak = 0;
        for (int i = 0; i < 2000 && baseline.State != TernaryVmState.Halted; i++)
        {
            baseline.Run(100);
            var snapshot = baseline.Snapshot();
            Assert.IsNull(snapshot.Trap);
            peak = Math.Max(peak, snapshot.StackFrames);
        }
        Assert.AreEqual(TernaryVmState.Halted, baseline.State);
        Assert.IsGreaterThan(1, peak);
        long expected = (long)new TirInterpreter().Run(program, 1000).Number;
        Assert.AreEqual(expected, TernaryVmInteger.ToInt64(baseline.Snapshot().Registers[0]));

        // Unreachable HALT padding consumes image frames without changing the compiled code.
        TernaryVmImage Padded(int imageFrames)
        {
            int words = imageFrames * page;
            Assert.IsGreaterThanOrEqualTo(artifact.Image.Words.Count, words);
            var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
            return new TernaryVmImage(artifact.Image.Words.Concat(
                Enumerable.Repeat(halt, words - artifact.Image.Words.Count)),
                artifact.Image.EntryPoint, 5);
        }

        var exact = new ExpandedVmMachine(Padded(frames - peak));
        int minimumFree = frames;
        for (int i = 0; i < 2000 && exact.State != TernaryVmState.Halted; i++)
        {
            exact.Run(100);
            var snapshot = exact.Snapshot();
            Assert.IsNull(snapshot.Trap);
            Assert.AreEqual(frames, snapshot.ImageFrames + snapshot.StackFrames + snapshot.HeapFrames + snapshot.FreeFrames);
            minimumFree = Math.Min(minimumFree, snapshot.FreeFrames);
        }
        Assert.AreEqual(TernaryVmState.Halted, exact.State);
        Assert.AreEqual(0, minimumFree);
        var done = exact.Snapshot();
        Assert.AreEqual(expected, TernaryVmInteger.ToInt64(done.Registers[0]));
        Assert.AreEqual(peak, done.FreeFrames);
        Assert.AreEqual(done.Layout.StackBase, done.StackPointer);
        Assert.AreEqual(0, done.StackPages);
        Assert.AreEqual(0, done.StackFrames);

        var shortVm = new ExpandedVmMachine(Padded(frames - peak + 1));
        for (int i = 0; i < 200_000; i++)
        {
            var before = shortVm.Snapshot();
            shortVm.Step();
            if (shortVm.State != TernaryVmState.Trapped) continue;
            var after = shortVm.Snapshot();
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, after.Trap);
            Assert.AreEqual(ExpandedVmAccessFailure.FrameExhaustion, after.AccessFault?.Reason);
            Assert.AreEqual(0, before.FreeFrames);
            Assert.AreEqual(before.FreeFrames, after.FreeFrames);
            Assert.AreEqual(before.StackFrames, after.StackFrames);
            Assert.AreEqual(before.StackPages, after.StackPages);
            Assert.AreEqual(before.StackPointer, after.StackPointer);
            Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
            Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
            Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
            CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
            shortVm.Step();
            Assert.AreEqual(after.MachineSteps, shortVm.MachineSteps);
            break;
        }
        Assert.AreEqual(TernaryVmState.Trapped, shortVm.State);
        Assert.AreEqual(peak, exact.Snapshot().FreeFrames);
        Assert.AreEqual(expected, TernaryVmInteger.ToInt64(exact.Snapshot().Registers[0]));
    }
    /// <summary>Verifies compiled frame beyond stack window traps before mapping behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompiledFrameBeyondStackWindowTrapsBeforeMapping()
    {
        var artifact = TernaryVmBackend.Compile(Rotation(400, 3, 398, false), expandedV5: true);
        const int page = ExpandedVmMemoryProfile.PageWords;
        Assert.IsGreaterThan(page, artifact.StackWords);
        var vm = new ExpandedVmMachine(artifact.Image, stackLimit: ExpandedVmMemoryProfile.LogicalWords - page);
        var before = vm.Snapshot();
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100));
        var after = vm.Snapshot();
        Assert.AreEqual(TernaryVmTrap.StackBounds, after.Trap);
        Assert.AreEqual(ExpandedVmAccessFailure.StackBounds, after.AccessFault?.Reason);
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(0, after.StackPages);
        Assert.AreEqual(0, after.StackFrames);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
    }
    /// <summary>Verifies unsupported types operations and profiles are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedTypesOperationsAndProfilesAreRejected()
    {
        foreach (string body in new[] {
            "func @f() -> ti<28> { entry: %a: ti<28> = const 0 ret %a }",
            "func @f() -> ti<2> { entry: %a: ti<2> = const 1 %b: buf<ti<28>> = mem.alloc %a ret %a }",
            "func @f() -> trit { entry: %a: ti<2> = const 1 %r: trit = tcmp.band %a,%a,%a ret %r }" })
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(TirParser.ParseAndValidate(body), expandedV5: true));
        var scalar = TirParser.ParseAndValidate("func @f() -> ti<2> { entry: %a: ti<2> = const 2 ret %a }");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(scalar, managedMemory: true, expandedV5: true));
        Assert.AreEqual(1, TernaryVmBackend.Compile(scalar).Image.Version);
    }
}
