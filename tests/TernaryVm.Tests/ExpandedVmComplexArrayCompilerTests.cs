using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using Triad.Verification;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex array compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmComplexArrayCompilerTests
{
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static TernaryVmArtifact Compile(ValidatedProgram program, bool lastUse = false, long budget = 100_000) =>
        TernaryVmBackend.Compile(program, budget, expandedV6: true,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableStringArrayIdentities: true, enableAdaptivePush: true,
            enableStringArrayBulkMutation: true, expandedStringLastUse: lastUse);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, bool profile = false) =>
        new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true,
            enableStringArrayIdentities: true, enableAdaptivePush: true,
            enableStringArrayBulkMutation: true, profileGrowth: profile);
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Compare(ValidatedProgram program, bool lastUse = false,
        string name = "", long budget = 100_000, bool profile = false)
    {
        var expected = new TirInterpreter().Run(program, budget);
        var artifact = Compile(program, lastUse, budget);
        var vm = Machine(artifact, profile);
        string context = $"{name}, last-use={lastUse}, profile={profile}";
        Assert.AreEqual(6, artifact.Image.Version);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(2_000_000), $"{context}: {vm.Trap}");
        var snap = vm.Snapshot();
        if (expected.Complex is { } pair)
        {
            Assert.AreEqual(expected.Type == TirType.Complex ? TernaryVmResultFormat.Complex :
                TernaryVmResultFormat.ComplexP, artifact.Image.ResultFormat, context);
            Assert.AreEqual(TernaryVmFloatCodec.EncodeReference(pair.Real).ToString(), snap.Registers[0].ToString(), context);
            Assert.AreEqual(TernaryVmFloatCodec.EncodeReference(pair.Imaginary).ToString(), snap.Registers[1].ToString(), context);
        }
        else if (expected.Float is { } scalar)
            Assert.AreEqual(TernaryVmFloatCodec.EncodeReference(scalar).ToString(), snap.Registers[0].ToString(), context);
        else
            Assert.AreEqual(expected.Type == TirType.Void ? BigInteger.Zero : expected.Number,
                new BigInteger(TernaryVmInteger.ToInt64(snap.Registers[0])), context);
        Assert.AreEqual(0, vm.Heap.LiveCount, context);
        Assert.AreEqual(0, vm.Heap.LiveWords, context);
        Assert.AreEqual(0, snap.HeapFrames, context);
        Assert.AreEqual(0, snap.StackFrames, context);
        Assert.AreEqual(snap.Layout.StackBase, snap.StackPointer, context);
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies both source profiles and all growth policies agree with host and reclaim behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BothSourceProfilesAndAllGrowthPoliciesAgreeWithHostAndReclaim()
    {
        foreach (var (name, compilation) in ComplexArraySourceCases.All())
        foreach (bool lastUse in new[] { false, true })
        {
            Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(compilation.Validated).Number, name);
            Compare(compilation.Validated, lastUse, name, profile: lastUse);
            // Verify the same lowering from readable TIR, not just object IR.
            Compare(TirParser.ParseAndValidate(compilation.TirText), lastUse, name);
        }
    }
    /// <summary>Verifies every typed complex buffer operation and pair return behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="component">The component the scenario value supplied by this test or contract helper.</param>
    
    [DataRow("complex", "tf<18,9>")]
    [DataRow("complexp", "tf<21,6>")]
    [TestMethod]
    public void EveryTypedComplexBufferOperationAndPairReturn(string type, string component)
    {
        var p = TirParser.ParseAndValidate($$"""
            func @f() -> {{type}} {
            entry:
                %zero: ti<27> = const 0
                %one: ti<27> = const 1
                %two: ti<27> = const 2
                %three: ti<27> = const 3
                %a: buf<{{type}}> = mem.alloc.capacity %one, %two
                %initial: {{type}} = mem.load %a, %zero
                %r: {{component}} = fconst 3, 1, evenrank
                %i: {{component}} = fconst -4, 1, evenrank
                %pair: {{type}} = cx.make %r, %i
                mem.store %a, %zero, %pair
                %snapshot: buf<{{type}}> = mem.snapshot %a
                %copy: buf<{{type}}> = mem.copy %a
                mem.push.inplace %a, %initial
                mem.reserve %a, %three
                mem.push.adaptive %a, %pair
                mem.push.adaptive %a, %pair
                %cap: ti<27> = mem.capacity %a
                mem.push.many %a, %a, -1
                %suffix: buf<{{type}}> = mem.pop.many %a, %three
                %last: {{type}} = mem.pop %a
                %slice: buf<{{type}}> = mem.slice %suffix, %zero, %two
                %combined: buf<{{type}}> = mem.concat %copy, %slice
                %length: ti<27> = mem.len %combined
                %saved: {{type}} = mem.load %snapshot, %zero
                %loaded: {{type}} = mem.load %combined, %one
                %result: {{type}} = cx.add %saved, %last, evenrank
                %out: {{type}} = cx.add %result, %loaded, evenrank
                ret %out
            }
            """);
        var expected = new TirInterpreter().Run(p);
        Assert.AreEqual("6 - 8i", expected.DisplayValue());
        foreach (bool lastUse in new[] { false, true })
        {
            var artifact = Compile(p, lastUse);
            foreach (int selector in Enumerable.Range(3680, 15).Where(n => n != 3689))
                StringAssert.Contains(artifact.Assembly, $"LI r5, {selector}\n");
            Compare(p, lastUse, profile: lastUse);
        }
    }
    /// <summary>Verifies mixed width cyclic edges duplicate handles and pair returns behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedWidthCyclicEdgesDuplicateHandlesAndPairReturns()
    {
        // The first edge creates duplicate references to x. The backedge
        // permutes x/y and the pair homes, with same-home duplicate retained
        // separately. Last-use release is exercised on both branch arms.
        const string source = """
            func @f() -> complex {
            entry:
                %one: ti<27> = const 1
                %zero: ti<27> = const 0
                %two: ti<27> = const 2
                %x: buf<complex> = mem.alloc %one
                %y: buf<complex> = mem.alloc %one
                %r: tf<18,9> = fconst 3, 1, evenrank
                %i: tf<18,9> = fconst -4, 1, evenrank
                %v: complex = cx.make %r, %i
                %w: complex = cx.make %i, %r
                %p: tf<21,6> = fconst 7, 1, evenrank
                %q: complexp = cx.make %p, %p
                mem.store %x, %zero, %v
                mem.store %y, %zero, %w
                br loop(%x, %v, %y, %q, %w, %x, %zero)
            loop(%a: buf<complex>, %u: complex, %b: buf<complex>, %other: complexp, %t: complex, %alias: buf<complex>, %n: ti<27>):
                %next: ti<27> = tadd.checked %n, %one
                %cmp: trit = tcmp3 %next, %two
                switch3 %cmp, loop(%b, %t, %a, %other, %u, %b, %next), done(%a, %u, %alias, %t), done(%a, %u, %alias, %t)
            done(%end: buf<complex>, %value: complex, %same: buf<complex>, %last: complex):
                %selected: buf<complex> = tselect3 %cmp, %end, %same, %end
                %load: complex = mem.load %selected, %zero
                %sum: complex = cx.add %value, %load, evenrank
                %result: complex = cx.add %sum, %last, evenrank
                ret %result
            }
            """;
        var p = TirParser.ParseAndValidate(source);
        Assert.AreEqual("-5 + 2i", new TirInterpreter().Run(p).DisplayValue());
        foreach (bool lastUse in new[] { false, true }) Compare(p, lastUse);
    }
    /// <summary>Verifies fixed capacity bounds and budget trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [DataRow("complex")]
    [DataRow("complexp")]
    [TestMethod]
    public void FixedCapacityBoundsAndBudgetTrap(string type)
    {
        const string template = """
            func @f() -> void {
            entry:
                %zero: ti<27> = const 0
                %one: ti<27> = const 1
                %two: ti<27> = const 2
                %a: buf<TYPE> = mem.alloc.fixed %one, %two
                %v: TYPE = mem.load %a, %zero
                BODY
                ret
            }
            """;
        foreach (string body in new[] {
            "mem.push.inplace %a, %v mem.push.inplace %a, %v",
            "mem.push.inplace %a, %v mem.push.adaptive %a, %v",
            "mem.push.inplace %a, %v mem.push.many %a, %a, -1",
            $"%r: buf<{type}> = mem.pop.many %a, %two",
            $"%r: {type} = mem.load %a, %two" })
        {
            var p = TirParser.ParseAndValidate(template.Replace("TYPE", type).Replace("BODY", body));
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p)).Code);
            var vm = Machine(Compile(p));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100_000), body);
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap, body);
            vm.Heap.ValidateAllocationInvariants();
        }
        var exact = TirParser.ParseAndValidate(template.Replace("TYPE", type).Replace("BODY", ""));
        Compare(exact, budget: 6);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(exact, 5));
        var budgetVm = Machine(Compile(exact, budget: 5));
        Assert.AreEqual(TernaryVmStopReason.Trapped, budgetVm.Run(100_000));
        Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, budgetVm.Trap);
    }
    /// <summary>Verifies repeated pair snapshots and aliasing reclaim every root behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedPairSnapshotsAndAliasingReclaimEveryRoot()
    {
        foreach (string type in new[] { "complex", "complexp" })
        {
            var p = TriadCompiler.CompileWithArrayIdentities($$"""
                var a: [{{type}}] = [1 + 2i]
                var alias: [{{type}}] = a
                var sum: {{type}} = 0
                for n in 1...64 {
                    let before: [{{type}}] = a
                    var copy: [{{type}}] ~= a
                    alias[0] = alias[0] + 1i
                    copy.push(3 + 4i)
                    sum = sum + before[0] + copy.pop()
                    var empty: [{{type}}] = []
                    for item in empty { sum = sum + item }
                }
                return sum + alias[0]
                """).Validated;
            // Real: 64*(1+3)+1; imag: sum(2..65)+64*4+66.
            Assert.AreEqual("257 + 2466i", new TirInterpreter().Run(p).DisplayValue());
            foreach (bool lastUse in new[] { false, true }) Compare(p, lastUse);
        }
    }
    /// <summary>Verifies wide count admission does not accept unproven word values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WideCountAdmissionDoesNotAcceptUnprovenWordValues()
    {
        foreach (string body in new[] {
            "%huge: ti<40> = const 3812798742494 %cmp: trit = tcmp3 %length, %huge ret %cmp",
            "%neg: ti<40> = const -3812798742493 %remain: ti<40> = tsub.checked %length, %neg %cmp: trit = tcmp3 %remain, %length ret %cmp",
            "%sum: ti<40> = tadd.checked %length, %length %cmp: trit = tcmp3 %length, %sum ret %cmp",
            "br next(%length) next(%wide: ti<40>): %cmp: trit = tcmp3 %wide, %length ret %cmp" })
        {
            string p = "func @f() -> trit { entry: %n: ti<12> = const 1 " +
                "%a: buf<complex> = mem.alloc %n %length: ti<40> = mem.len %a " + body + " }";
            Assert.ThrowsExactly<NotSupportedException>(() => Compile(TirParser.ParseAndValidate(p)), body);
        }
        var safe = TirParser.ParseAndValidate("""
            func @f() -> trit { entry:
                %n: ti<27> = const 1
                %a: buf<complex> = mem.alloc %n
                %length: ti<40> = mem.len %a
                %capacity: ti<40> = mem.capacity %a
                %cmp: trit = tcmp3 %length, %capacity
                ret %cmp
            }
            """);
        Compare(safe);
    }
    /// <summary>Verifies complex and existing array types can coexist under explicit v6 profile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ComplexAndExistingArrayTypesCanCoexistUnderExplicitV6Profile()
    {
        var p = TriadCompiler.CompileWithArrayIdentities("""
            var a: [complex] = [3 + 4i]
            var b: [complexp] = [5 - 6i]
            var ints: [ti<12>] = [7, 8]
            var text: [string] = ["A", "B"]
            let snap: [string] = text
            text[0] = "C"
            ints.push(9)
            let alias: [complex] = a
            a[0] = 1 + 2i
            return alias[0] == 3 + 4i && b[0].imag == -6 && ints.count == 3 && snap[0] == "A" && text[0] == "C"
            """).Validated;
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
        foreach (bool lastUse in new[] { false, true }) Compare(p, lastUse);
    }
}
