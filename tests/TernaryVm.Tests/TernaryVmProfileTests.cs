using Triad.TernaryAlu;
using Triad.Language;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm profile behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmProfileTests
{
    /// <summary>Verifies branches and suspended runs have exact cumulative counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void BranchesAndSuspendedRunsHaveExactCumulativeCounts()
    {
        var image = new TernaryVmAssembler().Assemble("""
            LI r0, 2
            loop:
            ADDI r0, r0, -1
            BRP r0, loop
            BRZ r0, done
            LI r0, 99
            done:
            BR finish
            finish:
            HALT
            """);
        var vm = new TernaryVmMachine(image, enableProfiling: true);
        var first = vm.Run(3);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, first.StopReason);
        var before = vm.Profile!;
        Assert.AreEqual(3L, before.MachineSteps);
        Assert.AreEqual(1L, before.BranchTaken);
        var final = vm.Run(100);
        var p = vm.Profile!;
        Assert.AreEqual(TernaryVmStopReason.Halted, final.StopReason);
        Assert.AreEqual(8L, p.MachineSteps);
        Assert.AreEqual(2L, p.Opcodes[TernaryVmOpcode.AddImmediate]);
        Assert.AreEqual(2L, p.Opcodes[TernaryVmOpcode.BranchPositive]);
        Assert.AreEqual(3L, p.BranchTaken);
        Assert.AreEqual(1L, p.BranchNotTaken);
        Assert.AreEqual(p.MachineSteps, p.Opcodes.Values.Sum() + p.FetchFaults + p.DecodeFaults);
        Assert.AreEqual(1L, before.Opcodes[TernaryVmOpcode.AddImmediate]);
        vm.Step();
        Assert.AreEqual(8L, vm.Profile!.MachineSteps);
        var plain = new TernaryVmMachine(image);
        var expected = plain.Run(100);
        Assert.IsNull(plain.Profile);
        Assert.AreEqual(expected.Snapshot.MachineSteps, final.Snapshot.MachineSteps);
        CollectionAssert.AreEqual(expected.Snapshot.Registers.ToArray(), final.Snapshot.Registers.ToArray());
    }
    /// <summary>Verifies compact services and guest fields count separately behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactServicesAndGuestFieldsCountSeparately()
    {
        var image = new TernaryVmAssembler().Assemble("""
            ADJSP -16
            LI r0, 4080
            LI r5, 2202
            SYS 13
            LI r0, 4
            LI r5, 2196
            SYS 13
            TEXTRACT r2, r0, 0, 8
            TEXTRACT r4, r0, 8, 19
            TINSERT r0, r2, 0, 8
            TINSERT r0, r4, 8, 19
            LI r5, 2198
            SYS 13
            ADJSP 16
            HALT
            """);
        var vm = new TernaryVmMachine(image, enableProfiling: true);
        var result = vm.Run(100);
        var p = vm.Profile!;
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(15L, p.MachineSteps);
        Assert.AreEqual(3L, p.SystemCalls[13]);
        foreach (long selector in new long[] { 2202, 2196, 2198 })
            Assert.AreEqual(1L, p.ExtendedSelectors[selector]);
        Assert.AreEqual(1L, p.HandlePacks);
        Assert.AreEqual(1L, p.HandleUnpacks);
        Assert.AreEqual(2L, p.FieldFunctions[TernaryVmFieldFunction.Extract]);
        Assert.AreEqual(2L, p.FieldFunctions[TernaryVmFieldFunction.Insert]);
        Assert.AreEqual(27L, p.Work.GuestExtractTrits);
        Assert.AreEqual(27L, p.Work.GuestInsertTrits);
        Assert.AreEqual(27L, p.Work.HandlePackTrits);
        Assert.AreEqual(27L, p.Work.HandleUnpackTrits);
        Assert.AreEqual(4L, p.Work.InitializationWords);
        Assert.AreEqual(4L, p.Work.ReclamationWords);
        Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(p.Opcodes[TernaryVmOpcode.SystemCall], p.SystemCalls.Values.Sum());
        Assert.AreEqual(p.Opcodes[TernaryVmOpcode.Field], p.FieldFunctions.Values.Sum());
        Assert.AreEqual(p.MachineSteps, p.Opcodes.Values.Sum());
    }
    /// <summary>Verifies decode faults and failed services are counted as attempts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DecodeFaultsAndFailedServicesAreCountedAsAttempts()
    {
        var invalid = new TernaryVmImage([TritNumber.Parse("---" + new string('0', 24))]);
        var vm = new TernaryVmMachine(invalid, enableProfiling: true);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1).StopReason);
        Assert.AreEqual(1L, vm.Profile!.DecodeFaults);
        Assert.HasCount(0, vm.Profile!.Opcodes);
        var service = new TernaryVmAssembler().Assemble("LI r5, 999\nSYS 13\nHALT", 2);
        vm = new TernaryVmMachine(service, enableProfiling: true);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10).StopReason);
        Assert.AreEqual(1L, vm.Profile!.ExtendedSelectors[999]);
        Assert.AreEqual(1L, vm.Profile!.SystemCalls[13]);
        Assert.AreEqual(2L, vm.Profile!.MachineSteps);
    }
    /// <summary>Verifies float functions and failed fetch reconcile with steps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatFunctionsAndFailedFetchReconcileWithSteps()
    {
        var image = new TernaryVmAssembler().Assemble("LI r1, 1\nITOF r0, r1, EvenRank\nHALT", 2);
        var vm = new TernaryVmMachine(image, enableProfiling: true);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10).StopReason);
        Assert.AreEqual(1L, vm.Profile!.FloatFunctions[TernaryVmFloatFunction.FromInteger]);
        var fallthrough = new TernaryVmAssembler().Assemble("LI r0, 1");
        vm = new TernaryVmMachine(fallthrough, enableProfiling: true);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10).StopReason);
        Assert.AreEqual(1L, vm.Profile!.FetchFaults);
        Assert.AreEqual(2L, vm.Profile!.MachineSteps);
    }
    /// <summary>Verifies profile does not change compiled text output memory or heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProfileDoesNotChangeCompiledTextOutputMemoryOrHeap()
    {
        var program = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let a: string = "abc";
                let b: string = a + a;
                print(b);
                return 7;
            }
            """).Validated;
        foreach (var artifact in new[] {
            TernaryVmBackend.Compile(program, reuseReferenceSlots: true),
            TernaryVmBackend.Compile(program, compactBuffer: true) })
        {
            using var plainOutput = new StringWriter();
            using var profiledOutput = new StringWriter();
            var plain = new TernaryVmMachine(artifact.Image, output: plainOutput);
            var profiled = new TernaryVmMachine(artifact.Image, output: profiledOutput, enableProfiling: true);
            var expected = plain.Run(10000);
            var actual = profiled.Run(10000);
            Assert.AreEqual(TernaryVmStopReason.Halted, actual.StopReason);
            Assert.AreEqual(expected.StopReason, actual.StopReason);
            Assert.AreEqual(expected.Result, actual.Result);
            Assert.AreEqual(expected.StepsExecuted, actual.StepsExecuted);
            Assert.AreEqual(expected.AluMetrics, actual.AluMetrics);
            Assert.AreEqual(expected.FloatMetrics, actual.FloatMetrics);
            Assert.AreEqual(plainOutput.ToString(), profiledOutput.ToString());
            Assert.AreEqual(plain.ManagedHeapDiagnostics, profiled.ManagedHeapDiagnostics);
            CollectionAssert.AreEqual(plain.Snapshot(true).Memory.ToArray(), profiled.Snapshot(true).Memory.ToArray());
            CollectionAssert.AreEqual(expected.Snapshot.Registers.ToArray(), actual.Snapshot.Registers.ToArray());
            var p = profiled.Profile!;
            Assert.AreEqual(p.MachineSteps, p.Opcodes.Values.Sum());
            Assert.AreEqual(p.SystemCalls[13], p.ExtendedSelectors.Values.Sum());
        }
    }
    /// <summary>Verifies cli accepts profile in either order and rejects duplicate flags behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CliAcceptsProfileInEitherOrderAndRejectsDuplicateFlags()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, TernaryVmImageCodec.Serialize(new TernaryVmAssembler().Assemble("HALT")));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", path, "--profile"]));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", path, "--profile", "--max-steps", "10"]));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", path, "--max-steps", "10", "--profile"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["run", path, "--profile", "--profile"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["run", path, "--profile", "--max-steps"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["run", path, "--max-steps", "10", "--max-steps", "20"]));
        }
        finally { File.Delete(path); }
    }

}
