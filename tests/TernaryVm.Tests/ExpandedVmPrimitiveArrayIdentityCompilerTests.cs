using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm primitive array identity compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmPrimitiveArrayIdentityCompilerTests
{
    private static readonly (string Type, string Before, string After)[] Cases =
        Enumerable.Range(1, 27)
            .Select(width => ($"ti<{width}>", width == 1 ? "-1" : "1", width == 1 ? "1" : "2"))
            .Concat([
                ("trit", "-1", "1"),
                ("bool", "true", "false"),
                ("tf<18,9>", "1.0", "2.0"),
                ("tf<21,6>", "1.0", "2.0"),
                ("char", "'A'", "'B'")
            ]).ToArray();
    /// <summary>Verifies execute behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Execute(string source, bool lastUse)
    {
        var program = TriadCompiler.CompileWithArrayIdentities(source).Validated;
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(program).Number);
        var artifact = TernaryVmBackend.Compile(program, expandedV5: true,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableStringArrayIdentities: true, enableAdaptivePush: true,
            enableStringArrayBulkMutation: true, expandedStringLastUse: lastUse);
        return new ExpandedVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableStringArrayIdentities: true, enableAdaptivePush: true,
            enableStringArrayBulkMutation: true);
    }
    /// <summary>Verifies source identity snapshot and explicit copy work for all registered primitive types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceIdentitySnapshotAndExplicitCopyWorkForAllRegisteredPrimitiveTypes()
    {
        foreach (var (type, before, after) in Cases)
        foreach (bool lastUse in new[] { false, true })
        {
            string source = $$"""
                func main() -> bool {
                    var a: [{{type}}] = [{{before}}];
                    var alias: [{{type}}] = a;
                    let saved: [{{type}}] = a;
                    alias[0] = {{after}};
                    var copied: [{{type}}] := alias;
                    copied[0] = {{before}};
                    return a[0] == {{after}} && alias[0] == {{after}} &&
                        saved[0] == {{before}} && copied[0] == {{before}};
                }
                """;
            var vm = Execute(source, lastUse);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100_000), $"{type}, last-use={lastUse}: {vm.Trap}");
            Assert.AreEqual(1, ToInt64(vm.Snapshot().Registers[0]), type);
            Assert.AreEqual(0, vm.Heap.LiveCount, type);
            Assert.AreEqual(0, vm.Heap.LiveWords, type);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies typed guest services check expected tag and string calls ignore r4 behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedGuestServicesCheckExpectedTagAndStringCallsIgnoreR4()
    {
        const string prefix = "LI r0, 1\nLI r2, 2\nLI r3, 29\nLI r5, 3680\nSYS 13\n";
        const string suffix = "LI r5, 3681\nSYS 13\nHALT";
        var valid = Run(prefix + "LI r4, 29\n" + suffix);
        Assert.AreEqual(TernaryVmStopReason.Halted, valid.Run(20), $"{valid.Trap}");
        Assert.AreEqual(1, ToInt64(valid.Snapshot().Registers[2]));
        Assert.AreEqual(2, ToInt64(valid.Snapshot().Registers[3]));
        Assert.AreEqual(29, ToInt64(valid.Snapshot().Registers[4]));

        var mismatch = Run(prefix + "LI r4, 28\n" + suffix);
        Assert.AreEqual(TernaryVmStopReason.Trapped, mismatch.Run(20));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, mismatch.Trap);
        Assert.AreEqual(28, ToInt64(mismatch.Snapshot().Registers[4]));

        var stringCall = Run("LI r0, 1\nLI r2, 2\nLI r3, 82\nLI r5, 3680\nSYS 13\n" +
            "LI r4, 99\nLI r5, 3681\nSYS 13\nHALT");
        Assert.AreEqual(TernaryVmStopReason.Halted, stringCall.Run(20), $"{stringCall.Trap}");
        Assert.AreEqual(1, ToInt64(stringCall.Snapshot().Registers[2]));
        Assert.AreEqual(2, ToInt64(stringCall.Snapshot().Registers[3]));
        Assert.AreEqual(99, ToInt64(stringCall.Snapshot().Registers[4]));
    }
    /// <summary>Verifies typed guest reserve uses r4 and reports updated primitive capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedGuestReserveUsesR4AndReportsUpdatedPrimitiveCapacity()
    {
        var reserved = Run("LI r0, 1\nLI r2, 1\nLI r3, 12\nLI r5, 3680\nSYS 13\n" +
            "LI r2, 4\nLI r4, 12\nLI r5, 3686\nSYS 13\n" +
            "LI r4, 12\nLI r5, 3681\nSYS 13\nHALT", profileGrowth: true);
        Assert.AreEqual(TernaryVmStopReason.Halted, reserved.Run(30), $"{reserved.Trap}");
        Assert.AreEqual(1, ToInt64(reserved.Snapshot().Registers[2]));
        Assert.AreEqual(4, ToInt64(reserved.Snapshot().Registers[3]));
        Assert.AreEqual(0, reserved.GrowthMetrics!.Requests);
        Assert.AreEqual(0, reserved.GrowthMetrics.Failures);

        var mismatch = Run("LI r0, 1\nLI r2, 1\nLI r3, 12\nLI r5, 3680\nSYS 13\n" +
            "LI r2, 4\nLI r4, 13\nLI r5, 3686\nSYS 13");
        Assert.AreEqual(TernaryVmStopReason.Trapped, mismatch.Run(20));
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, mismatch.Trap);
    }
    /// <summary>Verifies typed guest mutations slice and concat work for all registered primitive types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedGuestMutationsSliceAndConcatWorkForAllRegisteredPrimitiveTypes()
    {
        foreach (var (type, before, after) in Cases)
        {
            string source = $$"""
            func main() -> bool {
                var a: [{{type}}] = [{{before}}];
                var alias: [{{type}}] = a;
                let saved: [{{type}}] = a;
                alias.push({{after}});
                alias.push(alias);
                var suffix: [{{type}}] = alias.pop(2);
                var sliced: [{{type}}] = alias.slice(0, 2);
                var joined: [{{type}}] = sliced + suffix;
                var copied: [{{type}}] := joined;
                copied[0] = {{after}};
                var popped: {{type}} = alias.pop();
                return a[0] == {{before}} && alias[0] == {{before}} &&
                    saved[0] == {{before}} && suffix[0] == {{before}} &&
                    suffix[1] == {{after}} && sliced[1] == {{after}} &&
                    joined[0] == {{before}} && joined[3] == {{after}} &&
                    copied[0] == {{after}} && popped == {{after}};
            }
            """;
            var vm = Execute(source, lastUse: true);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100_000), $"{type}: {vm.Trap}");
            Assert.AreEqual(1, ToInt64(vm.Snapshot().Registers[0]), type);
            Assert.AreEqual(0, vm.Heap.LiveCount, type);
            Assert.AreEqual(0, vm.Heap.LiveWords, type);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="assembly">The assembly the scenario value supplied by this test or contract helper.</param>
    /// <param name="profileGrowth">The profile growth the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Run(string assembly, bool profileGrowth = false)
    {
        var image = new TernaryVmImage(new TernaryVmAssembler().Assemble(assembly).Words, version: 5);
        return new ExpandedVmMachine(image, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableStringArrayIdentities: true,
            enableAdaptivePush: true, enableStringArrayBulkMutation: true, profileGrowth: profileGrowth);
    }
}
