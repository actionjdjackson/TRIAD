using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm reserve integration behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmReserveIntegrationTests
{
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Parse(string body) =>
        TirParser.ParseAndValidate($"func @f() -> ti<27> {{ entry: {body} }}");

    private const string Setup = "%z: ti<27> = const 0 %n: ti<27> = const 1 " +
        "%c: ti<40> = const 730 %v: ti<27> = const -42 " +
        "%a: buf<ti<27>> = mem.alloc %n mem.store %a,%z,%v ";
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Check(ValidatedProgram p, long expected, bool reclaim = false)
    {
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(p).Number);
        var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
            expandedStaticReclamation: reclaim).Image);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
        Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
        return vm;
    }
    /// <summary>Verifies growth preserves aliases and independent copies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GrowthPreservesAliasesAndIndependentCopies()
    {
        var p = Parse(Setup + "%b: buf<ti<27>> = mem.copy %a br join(%a,%a,%b) " +
            "join(%x: buf<ti<27>>,%y: buf<ti<27>>,%copy: buf<ti<27>>): " +
            "mem.reserve %x,%c mem.reserve %y,%n " +
            "%cap: ti<27> = mem.capacity %y %old: ti<27> = mem.capacity %copy " +
            "%len: ti<27> = mem.len %x %payload: ti<27> = mem.load %y,%z " +
            "%s: ti<27> = tadd.checked %cap,%old %t: ti<27> = tadd.checked %s,%len " +
            "%r: ti<27> = tadd.checked %t,%payload ret %r");
        foreach (bool reclaim in new[] { false, true })
            Assert.AreEqual(2, Check(p, 690, reclaim).Heap.LiveCount);
    }
    /// <summary>Verifies last use reserve reclaims only after success behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LastUseReserveReclaimsOnlyAfterSuccess()
    {
        var p = Parse(Setup + "mem.reserve %a,%c ret %v");
        Assert.AreEqual(733, Check(p, -42).Heap.LiveWords);
        Assert.AreEqual(0, Check(p, -42, true).Heap.LiveCount);
    }
    /// <summary>Verifies replacement budget does not count as new allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReplacementBudgetDoesNotCountAsNewAllocation()
    {
        var p = Parse(Setup + "mem.reserve %a,%c %r: ti<27> = mem.capacity %a ret %r");
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p, maxCells: 730, maxAllocations: 1)).Code);
        Assert.AreEqual(new BigInteger(730), new TirInterpreter().Run(p, maxCells: 731, maxAllocations: 1).Number);
    }
    /// <summary>Verifies negative and fixed growth trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NegativeAndFixedGrowthTrap()
    {
        foreach (var (body, code, trap) in new[] {
            (Setup + "mem.reserve %a,%v ret %z", "InvalidAllocationSize", TernaryVmTrap.InvalidAllocationSize),
            ("%n: ti<27> = const 1 %c: ti<27> = const 2 %a: buf<ti<27>> = mem.alloc.fixed %n,%n " +
             "mem.reserve %a,%n mem.reserve %a,%c ret %n", "IndexOutOfBounds", TernaryVmTrap.IndexOutOfBounds) })
        {
            var p = Parse(body);
            Assert.AreEqual(code, Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p)).Code);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(trap, vm.Trap);
            Assert.AreEqual(4, vm.Heap.LiveWords);
        }
    }
    /// <summary>Verifies rejects invalid operands and unsupported targets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsInvalidOperandsAndUnsupportedTargets()
    {
        Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
            () => Parse(Setup + "mem.reserve %z,%c ret %z")).Code);
        var p = Parse(Setup + "mem.reserve %a,%c ret %z");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        StringAssert.Contains(NativeAotBackend.EmitCSharp(p), "memory.Reserve(");
        Assert.ThrowsExactly<NotSupportedException>(() => MacOSArm64Backend.EmitC(p));
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.Emit(p));
        Assert.ThrowsExactly<NotSupportedException>(() => R2RBackend.Emit(p));
    }
}
