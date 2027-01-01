using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm array mutation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmArrayMutationTests
{
    private const string Setup = "%z: ti<27> = const 0 %c: ti<27> = const 2 " +
        "%u: ti<27> = const 7 %v: ti<27> = const -42 " +
        "%a: buf<ti<27>> = mem.alloc.fixed %z,%c ";
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Parse(string body, string type = "ti<27>") =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: {body} }}");
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(ValidatedProgram p, bool reclaim = false) =>
        new(TernaryVmBackend.Compile(p, expandedV5: true, expandedStaticReclamation: reclaim).Image);
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Read(ExpandedVmMachine vm, int offset) =>
        TernaryVmInteger.ToInt64(vm.Heap.Read(new ExpandedVmHandle(0, 1), offset));
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Check(ValidatedProgram p, long expected, bool reclaim = false)
    {
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(p).Number);
        var vm = Machine(p, reclaim);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(10000));
        Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
        return vm;
    }
    /// <summary>Verifies bounds trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine BoundsTrap(ValidatedProgram p)
    {
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code);
        var vm = Machine(p);
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
        return vm;
    }
    /// <summary>Verifies push pop preserve scalar values and capacity across pages behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PushPopPreserveScalarValuesAndCapacityAcrossPages()
    {
        foreach (var (type, value) in new[] { ("ti<1>", -1), ("ti<27>", 42), ("trit", -1), ("bool", 1) })
        foreach (string policy in new[] { "capacity", "fixed" })
        foreach (int n in new[] { 0, 725, 726 })
        {
            var p = Parse($"%n: ti<27> = const {n} %c: ti<27> = const {n + 1} " +
                $"%a: buf<{type}> = mem.alloc.{policy} %n,%c %v: {type} = const {value} " +
                $"mem.push.inplace %a,%v %r: {type} = mem.pop %a ret %r", type);
            var vm = Check(p, value);
            Assert.AreEqual((long)n, Read(vm, 0));
            Assert.AreEqual(n + 1L, Read(vm, 1));
            Assert.AreEqual(n + 4, vm.Heap.LiveWords);
            Assert.AreEqual(n == 726 ? 2 : 1, vm.Heap.ResidentPages);
        }
    }
    /// <summary>Verifies pop is last in first out and push overwrites the vacated slot behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopIsLastInFirstOutAndPushOverwritesTheVacatedSlot()
    {
        var p = Parse(Setup + "mem.push.inplace %a,%u mem.push.inplace %a,%v " +
            "%first: ti<27> = mem.pop %a mem.push.inplace %a,%c " +
            "%second: ti<27> = mem.pop %a %third: ti<27> = mem.pop %a " +
            "%d: ti<27> = tsub.checked %first,%second %r: ti<27> = tsub.checked %d,%third ret %r");
        var vm = Check(p, -51);
        Assert.AreEqual(0L, Read(vm, 0));
        Assert.AreEqual(2L, Read(vm, 1));
        Assert.AreEqual(-27L, Read(vm, 2));
        Assert.AreEqual(0, Check(p, -51, true).Heap.LiveCount);
        var pushLast = Parse(Setup + "mem.push.inplace %a,%u ret %u");
        Assert.AreEqual(0, Check(pushLast, 7, true).Heap.LiveCount);
    }
    /// <summary>Verifies full push and empty pop leave logical state intact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullPushAndEmptyPopLeaveLogicalStateIntact()
    {
        var full = BoundsTrap(Parse(Setup + "mem.push.inplace %a,%u mem.push.inplace %a,%v " +
            "mem.push.inplace %a,%z ret %z"));
        Assert.AreEqual(2L, Read(full, 0));
        Assert.AreEqual(2L, Read(full, 1));
        Assert.AreEqual(-27L, Read(full, 2));
        Assert.AreEqual(7L, Read(full, 3));
        Assert.AreEqual(-42L, Read(full, 4));
        var empty = BoundsTrap(Parse(Setup + "%r: ti<27> = mem.pop %a ret %r"));
        Assert.AreEqual(0L, Read(empty, 0));
        Assert.AreEqual(2L, Read(empty, 1));
        foreach (string policy in new[] { "fixed", "capacity" })
        {
            var zero = BoundsTrap(Parse("%z: ti<27> = const 0 " +
                $"%a: buf<ti<27>> = mem.alloc.{policy} %z,%z mem.push.inplace %a,%z ret %z"));
            Assert.AreEqual(3, zero.Heap.LiveWords);
        }
    }
    /// <summary>Verifies vacated slot rejects loads and stores behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void VacatedSlotRejectsLoadsAndStores()
    {
        foreach (string op in new[] { "%x: ti<27> = mem.load %a,%z", "mem.store %a,%z,%u" })
        {
            var vm = BoundsTrap(Parse(Setup + "mem.push.inplace %a,%v %r: ti<27> = mem.pop %a " + op + " ret %r"));
            Assert.AreEqual(0L, Read(vm, 0));
            Assert.AreEqual(2L, Read(vm, 1));
        }
    }
    /// <summary>Verifies aliases observe mutations while copies keep their own length and payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AliasesObserveMutationsWhileCopiesKeepTheirOwnLengthAndPayload()
    {
        var p = Parse(Setup + "mem.push.inplace %a,%u %b: buf<ti<27>> = mem.copy %a " +
            "br join(%a,%a,%b) join(%x: buf<ti<27>>,%y: buf<ti<27>>,%copy: buf<ti<27>>): " +
            "mem.push.inplace %x,%v %last: ti<27> = mem.pop %y " +
            "mem.store %x,%z,%v %old: ti<27> = mem.pop %copy " +
            "%l: ti<27> = mem.len %x %sum: ti<27> = tadd.checked %last,%old " +
            "%r: ti<27> = tadd.checked %sum,%l ret %r");
        foreach (bool reclaim in new[] { false, true })
        {
            var vm = Check(p, -34, reclaim);
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(1L, Read(vm, 0));
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(vm.Heap.Read(new ExpandedVmHandle(1, 1), 0)));
        }
    }
    /// <summary>Verifies failed first payload write does not publish length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedFirstPayloadWriteDoesNotPublishLength()
    {
        var p = Parse("%n: ti<27> = const 726 %c: ti<27> = const 727 " +
            "%a: buf<ti<27>> = mem.alloc.fixed %n,%c mem.push.inplace %a,%c " +
            "%r: ti<27> = mem.len %a ret %r");
        Check(p, 727);
        var image = TernaryVmBackend.Compile(p, expandedV5: true).Image;
        // Leave one frame for the stack and one for the array header.
        int words = (ExpandedVmMemoryProfile.FrameCount - 2) * ExpandedVmMemoryProfile.PageWords;
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        var vm = new ExpandedVmMachine(new TernaryVmImage(image.Words.Concat(
            Enumerable.Repeat(halt, words - image.Words.Count)), image.EntryPoint, 5));
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
        Assert.AreEqual(726L, Read(vm, 0));
        Assert.AreEqual(727L, Read(vm, 1));
        Assert.AreEqual(0L, Read(vm, 729));
        Assert.AreEqual(1, vm.Heap.ResidentPages);
    }
    /// <summary>Verifies mutation requires exact types and supported targets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MutationRequiresExactTypesAndSupportedTargets()
    {
        foreach (string body in new[] { "mem.push.inplace %z,%v", "%x: trit = const 0 mem.push.inplace %a,%x",
            "%r: ti<12> = mem.pop %a", "%r: ti<27> = mem.pop %v" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse(Setup + body + " ret %z")).Code);
        foreach (var (op, nativeCall) in new[] {
            ("mem.push.inplace %a,%n", "PushInPlace("),
            ("%r: ti<27> = mem.pop %a", ".Pop()")
        })
        {
            var p = Parse("%n: ti<27> = const 1 %a: buf<ti<27>> = mem.alloc %n " + op + " ret %n");
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
            StringAssert.Contains(NativeAotBackend.EmitCSharp(p), nativeCall);
        }
    }
}
