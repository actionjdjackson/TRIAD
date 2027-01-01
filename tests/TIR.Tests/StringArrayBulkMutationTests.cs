using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Architecture;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains string array bulk mutation behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class StringArrayBulkMutationTests
{
    private static readonly TirType Strings = TirType.Buffer(TirType.String);
    private const int Maximum = ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity - 1;
    private const string Setup = "%one: ti<27> = const 1 %two: ti<27> = const 2 " +
        "%a: buf<string> = mem.alloc %two %b: buf<string> = mem.alloc %one ";
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Parse(string body) =>
        TirParser.ParseAndValidate($"func @f() -> ti<27> {{entry: {body}}}");
    /// <summary>Verifies bulk operations have exact types operands and fresh suffix origin behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkOperationsHaveExactTypesOperandsAndFreshSuffixOrigin()
    {
        var p = Parse(Setup + "mem.push.many %a,%b,-1 %tail: buf<string> = mem.pop.many %a,%one ret %one");
        var ops = p.Program.Blocks.Values.Single().Instructions;
        var push = ops.OfType<PushManyOp>().Single();
        var pop = ops.OfType<PopManyOp>().Single();
        Assert.IsNull(push.Dest);
        Assert.AreEqual("mem.push.many %a,%b,-1", push.ToString());
        var roundTrip = Parse(Setup + push + " ret %one");
        Assert.AreEqual(push, roundTrip.Program.Blocks.Values.Single().Instructions.OfType<PushManyOp>().Single());
        CollectionAssert.AreEqual(new[] { "%a", "%b" }, OwnershipAnalysis.Uses(push).ToArray());
        CollectionAssert.AreEqual(new[] { "%a", "%one" }, OwnershipAnalysis.Uses(pop).ToArray());
        var ownership = OwnershipAnalysis.Analyze(p);
        Assert.AreEqual(ReferenceOrigin.FreshAllocation, ownership.Values["%tail"].Origin);
        Assert.AreEqual(Strings, ownership.Values["%tail"].ReferenceType);
        Assert.IsNull(ProtectedArrayLifetimeAnalysis.Analyze(p)["%a"].ReleaseAfterInstruction);
    }
    /// <summary>Verifies rejects mismatched operands and unassigned policies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsMismatchedOperandsAndUnassignedPolicies()
    {
        foreach (string invalid in new[] {
            "mem.push.many %a,%one,1", "mem.push.many %one,%b,1",
            "%integers: buf<ti<27>> = mem.alloc %one mem.push.many %a,%integers,1",
            "%wrong: string = mem.pop.many %a,%one",
            "%wrong: buf<ti<27>> = mem.pop.many %a,%one",
            "%wrong: buf<string> = mem.pop.many %a,%b"
        })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse(Setup + invalid + " ret %one")).Code);
        foreach (int policy in new[] { -2, 4, int.MaxValue })
            Assert.AreEqual("InvalidPolicy", Assert.ThrowsExactly<TirValidationException>(
                () => Parse(Setup + $"mem.push.many %a,%b,{policy} ret %one")).Code);
    }
    /// <summary>Verifies bulk push host budget fallback and fixed factors match candidates behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BulkPushHostBudgetFallbackAndFixedFactorsMatchCandidates()
    {
        var body = "%five: ti<27> = const 5 %two: ti<27> = const 2 " +
            "%a: buf<string> = mem.alloc %five %b: buf<string> = mem.alloc %two ";
        foreach (var (budget, expected) in new[] { (22, 15), (17, 10), (15, 8) })
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(
                Parse(body + "mem.push.many %a,%b,-1 %cap: ti<27> = mem.capacity %a ret %cap"),
                maxCells: budget, maxAllocations: 2).Number);
        foreach (var (policy, expected) in new[] { (1, 8), (2, 10), (3, 15) })
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(
                Parse(body + $"mem.push.many %a,%b,{policy} %cap: ti<27> = mem.capacity %a ret %cap")).Number);
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(() =>
            new TirInterpreter().Run(Parse(body + "mem.push.many %a,%b,-1 ret %five"), maxCells: 14)).Code);
    }
    /// <summary>Verifies self append and pop keep identity and clear inactive host cells behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SelfAppendAndPopKeepIdentityAndClearInactiveHostCells()
    {
        var memory = new MemoryState(100, 4);
        var a = memory.Allocate(Strings, 3);
        var buf = a.Buffer!;
        var x = TirValue.FromText(TirType.String, "😀");
        var z = TirValue.FromText(TirType.String, "");
        buf.Cells[0] = x;
        buf.Cells[2] = x;
        memory.PushMany(a, a, -1, Maximum);
        Assert.AreSame(buf, a.Buffer);
        Assert.AreEqual(6, buf.Length);
        Assert.HasCount(9, buf.Cells);
        CollectionAssert.AreEqual(new[] { x, z, x, x, z, x }, buf.Cells[..6]);
        var suffix = memory.PopMany(a, 3).Buffer!;
        Assert.AreNotSame(buf, suffix);
        Assert.AreEqual(3, buf.Length);
        Assert.HasCount(9, buf.Cells);
        CollectionAssert.AreEqual(new[] { x, z, x, z, z, z, z, z, z }, buf.Cells);
        CollectionAssert.AreEqual(new[] { x, z, x }, suffix.Cells);
        var empty = memory.PopMany(a, 0).Buffer!;
        Assert.AreNotSame(buf, empty);
        Assert.HasCount(0, empty.Cells);
        Assert.AreEqual(3, buf.Length);
    }
    /// <summary>Verifies host failures leave original buffers and allocation budget unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void HostFailuresLeaveOriginalBuffersAndAllocationBudgetUnchanged()
    {
        var memory = new MemoryState(14, 3);
        var a = memory.Allocate(Strings, 5);
        var b = memory.Allocate(Strings, 2);
        var buf = a.Buffer!;
        var before = buf.Cells;
        var x = TirValue.FromText(TirType.String, "A");
        before[4] = x;
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(() =>
            memory.PushMany(a, b, -1, Maximum)).Code);
        Assert.AreSame(before, buf.Cells);
        Assert.AreEqual(5, buf.Length);
        Assert.AreEqual(x, before[4]);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(() =>
            memory.PopMany(a, -1)).Code);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(() =>
            memory.PopMany(a, 6)).Code);
        memory.Allocate(Strings, 7);
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(() =>
            memory.PopMany(a, 1)).Code);
        Assert.AreSame(before, buf.Cells);
        Assert.AreEqual(5, buf.Length);
        Assert.AreEqual(x, before[4]);
    }
    /// <summary>Verifies primitive bulk mutation preserves registered element types behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PrimitiveBulkMutationPreservesRegisteredElementTypes()
    {
        var types = new[] {
            TirType.Ti(1), TirType.Ti(27), TirType.Trit, TirType.Bool, TirType.Char,
            TirType.Tf(18, 9), TirType.Tf(21, 6), TirType.String
        };
        foreach (var type in types)
        {
            var value = type.IsText
                ? TirValue.FromText(type, type == TirType.Char ? "A" : "A")
                : type.IsFloat
                    ? TirValue.FromFloat(type, Triad.Float.TernaryFloat.Finite(type.FloatFormat, 1, type.FloatFormat.Emin))
                    : TirValue.Create(type, type == TirType.Trit ? -1 : type == TirType.Bool ? 1 : 1);
            var memory = new MemoryState(100, 4);
            var destination = memory.Allocate(TirType.Buffer(type), 1);
            var source = memory.Allocate(TirType.Buffer(type), 1);
            destination.Buffer!.Cells[0] = value;
            source.Buffer!.Cells[0] = value;
            memory.PushMany(destination, source, -1, Maximum);
            Assert.AreEqual(type, destination.Buffer.ElementType);
            Assert.AreEqual(value, destination.Buffer.Cells[0]);
            Assert.AreEqual(value, destination.Buffer.Cells[1]);
            var suffix = memory.PopMany(destination, 1).Buffer!;
            Assert.AreEqual(type, suffix.ElementType);
            Assert.AreEqual(value, suffix.Cells[0]);
            Assert.AreEqual(type, destination.Buffer.Cells[1].Type);
            Assert.AreEqual(destination.Buffer.ZeroValue, destination.Buffer.Cells[1]);

            var parsed = Parse($"%one: ti<27> = const 1 %a: buf<{type}> = mem.alloc %one " +
                $"%b: buf<{type}> = mem.alloc %one mem.push.many %a,%b,1 " +
                $"%tail: buf<{type}> = mem.pop.many %a,%one ret %one");
            _ = new TirInterpreter().Run(parsed);
        }
    }
    /// <summary>Verifies native aot supports bulk operations and other targets reject them explicitly behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NativeAotSupportsBulkOperationsAndOtherTargetsRejectThemExplicitly()
    {
        var p = Parse(Setup + "mem.push.many %a,%b,1 %tail: buf<string> = mem.pop.many %a,%one ret %one");
        var native = NativeAotBackend.EmitCSharp(p);
        StringAssert.Contains(native, "memory.PushMany(");
        StringAssert.Contains(native, "memory.PopMany(");
        foreach (Action emit in new Action[] {
            () => MacOSArm64Backend.EmitC(p),
            () => NativeRebel6Backend.Emit(p), () => R2RBackend.Emit(p),
            () => Rebel6Rv32CompatBackend.Emit(p)
        })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(emit).Message, "mem.push.many");
    }
}
