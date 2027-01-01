using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains array capacity vm behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ArrayCapacityVmTests
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ExpandedVmMachine Run(ValidatedProgram program, bool identity, TernaryVmTrap? trap = null)
    {
        var artifact = identity ? ExpandedVmComplexArrayCompilerTests.Compile(program, lastUse: true)
            : TernaryVmBackend.Compile(program, expandedV5: true, enableAdaptivePush: true);
        var vm = new ExpandedVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
            enableStringServices: identity, enableStringOwnership: identity, enableStringArrays: identity,
            enableStringArrayIdentities: identity, enableAdaptivePush: true, enableStringArrayBulkMutation: identity);
        if (trap is { } expected)
        {
            Assert.AreEqual(expected.ToString(), Assert.ThrowsExactly<MemoryTrapException>(() =>
                new TirInterpreter().Run(program)).Code);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(100000));
            Assert.AreEqual(expected, vm.Trap);
        }
        else
        {
            var result = new TirInterpreter().Run(program);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000), vm.Trap.ToString());
            Assert.AreEqual((long)result.Number, ToInt64(vm.Snapshot().Registers[0]));
        }
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies runtime length default fill and writable prefix behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RuntimeLengthDefaultFillAndWritablePrefix()
    {
        foreach (bool identity in new[] { false, true })
        {
            Run(TriadCompiler.Compile("let n: ti<12> = 15; var a: ti<12>[n=] = [3]; a[14]=7; return a[0]+a[1]+a[14];").Validated, identity);
            Run(TriadCompiler.Compile("var a: float[0=] = []; let result: ti<12> = 0; return result;").Validated, identity);
            foreach (string size in new[] { "-1", "1" })
                Run(TriadCompiler.Compile($"var a: float[{size}=] = [1.5,2.5]; let result: ti<12> = 0; return result;").Validated,
                    identity, TernaryVmTrap.InvalidAllocationSize);
        }
    }
    /// <summary>Verifies failed mutations leave full float header intact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedMutationsLeaveFullFloatHeaderIntact()
    {
        foreach (string action in new[] { "a.pop;", "a.push(1.5);", "a.reserve(4);", "var b: [float] = a; b.pop;" })
        foreach (bool identity in new[] { false, true })
        {
            var p = TriadCompiler.Compile($"var a: float[3=] = [2.5]; {action} let result: ti<12> = 0; return result;").Validated;
            var vm = Run(p, identity, TernaryVmTrap.IndexOutOfBounds);
            if (!identity)
            {
                var handle = new ExpandedVmHandle(0, 1);
                Assert.AreEqual(3L, ToInt64(vm.Heap.Read(handle, 0)));
                Assert.AreEqual(3L, ToInt64(vm.Heap.Read(handle, 1)));
                Assert.AreEqual(-30L, ToInt64(vm.Heap.Read(handle, 2)));
            }
        }
    }
    /// <summary>Verifies bulk pop and snapshot respect length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkPopAndSnapshotRespectLength()
    {
        foreach (string action in new[] { "a.pop(0);", "a.pop(1);", "a.push([1.0]);" })
            Run(TriadCompiler.Compile($"var a: float[3=] = []; {action} let result: ti<12> = 0; return result;").Validated,
                true, action == "a.pop(0);" ? null : TernaryVmTrap.IndexOutOfBounds);
        foreach (string op in new[] { "mem.snapshot", "mem.copy" })
            Run(TirParser.ParseAndValidate($"func @f() -> ti<12> {{ entry: %n: ti<27> = const 2 " +
                $"%a: buf<ti<12>> = mem.alloc.length %n,%n %b: buf<ti<12>> = {op} %a " +
                "%r: ti<12> = mem.pop %b ret %r }"), true, TernaryVmTrap.IndexOutOfBounds);
    }
    /// <summary>Verifies cyclic swap and select keep policy with chosen value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CyclicSwapAndSelectKeepPolicyWithChosenValue()
    {
        foreach (string choice in new[] { "%a", "%b" })
        {
            var p = TirParser.ParseAndValidate($$"""
                func @f() -> ti<12> {
                entry:
                    %zero: ti<27> = const 0
                    %one: ti<27> = const 1
                    %two: ti<27> = const 2
                    %x: buf<ti<12>> = mem.alloc.length %one,%one
                    %y: buf<ti<12>> = mem.alloc.fixed %one,%one
                    br loop(%x,%y,%zero)
                loop(%a: buf<ti<12>>, %b: buf<ti<12>>, %n: ti<27>):
                    %next: ti<27> = tadd.checked %n,%one
                    %cmp: trit = tcmp3 %next,%two
                    switch3 %cmp, loop(%b,%a,%next), done, done
                done:
                    %picked: buf<ti<12>> = tselect3 %cmp,%a,{{choice}},%b
                    %r: ti<12> = mem.pop %picked
                    ret %r
                }
                """);
            Run(p, true, choice == "%a" ? null : TernaryVmTrap.IndexOutOfBounds);
        }
    }
    /// <summary>Verifies string and complex copies keep length but fresh slices can shrink behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StringAndComplexCopiesKeepLengthButFreshSlicesCanShrink()
    {
        foreach (string type in new[] { "string", "complex", "complexp" })
        foreach (bool copy in new[] { false, true })
        {
            string op = copy ? (type == "string" ? "mem.deepcopy %a" : "mem.copy %a")
                : "mem.slice %a,%zero,%one";
            var p = TirParser.ParseAndValidate($$"""
                func @f() -> ti<27> {
                entry:
                    %zero: ti<27> = const 0
                    %one: ti<27> = const 1
                    %a: buf<{{type}}> = mem.alloc.length %zero,%one
                    %b: buf<{{type}}> = {{op}}
                    %r: {{type}} = mem.pop %b
                    %n: ti<27> = mem.len %b
                    ret %n
                }
                """);
            Run(p, true, copy ? TernaryVmTrap.IndexOutOfBounds : null);
        }
    }
}
