using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayCompilerTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Parse(string result, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {result} {{entry: {body}}}");
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="staticArrays">The static arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="arrays">The arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmArtifact Compile(ValidatedProgram p, long budget = 100_000,
        bool staticArrays = false, bool arrays = true, bool adaptive = false, bool lastUse = false) =>
        TernaryVmBackend.Compile(p, budget, expandedV5: true,
            expandedStaticReclamation: staticArrays, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: arrays, enableAdaptivePush: adaptive, expandedStringLastUse: lastUse);
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="artifact">The artifact the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    /// <param name="arrays">The arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="owned">The owned the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(TernaryVmArtifact artifact, bool profile = false,
        int stackLimit = ExpandedVmLayout.DefaultStackLimit, bool arrays = true, bool owned = true, bool adaptive = false) =>
        new(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            stackLimit: stackLimit, profileGrowth: profile, enableStringServices: true,
            enableStringOwnership: owned, enableStringArrays: arrays, enableAdaptivePush: adaptive);
    /// <summary>Verifies reclaimed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    
    private static void Reclaimed(ExpandedVmMachine vm)
    {
        var end = vm.Snapshot();
        Assert.IsNull(end.Trap);
        Assert.AreEqual(end.Layout.StackBase, end.StackPointer);
        Assert.AreEqual(0, end.StackFrames);
        Assert.AreEqual(0, end.StackPages);
        Assert.AreEqual(0, vm.Heap.LiveCount);
        Assert.AreEqual(0, vm.Heap.LiveWords);
        Assert.AreEqual(0, vm.Heap.MappedPages);
        Assert.AreEqual(0, vm.Heap.ResidentPages);
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="staticArrays">The static arrays the scenario value supplied by this test or contract helper.</param>
    /// <param name="stackLimit">The stack limit the scenario value supplied by this test or contract helper.</param>
    /// <param name="adaptive">The adaptive the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Match(ValidatedProgram p, long expected, bool profile = false,
        bool staticArrays = false, int stackLimit = ExpandedVmLayout.DefaultStackLimit, bool adaptive = false, bool lastUse = false)
    {
        var reference = new TirInterpreter().Run(p);
        long value = reference.Type == TirType.Void ? 0 :
            reference.Type == TirType.Char ? char.ConvertToUtf32(reference.Text!, 0) : (long)reference.Number;
        Assert.AreEqual(expected, value);
        var vm = Machine(Compile(p, staticArrays: staticArrays, adaptive: adaptive, lastUse: lastUse), profile, stackLimit, adaptive: adaptive);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000));
        Assert.AreEqual(expected, ToInt64(vm.Snapshot().Registers[0]));
        Reclaimed(vm);
        return vm;
    }
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Read(ExpandedVmMachine vm, int id, int offset) =>
        ToInt64(vm.Heap.Read(new ExpandedVmHandle(id, 1), offset));
    /// <summary>Verifies identity compiler foundation uses protected services and reclaims roots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityCompilerFoundationUsesProtectedServicesAndReclaimsRoots()
    {
        var p = Parse("ti<12>", """
            %zero: ti<12> = const 0
            %one: ti<12> = const 1
            %a: buf<string> = mem.alloc %one
            %s: string = text.const "ABC"
            mem.store %a,%zero,%s
            %b: buf<string> = mem.copy %a
            %x: string = mem.load %b,%zero
            %n: ti<12> = text.count %x
            ret %n
            """);
        foreach (bool lastUse in new[] { false, true })
        {
            var artifact = TernaryVmBackend.Compile(p, expandedV5: true,
                enableStringServices: true, enableStringOwnership: true,
                enableStringArrays: true, enableStringArrayIdentities: true,
                expandedStringLastUse: lastUse);
            foreach (int selector in new[] { 3680, 3682, 3683, 3688, 3663 })
                StringAssert.Contains(artifact.Assembly, $"LI r5, {selector}");
            var vm = new ExpandedVmMachine(artifact.Image, enableStringServices: true,
                enableStringOwnership: true, enableStringArrays: true,
                enableStringArrayIdentities: true);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Assert.AreEqual(3L, ToInt64(vm.Snapshot().Registers[0]));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies identity compiler requires string array capability behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IdentityCompilerRequiresStringArrayCapability()
    {
        var p = Parse("void", "ret");
        Assert.ThrowsExactly<ArgumentException>(() =>
            TernaryVmBackend.Compile(p, expandedV5: true, enableStringArrayIdentities: true));
    }
    /// <summary>Verifies explicit copies survive self assignment mutation and reclamation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitCopiesSurviveSelfAssignmentMutationAndReclamation()
    {
        var p = TriadCompiler.Compile("""
            func main() -> bool {
                let s: string = "😀";
                var a: [string] = [s, s, ""];
                var b: [string] := a;
                var d: [string] ::= a;
                a ::= a;
                b = b.copy();
                d = d.deepCopy();
                b[0] = "B";
                d[1] = "D";
                return a[0] == s && a[1] == s && b[1] == s && d[0] == s && d[2] == "";
            }
            """).Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(p, arrays: false));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        foreach (bool profile in new[] { false, true })
            foreach (bool lastUse in new[] { false, true })
                Match(p, 1, profile, lastUse: lastUse);
    }
    /// <summary>Verifies explicit copy selectors preserve repeated edges and canonical empty behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitCopySelectorsPreserveRepeatedEdgesAndCanonicalEmpty()
    {
        foreach (bool deep in new[] { false, true })
        {
            var p = Parse("void", """
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %three: ti<12> = const 3
                %a: buf<string> = mem.alloc %three
                %s: string = text.const "世界"
                mem.store %a,%zero,%s
                mem.store %a,%one,%s
                """ + $" %b: buf<string> = mem.{(deep ? "deepcopy" : "copy")} %a ret");
            int selector = deep ? 3675 : 3672;
            var artifact = Compile(p);
            StringAssert.Contains(artifact.Assembly, $"LI r5, {selector}");
            var vm = Machine(artifact);
            // Stop immediately after loading the selector, before SYS 13.
            for (int i = 0; i < 10000 && ToInt64(vm.Snapshot().Registers[5]) != selector; i++)
                vm.Step();
            var before = vm.Snapshot().Registers;
            Assert.AreEqual((long)selector, ToInt64(before[5]));
            var source = ExpandedVmHandle.Unpack(before[0]);
            var child = vm.Heap.Read(source, 4);
            vm.Step();
            Assert.IsNull(vm.Trap);
            var target = ExpandedVmHandle.Unpack(vm.Snapshot().Registers[0]);
            Assert.AreNotEqual(source, target);
            var first = vm.Heap.Read(target, 4);
            Assert.AreNotEqual(FromInt64(0), first);
            if (deep) Assert.AreNotEqual(child, first);
            else Assert.AreEqual(child, first);
            Assert.AreEqual(first, vm.Heap.Read(target, 5));
            Assert.AreEqual(FromInt64(0), vm.Heap.Read(target, 6));
            Assert.AreEqual(child, vm.Heap.Read(source, 4));
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies source initialization assignment and loaded child preserve value semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceInitializationAssignmentAndLoadedChildPreserveValueSemantics()
    {
        foreach (bool profile in new[] { false, true })
        {
            Match(TriadCompiler.Compile("""
                func main() -> char {
                    var original: [string] = ["😀", ""];
                    var copy: [string] = ["x"];
                    copy = original;
                    original[0] = "changed";
                    let saved: string = copy[0];
                    copy[0] = "";
                    return saved[0];
                }
                """).Validated, 0x1F600, profile);
            Match(TriadCompiler.Compile("""
                func main() -> bool {
                    let a: [string] = ["", "世界"];
                    let empty: string = a[0];
                    return empty == "";
                }
                """).Validated, 1, profile);
        }
    }
    /// <summary>Verifies empty parents without string definitions and shape results are owned behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyParentsWithoutStringDefinitionsAndShapeResultsAreOwned()
    {
        foreach (var (length, capacity) in new[] { (0, 0), (0, 7), (2, 7), (3, 3) })
        foreach (string policy in new[] { "fixed", "capacity" })
        {
            var p = Parse("ti<27>", $"%n: ti<27> = const {length} %c: ti<27> = const {capacity} " +
                $"%a: buf<string> = mem.alloc.{policy} %n,%c %b: buf<string> = mem.copy %a " +
                "%l: ti<27> = mem.len %b %wide: ti<40> = mem.capacity %b " +
                "%k: ti<27> = tconvert.checked %wide %result: ti<27> = tadd.checked %l,%k ret %result");
            var artifact = Compile(p);
            StringAssert.Contains(artifact.Assembly, "LI r5, 3663");
            StringAssert.Contains(artifact.Assembly, "LI r5, 3664");
            StringAssert.Contains(artifact.Assembly, "LI r5, 3672");
            Match(p, length + capacity);
        }
        Match(Parse("void", "%zero: ti<12> = const 0 %empty: buf<string> = mem.alloc %zero ret"), 0);
    }
    /// <summary>Verifies shallow copy and load have exact counts before terminal trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ShallowCopyAndLoadHaveExactCountsBeforeTerminalTrap()
    {
        // The terminal trap deliberately prevents normal teardown so the
        // modeled reference counts and the two distinct parents are visible.
        var p = Parse("ti<12>", """
            %zero: ti<12> = const 0
            %one: ti<12> = const 1
            %two: ti<12> = const 2
            %capacity: ti<12> = const 5
            %a: buf<string> = mem.alloc.fixed %two,%capacity
            %s: string = text.const "A😀"
            mem.store %a,%zero,%s
            mem.store %a,%one,%s
            %b: buf<string> = mem.copy %a
            %x: string = mem.load %a,%zero
            %y: string = mem.load %b,%one
            mem.store %b,%one,%y
            %empty: string = text.const ""
            mem.store %a,%zero,%empty
            %sign: trit = const 0
            %chosen: buf<string> = tselect3 %sign,%a,%b,%a
            %z: string = mem.load %chosen,%zero
            %bad: string = mem.load %a,%two
            ret %one
            """);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        var vm = Machine(Compile(p));
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
        Assert.AreEqual(3, vm.Heap.LiveCount);
        Assert.AreEqual(1L, Read(vm, 0, 0)); // original parent
        Assert.AreEqual(2L, Read(vm, 2, 0)); // copied parent + selected root
        Assert.AreEqual(7L, Read(vm, 1, 0)); // literal + 3 edges + 3 loads
        foreach (int parent in new[] { 0, 2 })
        {
            Assert.AreEqual(2L, Read(vm, parent, 1));
            Assert.AreEqual(5L, Read(vm, parent, 2));
            Assert.AreEqual(-82L, Read(vm, parent, 3));
            Assert.AreEqual(0L, Read(vm, parent, 6)); // inactive slot
        }
        long child = ToInt64(new ExpandedVmHandle(1, 1).Pack());
        Assert.AreEqual(0L, Read(vm, 0, 4));
        Assert.AreEqual(child, Read(vm, 0, 5));
        Assert.AreEqual(child, Read(vm, 2, 4));
        Assert.AreEqual(child, Read(vm, 2, 5));
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies parallel parents and selection retain before replacing cyclic homes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ParallelParentsAndSelectionRetainBeforeReplacingCyclicHomes()
    {
        foreach (int iterations in new[] { 0, 1, 2, 15, 16 })
        {
            var p = TirParser.ParseAndValidate($$"""
                func @f() -> trit {
                entry:
                    %zero: ti<12> = const 0
                    %one: ti<12> = const 1
                    %limit: ti<12> = const {{iterations}}
                    %a: buf<string> = mem.alloc %one
                    %b: buf<string> = mem.alloc %one
                    %as: string = text.const "A"
                    %bs: string = text.const "B"
                    mem.store %a,%zero,%as
                    mem.store %b,%zero,%bs
                    %sign: trit = const 0
                    br loop(%a,%b,%a,%zero)
                loop(%x: buf<string>,%y: buf<string>,%held: buf<string>,%i: ti<12>):
                    %cmp: trit = tcmp3 %i,%limit
                    switch3 %cmp, again, done, done
                again:
                    %selected: buf<string> = tselect3 %sign,%x,%y,%x
                    %next: ti<12> = tadd.checked %i,%one
                    br loop(%y,%x,%held,%next)
                done:
                    %left: string = mem.load %x,%zero
                    %right: string = mem.load %held,%zero
                    %result: trit = text.cmp3 %left,%right
                    ret %result
                }
                """);
            Match(p, iterations % 2 == 0 ? 0 : 1);
            Match(p, iterations % 2 == 0 ? 0 : 1, lastUse: true);
        }

        // Duplicate parent staging, selection aliases, and a taken edge with
        // one unused parameter. Mutating a TIR alias must affect its parent.
        var duplicate = TirParser.ParseAndValidate("""
            func @f() -> char {
            entry:
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %sign: trit = const 0
                %a: buf<string> = mem.alloc %one
                %choice: buf<string> = tselect3 %sign,%a,%a,%a
                %s: string = text.const "Q"
                switch3 %sign, left(%a), middle(%choice,%choice), right(%a)
            left(%l: buf<string>):
                %lc: char = text.at %s,%zero
                ret %lc
            middle(%m: buf<string>,%unused: buf<string>):
                mem.store %m,%zero,%s
                %child: string = mem.load %a,%zero
                %result: char = text.at %child,%zero
                ret %result
            right(%r: buf<string>):
                %rc: char = text.at %s,%zero
                ret %rc
            }
            """);
        Match(duplicate, 'Q');
        Match(duplicate, 'Q', lastUse: true);
    }
    /// <summary>Verifies repeated parent and child overwrite is bounded in one heap page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedParentAndChildOverwriteIsBoundedInOneHeapPage()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %limit: ti<12> = const 300
                %left: string = text.const "A"
                %right: string = text.const "B"
                br loop(%zero,%zero)
            loop(%i: ti<12>,%sum: ti<12>):
                %cmp: trit = tcmp3 %i,%limit
                switch3 %cmp, work, done, done
            work:
                %a: buf<string> = mem.alloc %one
                %fresh: string = text.concat %left,%right
                mem.store %a,%zero,%fresh
                %copy: buf<string> = mem.copy %a
                %loaded: string = mem.load %copy,%zero
                %count: ti<12> = text.count %loaded
                %total: ti<12> = tadd.checked %sum,%count
                %next: ti<12> = tadd.checked %i,%one
                br loop(%next,%total)
            done:
                ret %sum
            }
            """);
        var vm = Match(p, 600, profile: true, stackLimit: 3 * Page);
        Assert.AreEqual(Page, vm.Layout.GuardStart - vm.Layout.HeapStart);
        var early = Match(p, 600, profile: true, stackLimit: 3 * Page, lastUse: true);
        Assert.AreEqual(Page, early.Layout.GuardStart - early.Layout.HeapStart);
        // Two literal roots, one short dynamic string and two five-word parents.
        // At mem.copy, conservative homes still hold the previous copy and its child.
        Assert.AreEqual(25, early.GrowthMetrics!.PeakLogicalHeapWords);
        Assert.AreEqual(35, vm.GrowthMetrics!.PeakLogicalHeapWords);
    }
    /// <summary>Verifies last use allows two successive full page parents but cannot free a live source behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LastUseAllowsTwoSuccessiveFullPageParentsButCannotFreeALiveSource()
    {
        var p = Parse("ti<12>", $"""
            %n: ti<12> = const {Page - 4}
            %a: buf<string> = mem.alloc %n
            %first: ti<12> = mem.len %a
            %b: buf<string> = mem.alloc %first
            %second: ti<12> = mem.len %b
            ret %second
            """);
        var baseline = Machine(Compile(p), stackLimit: 3 * Page);
        Assert.AreEqual(Page, baseline.Layout.GuardStart - baseline.Layout.HeapStart);
        Assert.AreEqual(TernaryVmStopReason.Trapped, baseline.Run(10000));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, baseline.Trap);
        Assert.AreEqual(Page, baseline.Heap.LiveWords);
        baseline.Heap.ValidateAllocationInvariants();
        var early = Match(p, Page - 4, profile: true, stackLimit: 3 * Page, lastUse: true);
        Assert.AreEqual(Page, early.Layout.GuardStart - early.Layout.HeapStart);
        Assert.AreEqual(Page, early.GrowthMetrics!.PeakLogicalHeapWords);

        // A copy needs its source through the allocating service, even on its final use.
        foreach (string op in new[] { "mem.copy", "mem.deepcopy" })
        {
            var copy = Parse("ti<12>", $"""
                %n: ti<12> = const {Page - 4}
                %a: buf<string> = mem.alloc %n
                %b: buf<string> = {op} %a
                ret %n
                """);
            var failed = Machine(Compile(copy, lastUse: true), stackLimit: 3 * Page);
            Assert.AreEqual(TernaryVmStopReason.Trapped, failed.Run(10000));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, failed.Trap);
            Assert.AreEqual(1, failed.Heap.LiveCount);
            Assert.AreEqual(Page, failed.Heap.LiveWords);
            Assert.AreEqual(1L, Read(failed, 0, 0));
            failed.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies raw static reclamation remains separate from managed parents behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawStaticReclamationRemainsSeparateFromManagedParents()
    {
        var p = Parse("ti<12>", """
            %n: ti<12> = const 1
            %i: ti<12> = const 0
            %raw: buf<ti<12>> = mem.alloc %n
            %managed: buf<string> = mem.alloc %n
            %s: string = text.const "AB"
            mem.store %managed,%i,%s
            %child: string = mem.load %managed,%i
            %count: ti<12> = text.count %child
            mem.store %raw,%i,%count
            %result: ti<12> = mem.load %raw,%i
            ret %result
            """);
        var proof = ProtectedArrayLifetimeAnalysis.Analyze(p);
        Assert.IsNotNull(proof["%raw"].ReleaseAfterInstruction);
        Assert.IsNull(proof["%managed"].ReleaseAfterInstruction);
        StringAssert.Contains(Compile(p, staticArrays: true).Assembly, "LI r5, 3647");
        Match(p, 2, staticArrays: true);
        Match(p, 2, staticArrays: true, lastUse: true);
    }
    /// <summary>Verifies invalid shapes bounds and count overflow trap without raw access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidShapesBoundsAndCountOverflowTrapWithoutRawAccess()
    {
        foreach (var (n, c) in new[] { (-1, 2), (1, -1), (2, 1) })
        {
            var p = Parse("ti<12>", $"%n: ti<12> = const {n} %c: ti<12> = const {c} " +
                "%a: buf<string> = mem.alloc.fixed %n,%c ret %n");
            Assert.AreEqual("InvalidAllocationSize", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            var vm = Machine(Compile(p));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.InvalidAllocationSize, vm.Trap);
            Assert.AreEqual(0, vm.Heap.LiveCount);
            vm.Heap.ValidateAllocationInvariants();
        }
        foreach (int index in new[] { -1, 1 })
        foreach (string op in new[] { "mem.store %a,%index,%s", "%x: string = mem.load %a,%index" })
        {
            var p = Parse("ti<12>", "%n: ti<12> = const 1 %c: ti<12> = const 3 " +
                $"%index: ti<12> = const {index} %a: buf<string> = mem.alloc.capacity %n,%c " +
                "%s: string = text.const \"A\" " + op + " ret %n");
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            var vm = Machine(Compile(p));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            Assert.AreEqual(1L, Read(vm, 0, 0));
            Assert.AreEqual(1L, Read(vm, 1, 0));
            Assert.AreEqual(0L, Read(vm, 0, 4));
            vm.Heap.ValidateAllocationInvariants();
        }
        foreach (string op in new[] { "mem.len", "mem.capacity" })
        {
            var p = Parse("ti<12>", "%n: ti<12> = const 5 %a: buf<string> = mem.alloc %n " +
                $"%count: ti<2> = {op} %a ret %n");
            Assert.ThrowsExactly<OverflowException>(() => new TirInterpreter().Run(p));
            var vm = Machine(Compile(p));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, vm.Trap);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies failed copy leaves original parent and child obligations intact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedCopyLeavesOriginalParentAndChildObligationsIntact()
    {
        // One heap page, with just one free word. The source parent and
        // its string fill the rest; there is no room for a second parent.
        var p = Parse("ti<12>", $"""
            %one: ti<12> = const 1
            %zero: ti<12> = const 0
            %capacity: ti<12> = const {Page - 10}
            %a: buf<string> = mem.alloc.capacity %one,%capacity
            %s: string = text.const "A"
            mem.store %a,%zero,%s
            %b: buf<string> = mem.copy %a
            ret %one
            """);
        var vm = Machine(Compile(p), stackLimit: 3 * Page);
        Assert.AreEqual(Page, vm.Layout.GuardStart - vm.Layout.HeapStart);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
        Assert.AreEqual(2, vm.Heap.LiveCount);
        Assert.AreEqual(1L, Read(vm, 0, 0));
        Assert.AreEqual(2L, Read(vm, 1, 0));
        Assert.AreEqual((long)(Page - 10), Read(vm, 0, 2));
        Assert.AreEqual(ToInt64(new ExpandedVmHandle(1, 1).Pack()), Read(vm, 0, 4));
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies float return bits survive managed parent and child cleanup behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatReturnBitsSurviveManagedParentAndChildCleanup()
    {
        foreach (string type in new[] { "tf<18,9>", "tf<21,6>" })
        {
            var body = $"%f: {type} = fconst 7,3,evenrank ret %f";
            var p = Parse(type, "%n: ti<12> = const 1 %i: ti<12> = const 0 " +
                "%a: buf<string> = mem.alloc %n %s: string = text.const \"A\" " +
                "mem.store %a,%i,%s %x: string = mem.load %a,%i " + body);
            var plain = Machine(Compile(Parse(type, body), arrays: false), arrays: false);
            var vm = Machine(Compile(p));
            Assert.AreEqual(TernaryVmStopReason.Halted, plain.Run(10000));
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
            Assert.AreEqual(plain.Snapshot().Registers[0], vm.Snapshot().Registers[0]);
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies profile gates and unused capability preserve existing compiler profiles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProfileGatesAndUnusedCapabilityPreserveExistingCompilerProfiles()
    {
        var p = Parse("ti<12>", """
            %s: string = text.const "A"
            %n: ti<12> = const 1
            %a: buf<string> = mem.alloc %n
            ret %n
            """);
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(p, arrays: false));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p,
            expandedV5: true, enableStringServices: true, enableStringArrays: true));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p,
            enableStringServices: true, enableStringOwnership: true, enableStringArrays: true));
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(p, arrays: false, lastUse: true));
        Match(p, 1, lastUse: true);

        var artifact = Compile(p);
        var missingOwnership = Machine(artifact, arrays: false, owned: false);
        Assert.AreEqual(TernaryVmStopReason.Trapped, missingOwnership.Run(10000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, missingOwnership.Trap);
        Assert.AreEqual(missingOwnership.Layout.StackBase, missingOwnership.StackPointer);
        Assert.AreEqual(0, missingOwnership.Heap.LiveCount);

        // Approved Option A: the scalar HREF probe succeeds, the literal
        // allocates, and HSANEW fails closed without creating a raw parent.
        var missingArrayCapability = Machine(artifact, arrays: false);
        Assert.AreEqual(TernaryVmStopReason.Trapped, missingArrayCapability.Run(10000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, missingArrayCapability.Trap);
        Assert.IsLessThan(missingArrayCapability.Layout.StackBase, missingArrayCapability.StackPointer);
        Assert.AreEqual(1, missingArrayCapability.Heap.LiveCount);
        missingArrayCapability.Heap.ValidateAllocationInvariants();
        Match(p, 1);

        foreach (string body in new[] {
            "%a: ti<12> = const 3 ret %a",
            "%s: string = text.const \"A\" %n: ti<12> = text.count %s ret %n",
            "%n: ti<12> = const 1 %a: buf<ti<12>> = mem.alloc %n %r: ti<12> = mem.len %a ret %r"
        })
        {
            var old = Parse("ti<12>", body);
            Assert.AreEqual(Compile(old, arrays: false, lastUse: true).Assembly, Compile(old, lastUse: true).Assembly);
            Assert.AreEqual(Compile(old, arrays: false).Assembly, Compile(old).Assembly);
            Assert.AreEqual(Compile(old, arrays: false).StackWords, Compile(old).StackWords);
        }
    }
    /// <summary>Verifies machine pause resume and tir budget keep transient owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MachinePauseResumeAndTirBudgetKeepTransientOwners()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %one: ti<12> = const 1
                %zero: ti<12> = const 0
                %a: buf<string> = mem.alloc %one
                %s: string = text.const "A"
                mem.store %a,%zero,%s
                br next(%a,%a)
            next(%left: buf<string>,%right: buf<string>):
                %b: buf<string> = mem.copy %left
                %x: string = mem.load %right,%zero
                %n: ti<12> = text.count %x
                ret %n
            }
            """);
        // Five entry instructions, entry branch, three next instructions,
        // return. Ownership bookkeeping must not consume extra TIR steps.
        Assert.AreEqual(1L, (long)new TirInterpreter().Run(p, 10).Number);
        foreach (bool lastUse in new[] { false, true })
        {
            var failed = Machine(Compile(p, budget: 9, lastUse: lastUse));
            Assert.AreEqual(TernaryVmStopReason.Trapped, failed.Run(10000));
            Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, failed.Trap);
            failed.Heap.ValidateAllocationInvariants();

            var vm = Machine(Compile(p, budget: 10, lastUse: lastUse));
            for (int i = 0; i < 10000 && vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped); i++)
                vm.Run(1);
            Assert.AreEqual(TernaryVmState.Halted, vm.State);
            Assert.AreEqual(1L, ToInt64(vm.Snapshot().Registers[0]));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies typed reserve append adaptive pop and slice preserve alias and copy semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedReserveAppendAdaptivePopAndSlicePreserveAliasAndCopySemantics()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<27> {
            entry:
                %z: ti<27> = const 0
                %one: ti<27> = const 1
                %two: ti<27> = const 2
                %three: ti<27> = const 3
                %a: buf<string> = mem.alloc.capacity %z,%one
                %s: string = text.const "😀A"
                %empty: string = text.const ""
                mem.push.inplace %a,%s
                %copy: buf<string> = mem.copy %a
                br join(%a,%a)
            join(%x: buf<string>,%y: buf<string>):
                mem.reserve %x,%three
                mem.push.inplace %y,%empty
                mem.push.adaptive %x,%s
                mem.push.adaptive %y,%s
                %popped: string = mem.pop %x
                %again: buf<string> = mem.concat %y,%copy
                %part: buf<string> = mem.slice %again,%one,%three
                %last: string = mem.pop %part
                mem.store %copy,%z,%empty
                %count: ti<27> = text.count %last
                %pcount: ti<27> = text.count %popped
                %cap: ti<27> = mem.capacity %y
                %len: ti<27> = mem.len %a
                %sliceCap: ti<27> = mem.capacity %part
                %sum1: ti<27> = tadd.checked %count,%pcount
                %sum2: ti<27> = tadd.checked %cap,%len
                %sum3: ti<27> = tadd.checked %sum1,%sum2
                %result: ti<27> = tadd.checked %sum3,%sliceCap
                ret %result
            }
            """);
        var assembly = Compile(p, adaptive: true).Assembly;
        foreach (int selector in new[] { 3668, 3669, 3670, 3671, 3673, 3674 })
            StringAssert.Contains(assembly, $"LI r5, {selector}");
        foreach (int raw in new[] { 3646, 3647, 3648, 3649, 3651, 3653 })
            Assert.IsFalse(assembly.Split('\n').Any(line => line.Trim() == $"LI r5, {raw}"));
        // Counts 2+2, capacity 9, length 3, slice capacity 3.
        foreach (bool profile in new[] { false, true })
            foreach (bool lastUse in new[] { false, true })
                Match(p, 19, profile, adaptive: true, lastUse: lastUse);
    }
    /// <summary>Verifies pop transfers exact owner after self concat and slice behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopTransfersExactOwnerAfterSelfConcatAndSlice()
    {
        var p = Parse("ti<12>", """
            %z: ti<12> = const 0
            %one: ti<12> = const 1
            %two: ti<12> = const 2
            %a: buf<string> = mem.alloc.capacity %z,%two
            %s: string = text.const "A"
            %empty: string = text.const ""
            mem.push.inplace %a,%s
            mem.push.inplace %a,%s
            %p: string = mem.pop %a
            mem.push.inplace %a,%empty
            %both: buf<string> = mem.concat %a,%a
            %part: buf<string> = mem.slice %both,%one,%two
            %q: string = mem.pop %part
            %zero: string = mem.pop %part
            %bad: string = mem.pop %part
            ret %one
            """);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        var vm = Machine(Compile(p));
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
        Assert.AreEqual(4, vm.Heap.LiveCount);
        // Creation order: parent, nonempty literal, concatenation, slice.
        // Literal + one original edge + two concat edges + two transferred
        // pop result homes. No live child edge remains in the slice.
        Assert.AreEqual(6L, Read(vm, 1, 0));
        foreach (int parent in new[] { 0, 2, 3 }) Assert.AreEqual(1L, Read(vm, parent, 0));
        Assert.AreEqual(2L, Read(vm, 0, 1));
        Assert.AreEqual(4L, Read(vm, 2, 1));
        Assert.AreEqual(0L, Read(vm, 3, 1));
        Assert.AreEqual(2L, Read(vm, 3, 2));
        Assert.AreEqual(82L, Read(vm, 3, 3));
        Assert.AreEqual(0L, Read(vm, 3, 4));
        Assert.AreEqual(0L, Read(vm, 3, 5));
        long child = ToInt64(new ExpandedVmHandle(1, 1).Pack());
        Assert.AreEqual(child, Read(vm, 2, 4));
        Assert.AreEqual(0L, Read(vm, 2, 5));
        Assert.AreEqual(child, Read(vm, 2, 6));
        Assert.AreEqual(0L, Read(vm, 2, 7));
        vm.Heap.ValidateAllocationInvariants();
    }
    /// <summary>Verifies fixed spare growth and traps match the reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedSpareGrowthAndTrapsMatchTheReference()
    {
        const string fixedSetup = """
            %z: ti<12> = const 0
            %one: ti<12> = const 1
            %two: ti<12> = const 2
            %neg: ti<12> = const -1
            %a: buf<string> = mem.alloc.fixed %z,%one
            %s: string = text.const "😀"
            """;
        Match(Parse("char", fixedSetup + """
             mem.reserve %a,%one
             mem.push.adaptive %a,%s
             %p: string = mem.pop %a
             mem.push.inplace %a,%p
             %again: string = mem.pop %a
             %c: char = text.at %again,%z
             ret %c
            """), 0x1F600, adaptive: true);
        // Slice of a fixed parent is independently growable, even when empty.
        Match(Parse("ti<12>", fixedSetup + """
             %b: buf<string> = mem.slice %a,%z,%z
             %c: buf<string> = mem.concat %b,%b
             mem.reserve %c,%two
             mem.push.inplace %c,%s
             %n: ti<12> = mem.capacity %c
             ret %n
            """), 2);
        foreach (var (operation, expected) in new[] {
            ("mem.reserve %a,%neg", TernaryVmTrap.InvalidAllocationSize),
            ("mem.reserve %a,%two", TernaryVmTrap.IndexOutOfBounds),
            ("%p: string = mem.pop %a", TernaryVmTrap.IndexOutOfBounds),
            ("mem.push.inplace %a,%s mem.push.inplace %a,%s", TernaryVmTrap.IndexOutOfBounds),
            ("mem.push.inplace %a,%s mem.push.adaptive %a,%s", TernaryVmTrap.IndexOutOfBounds),
            ("%b: buf<string> = mem.slice %a,%neg,%z", TernaryVmTrap.IndexOutOfBounds),
            ("%b: buf<string> = mem.slice %a,%z,%neg", TernaryVmTrap.IndexOutOfBounds),
            ("%b: buf<string> = mem.slice %a,%one,%z", TernaryVmTrap.IndexOutOfBounds),
            ("%b: buf<string> = mem.slice %a,%z,%one", TernaryVmTrap.IndexOutOfBounds)
        })
        {
            var p = Parse("ti<12>", fixedSetup + " " + operation + " ret %one");
            Assert.AreEqual(expected.ToString(), Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            var vm = Machine(Compile(p, adaptive: true), adaptive: true);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(expected, vm.Trap);
            Assert.AreEqual(2, vm.Heap.LiveCount);
            long length = operation.StartsWith("mem.push.inplace", StringComparison.Ordinal) ? 1 : 0;
            Assert.AreEqual(length, Read(vm, 0, 1));
            Assert.AreEqual(1L, Read(vm, 0, 2));
            Assert.AreEqual(-82L, Read(vm, 0, 3));
            Assert.AreEqual(length + 1, Read(vm, 1, 0));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies compiled adaptive growth selects feasible capacity in one heap page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompiledAdaptiveGrowthSelectsFeasibleCapacityInOneHeapPage()
    {
        // The one-page setup matches D4D's logical fallback experiment.
        // For this exact contiguous layout only, the parent and replacement
        // headers plus one ASCII child occupy thirteen words in total.
        foreach (var (initial, expected) in new[] { (175, 525), (180, 360), (240, 360), (290, -1) })
        foreach (bool profile in new[] { false, true })
        {
            var p = Parse("ti<27>", $"""
                %n: ti<27> = const {initial}
                %a: buf<string> = mem.alloc %n
                %s: string = text.const "A"
                mem.push.adaptive %a,%s
                %cap: ti<27> = mem.capacity %a
                ret %cap
                """);
            var vm = Machine(Compile(p, adaptive: true), profile, stackLimit: 3 * Page, adaptive: true);
            Assert.AreEqual(Page, vm.Layout.GuardStart - vm.Layout.HeapStart);
            if (expected < 0)
            {
                Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
                    () => new TirInterpreter().Run(p, maxCells: Page - 13)).Code);
                Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
                Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
                Assert.AreEqual((long)initial, Read(vm, 0, 1));
                Assert.AreEqual((long)initial, Read(vm, 0, 2));
                Assert.AreEqual(1L, Read(vm, 1, 0));
                vm.Heap.ValidateAllocationInvariants();
            }
            else
            {
                Assert.AreEqual((long)expected, (long)new TirInterpreter().Run(p, maxCells: Page - 13).Number);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
                Assert.AreEqual((long)expected, ToInt64(vm.Snapshot().Registers[0]));
                Reclaimed(vm);
            }
        }
    }
    /// <summary>Verifies failed reserve slice and concat do not publish owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedReserveSliceAndConcatDoNotPublishOwners()
    {
        foreach (string operation in new[] { "mem.reserve %a,%larger",
            "%b: buf<string> = mem.slice %a,%z,%one", "%b: buf<string> = mem.concat %a,%a" })
        {
            var p = Parse("ti<12>", $"""
                %z: ti<12> = const 0
                %one: ti<12> = const 1
                %cap: ti<12> = const {Page - 10}
                %larger: ti<12> = const {Page - 9}
                %a: buf<string> = mem.alloc.capacity %one,%cap
                %s: string = text.const "A"
                mem.store %a,%z,%s
                {operation}
                ret %one
                """);
            var vm = Machine(Compile(p), stackLimit: 3 * Page);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(1L, Read(vm, 0, 0));
            Assert.AreEqual((long)(Page - 10), Read(vm, 0, 2));
            Assert.AreEqual(2L, Read(vm, 1, 0));
            Assert.AreEqual(ToInt64(new ExpandedVmHandle(1, 1).Pack()), Read(vm, 0, 4));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies repeated construction and pop overwrite reclaim within one page behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedConstructionAndPopOverwriteReclaimWithinOnePage()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %z: ti<12> = const 0
                %one: ti<12> = const 1
                %limit: ti<12> = const 200
                %left: string = text.const "A"
                %right: string = text.const "B"
                br loop(%z,%z)
            loop(%i: ti<12>,%sum: ti<12>):
                %cmp: trit = tcmp3 %i,%limit
                switch3 %cmp, work, done, done
            work:
                %a: buf<string> = mem.alloc.capacity %z,%one
                %fresh: string = text.concat %left,%right
                mem.push.inplace %a,%fresh
                %both: buf<string> = mem.concat %a,%a
                %part: buf<string> = mem.slice %both,%z,%one
                %popped: string = mem.pop %part
                %n: ti<12> = text.count %popped
                %total: ti<12> = tadd.checked %sum,%n
                %next: ti<12> = tadd.checked %i,%one
                br loop(%next,%total)
            done:
                ret %sum
            }
            """);
        var vm = Match(p, 400, profile: true, stackLimit: 3 * Page);
        Assert.AreEqual(Page, vm.Layout.GuardStart - vm.Layout.HeapStart);
        // Conservative analytical upper bound, not an exact measured peak.
        Assert.IsLessThanOrEqualTo(80, vm.GrowthMetrics!.PeakLogicalHeapWords);
    }
    /// <summary>Verifies adaptive capability gates and source fallback remain separate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveCapabilityGatesAndSourceFallbackRemainSeparate()
    {
        var p = Parse("ti<12>", """
            %z: ti<12> = const 0
            %one: ti<12> = const 1
            %a: buf<string> = mem.alloc %z
            %s: string = text.const "A"
            mem.push.adaptive %a,%s
            ret %one
            """);
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(p));
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(p, arrays: false, adaptive: true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        var vm = Machine(Compile(p, adaptive: true), adaptive: false);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, vm.Trap);
        Assert.AreEqual(0L, Read(vm, 0, 1));
        Assert.AreEqual(1L, Read(vm, 1, 0));
        vm.Heap.ValidateAllocationInvariants();

        // Existing fallback source push emits concat rather than opting
        // into protected in-place growth. It can now lower through HSACAT.
        var source = TriadCompiler.Compile("""
            func main() -> char {
                var a: [string] = ["A"];
                a.push("😀");
                let loaded: string = a[1];
                return loaded[0];
            }
            """);
        var ops = source.Program.Blocks.Values.SelectMany(b => b.Instructions).ToArray();
        Assert.IsTrue(ops.Any(op => op is BufferConcatOp));
        Assert.IsFalse(ops.Any(op => op is PushInPlaceOp or PushAdaptiveOp or ReserveOp));
        Match(source.Validated, 0x1F600);

        var raw = Parse("ti<12>", """
            %n: ti<12> = const 1
            %a: buf<ti<12>> = mem.alloc %n
            %b: buf<ti<12>> = mem.concat %a,%a
            ret %n
            """);
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(raw));
    }
    /// <summary>Verifies pop and construction pause resume preserve tir budget behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopAndConstructionPauseResumePreserveTirBudget()
    {
        var p = Parse("char", """
            %z: ti<12> = const 0
            %one: ti<12> = const 1
            %a: buf<string> = mem.alloc.capacity %z,%one
            %s: string = text.const "😀"
            mem.push.inplace %a,%s
            %b: buf<string> = mem.concat %a,%a
            %part: buf<string> = mem.slice %b,%one,%one
            %child: string = mem.pop %part
            %r: char = text.at %child,%z
            ret %r
            """);
        Assert.AreEqual("😀", new TirInterpreter().Run(p, 10).Text);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, 9));
        var failed = Machine(Compile(p, budget: 9));
        Assert.AreEqual(TernaryVmStopReason.Trapped, failed.Run(10000));
        Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, failed.Trap);
        failed.Heap.ValidateAllocationInvariants();

        var vm = Machine(Compile(p, budget: 10));
        for (int i = 0; i < 10000 && vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped); i++)
            vm.Run(1);
        Assert.AreEqual(TernaryVmState.Halted, vm.State);
        Assert.AreEqual(0x1F600L, ToInt64(vm.Snapshot().Registers[0]));
        Reclaimed(vm);
    }
}
