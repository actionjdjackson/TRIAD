using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmManagedStringArraySnapshotCompilerTests
{
    private static TernaryVmArtifact Compile(ValidatedProgram p, bool identities, bool lastUse = false) =>
        TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: identities,
            enableAdaptivePush: true, enableStringArrayBulkMutation: true, expandedStringLastUse: lastUse);
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, bool identities, bool profile = false) =>
        new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            profileGrowth: profile, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableStringArrayIdentities: identities,
            enableAdaptivePush: true, enableStringArrayBulkMutation: true);
    private static void Reclaimed(ExpandedVmMachine vm)
    {
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        vm.Heap.ValidateAllocationInvariants();
    }

    private static void Match(ValidatedProgram p, bool identities, bool lastUse, bool profile = false)
    {
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
        var vm = Machine(Compile(p, identities, lastUse), identities, profile);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000), $"Trap: {vm.Trap}");
        Assert.AreEqual(1L, ToInt64(vm.Snapshot().Registers[0]));
        Reclaimed(vm);
    }

    [TestMethod]
    public void SnapshotCompilerAssignmentMatrixMatchesIndependentExpectations()
    {
        foreach (bool sourceMutable in new[] { false, true })
        foreach (bool destinationMutable in new[] { false, true })
        foreach (string op in new[] { "=", "~=", ":=", "::=" })
        foreach (bool writeSource in new[] { false, true })
        {
            string sourceDecl = sourceMutable ? "var" : "let";
            string destinationDecl = destinationMutable ? "var" : "let";
            bool alias = sourceMutable && destinationMutable && op == "=";
            bool writerMutable = writeSource ? sourceMutable : destinationMutable;
            string writer = writeSource ? "a" : "b";
            string expectedA = writeSource || alias ? "B" : "A";
            string expectedB = !writeSource || alias ? "B" : "A";
            string source = $$"""
                func main() -> bool {
                    {{sourceDecl}} a: [string] = ["A"];
                    {{destinationDecl}} b: [string] {{op}} a;
                    {{writer}}[0] = "B";
                    return a[0] == "{{expectedA}}" && b[0] == "{{expectedB}}";
                }
                """;
            if (!writerMutable)
            {
                Assert.ThrowsExactly<TriadException>(() => TriadCompiler.CompileWithStringArrayIdentities(source));
                continue;
            }
            var c = TriadCompiler.CompileWithStringArrayIdentities(source);
            var p = TirParser.ParseAndValidate(c.TirText);
            bool snapshot = op == "~=" || op == "=" && !alias;
            Assert.AreEqual(snapshot ? 1 : 0,
                c.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<BufferSnapshotOp>().Count());
            foreach (bool identities in new[] { false, true })
            foreach (bool lastUse in new[] { false, true })
                Match(p, identities, lastUse);
        }
    }

    [TestMethod]
    public void SnapshotCompilerAliasesSurviveGrowthLoopRebindingAndBulkMutation()
    {
        var c = TriadCompiler.CompileWithStringArrayIdentities("""
            func main() -> bool {
                var a: [string] = ["A"];
                var b: [string] = a;
                let saved: [string] = a;
                var i: ti<12> = 0;
                while i < 2 {
                    b.push("B");
                    i = i + 1;
                }
                b.push(a);
                var suffix: [string] = a.pop(3);
                let removed: string = b.pop();
                b ~= b;
                b[0] = "C";
                var copy: [string] := a;
                var deep: [string] ::= a;
                copy[0] = "D";
                deep[0] = "E";
                return a[0] == "A" && a[1] == "B" && b[0] == "C" &&
                    saved[0] == "A" && removed == "B" &&
                    suffix[0] == "A" && suffix[1] == "B" && suffix[2] == "B" &&
                    copy[0] == "D" && deep[0] == "E";
            }
            """);
        foreach (bool identities in new[] { false, true })
        foreach (bool lastUse in new[] { false, true })
        foreach (bool profile in new[] { false, true })
            Match(c.Validated, identities, lastUse, profile);
        var artifact = Compile(c.Validated, true);
        foreach (int selector in new[] { 3680, 3682, 3683, 3685, 3687, 3688, 3689, 3690, 3691, 3692, 3663 })
            StringAssert.Contains(artifact.Assembly, $"LI r5, {selector}");
        Assert.IsFalse(Compile(c.Validated, false).Assembly.Contains("LI r5, 3690", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SnapshotCompilerEmitsSeparateIdentityWithSharedBackingBeforeMutation()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> void {
            entry:
                %n: ti<12> = const 100
                %a: buf<string> = mem.alloc %n
                %b: buf<string> = mem.snapshot %a
                ret
            }
            """);
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        var artifact = Compile(p, true);
        var mismatch = Machine(artifact, false);
        Assert.AreEqual(TernaryVmStopReason.Trapped, mismatch.Run(100000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, mismatch.Trap);
        Assert.AreEqual(0, mismatch.Heap.LiveCount);
        var vm = Machine(artifact, true);
        for (int i = 0; i < 10000 && ToInt64(vm.Snapshot().Registers[5]) != 3690; i++)
            vm.Step();
        var before = vm.Snapshot().Registers;
        Assert.AreEqual(3690L, ToInt64(before[5]));
        var a = ExpandedVmHandle.Unpack(before[0]);
        Assert.AreEqual(106, vm.Heap.LiveWords);
        vm.Step();
        Assert.IsNull(vm.Trap);
        var b = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
        Assert.AreNotEqual(a, b);
        var storage = vm.Heap.Read(a, 1);
        Assert.AreEqual(storage, vm.Heap.Read(b, 1));
        Assert.AreEqual(2L, ToInt64(vm.Heap.Read(ExpandedVmHandle.Unpack(storage), 0)));
        Assert.AreEqual(108, vm.Heap.LiveWords);
        vm.Heap.ValidateAllocationInvariants();
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
        Reclaimed(vm);
    }

    [TestMethod]
    public void SnapshotCompilerFunctionBoundariesStillCopy()
    {
        var p = TriadCompiler.CompileWithStringArrayIdentities("""
            func changed(items: [string]) -> [string] {
                var local: [string] = items;
                local[0] = "C";
                return local;
            }
            func main() -> bool {
                var a: [string] = ["A", "B"];
                var b: [string] = a;
                var c: [string] = changed(b);
                b[1] = "D";
                return a[0] == "A" && a[1] == "D" && c[0] == "C" && c[1] == "B";
            }
            """).Validated;
        foreach (bool lastUse in new[] { false, true })
            Match(p, true, lastUse);
    }
}
