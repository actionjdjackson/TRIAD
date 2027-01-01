using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array snapshot compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArraySnapshotCompilerTests
{
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="identities">The identities the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmArtifact Compile(ValidatedProgram p, bool identities, bool lastUse = false) =>
        TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: identities,
            enableAdaptivePush: true, enableStringArrayBulkMutation: true, expandedStringLastUse: lastUse);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <param name="identities">The identities the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, bool identities, bool profile = false) =>
        new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            profileGrowth: profile, enableStringServices: true, enableStringOwnership: true,
            enableStringArrays: true, enableStringArrayIdentities: identities,
            enableAdaptivePush: true, enableStringArrayBulkMutation: true);
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
        private static void Reclaimed(ExpandedVmMachine vm)
    {
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="identities">The identities the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    private static void Match(ValidatedProgram p, bool identities, bool lastUse, bool profile = false)
    {
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
        var vm = Machine(Compile(p, identities, lastUse), identities, profile);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000), $"Trap: {vm.Trap}");
        Assert.AreEqual(1L, ToInt64(vm.Snapshot().Registers[0]));
        Reclaimed(vm);
    }
    /// <summary>Verifies snapshot compiler assignment matrix matches independent expectations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies snapshot compiler aliases survive growth loop rebinding and bulk mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies snapshot compiler emits separate identity with shared backing before mutation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies snapshot compiler function boundaries still copy behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies nested mutation follows the captured identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedMutationFollowsTheCapturedIdentity()
    {
        foreach (string source in new[] {
            """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                var b: [string] = a;
                let saved: [string] ~= a;
                a[0] = b.pop();
                return a[0] == "B" && b[0] == "B" && saved[0] == "A" && saved[1] == "B";
            }
            """,
            """
            func index(items: [string]) -> ti<12> { return 1; }
            func main() -> bool {
                var a: [string] = ["A"];
                var b: [string] = a;
                let saved: [string] = a;
                let read: string = a[index(b.push("B"))];
                return read == "B" && b[1] == "B" && saved[0] == "A";
            }
            """,
            """
            func index(items: [string]) -> ti<12> { return 0; }
            func main() -> bool {
                var a: [string] = ["A", "B"];
                var b: [string] = a;
                a[index(b.push("C"))] = b.pop();
                return a[0] == "C" && b[1] == "B";
            }
            """,
            """
            func main() -> bool {
                var a: [string] = ["A", "B", "C"];
                var b: [string] = a;
                let saved: [string] = b;
                let sign: trit = 0;
                a[0] = sign : "X" : b.pop(1)[0] : "Y";
                return a[0] == "C" && b[1] == "B" && saved[0] == "A" && saved[2] == "C";
            }
            """,
            """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                var b: [string] ~= a;
                a[0] = b.pop();
                return a[0] == "B" && a[1] == "B" && b[0] == "A";
            }
            """
        })
        {
            var p = TriadCompiler.CompileWithStringArrayIdentities(source).Validated;
            foreach (bool identities in new[] { false, true })
            foreach (bool lastUse in new[] { false, true })
            foreach (bool profile in new[] { false, true })
                Match(p, identities, lastUse, profile);
        }
    }
    /// <summary>Verifies nested mutation trap preserves completed pop behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedMutationTrapPreservesCompletedPop()
    {
        var p = TriadCompiler.CompileWithStringArrayIdentities("""
            func main() -> bool {
                var a: [string] = ["A", "B"];
                var b: [string] = a;
                let saved: [string] = a;
                a[1] = b.pop();
                return saved[1] == "B";
            }
            """).Validated;
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        foreach (bool lastUse in new[] { false, true })
        foreach (bool profile in new[] { false, true })
        {
            var vm = Machine(Compile(p, true, lastUse), true, profile);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            // Inspect the failed HIASTORE inputs before any cleanup.
            var r = vm.Snapshot().Registers;
            Assert.AreEqual(3683L, ToInt64(r[5]));
            Assert.AreEqual(1L, ToInt64(r[2]));
            Assert.IsNull(vm.Heap.ArrayIdentitySize(r[0], out int length, out _));
            Assert.AreEqual(1, length);
            Assert.IsNull(vm.Heap.StringAt(r[3], 0, out int popped));
            Assert.AreEqual((int)'B', popped);
            Assert.IsNull(vm.Heap.LoadArrayIdentity(r[0], 0, out var remaining));
            Assert.IsNull(vm.Heap.StringAt(remaining, 0, out int first));
            Assert.AreEqual((int)'A', first);
            Assert.IsNull(vm.Heap.StringReference(remaining, -1));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies identity slice concat compiler matches eager control and reclaims behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentitySliceConcatCompilerMatchesEagerControlAndReclaims()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %z: ti<12> = const 0
                %one: ti<12> = const 1
                %two: ti<12> = const 2
                %a: buf<string> = mem.alloc %two
                %x: string = text.const "x"
                %y: string = text.const "yz"
                mem.store %a,%z,%x
                mem.store %a,%one,%y
                %joined: buf<string> = mem.concat %a,%a
                %part: buf<string> = mem.slice %joined,%one,%two
                mem.store %joined,%two,%y
                %last: string = mem.load %part,%one
                %n: ti<12> = text.count %last
                ret %n
            }
            """);
        foreach (bool identities in new[] { false, true })
        {
            string assembly = Compile(p, identities).Assembly;
            foreach (int selector in new[] { 3673, 3674, 3693, 3694 })
                Assert.AreEqual(identities == (selector >= 3693),
                    assembly.Contains($"LI r5, {selector}", StringComparison.Ordinal));
            foreach (bool lastUse in new[] { false, true })
            foreach (bool profile in new[] { false, true })
                Match(p, identities, lastUse, profile);
        }
    }
    /// <summary>Verifies identity slice concat guest preserves source on invalid range behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentitySliceConcatGuestPreservesSourceOnInvalidRange()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> void {
            entry:
                %one: ti<12> = const 1
                %a: buf<string> = mem.alloc %one
                %bad: buf<string> = mem.slice %a,%one,%one
                ret
            }
            """);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        var vm = Machine(Compile(p, true), true);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
        var r = vm.Snapshot().Registers;
        Assert.AreEqual(3693L, ToInt64(r[5]));
        Assert.AreEqual(1L, ToInt64(r[2]));
        Assert.AreEqual(1L, ToInt64(r[3]));
        Assert.IsNull(vm.Heap.ArrayIdentitySize(r[0], out int length, out int capacity));
        Assert.AreEqual(1, length);
        Assert.AreEqual(1, capacity);
        Assert.AreEqual(2, vm.Heap.LiveCount);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies identity slice concat source ranges append and rebinding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentitySliceConcatSourceRangesAppendAndRebinding()
    {
        var p = TriadCompiler.CompileWithStringArrayIdentities("""
            func main() -> bool {
                var a: [string] = ["A", "B"];
                var alias: [string] = a;
                let saved: [string] = a;
                var joined: [string] = a + a[1...];
                var part: [string] = joined[0...1];
                alias += joined.slice(1, 2);
                alias[0] = "C";
                joined[1] = "D";
                part[0] = "E";
                alias = alias[..<1] + part[1..<2];
                alias[0] = "F";
                return a[0] == "C" && a[2] == "B" && a[3] == "B" &&
                    saved[0] == "A" && joined[0] == "A" && joined[1] == "D" &&
                    part[0] == "E" && part[1] == "B" && alias[0] == "F" && alias[1] == "B";
            }
            """).Validated;
        foreach (bool identities in new[] { false, true })
        foreach (bool lastUse in new[] { false, true })
            Match(p, identities, lastUse);
    }
}
