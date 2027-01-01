using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains adaptive push behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class AdaptivePushTests
{
    private const string Setup = "%n: ti<27> = const 5 %a: buf<ti<27>> = mem.alloc %n ";
    private const string Push = "mem.push.adaptive %a,%n ";
    private const string Capacity = "%c: ti<27> = mem.capacity %a ret %c";
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Parse(string body) =>
        TirParser.ParseAndValidate($"func @f() -> ti<27> {{ entry: {body} }}");
    /// <summary>Verifies effect round trips and tracks both operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EffectRoundTripsAndTracksBothOperands()
    {
        var p = Parse(Setup + Push + "ret %n");
        var op = p.Program.Blocks.Values.Single().Instructions.OfType<PushAdaptiveOp>().Single();
        Assert.IsNull(op.Dest);
        Assert.AreEqual(Push.Trim(), op.ToString());
        var again = Parse(Setup + op + " ret %n");
        Assert.AreEqual(op, again.Program.Blocks.Values.Single().Instructions.OfType<PushAdaptiveOp>().Single());
        CollectionAssert.AreEqual(new[] { "%a", "%n" }, OwnershipAnalysis.Uses(op).ToArray());
        Assert.AreEqual<int?>(2, ProtectedArrayLifetimeAnalysis.Analyze(p)["%a"].ReleaseAfterInstruction);
    }
    /// <summary>Verifies requires matching word sized integer operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RequiresMatchingWordSizedIntegerOperands()
    {
        foreach (string type in new[] { "ti<28>", "ti<40>" })
        {
            string body = $"%n: ti<27> = const 0 %v: {type} = const 0 %a: buf<{type}> = mem.alloc %n " +
                "mem.push.adaptive %a,%v ret %n";
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(() => Parse(body)).Code);
        }
        foreach (string effect in new[] { "mem.push.adaptive %n,%n", "mem.push.adaptive %a,%a",
            "%v: ti<12> = const 1 mem.push.adaptive %a,%v" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse(Setup + effect + " ret %n")).Code);
        Assert.AreEqual("UndefinedValue", Assert.ThrowsExactly<TirValidationException>(
            () => Parse(Setup + "mem.push.adaptive %a,%missing ret %n")).Code);
    }
    /// <summary>Verifies adaptive push accepts distinct trit and boolean elements behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptivePushAcceptsDistinctTritAndBooleanElements()
    {
        foreach (string type in new[] { "trit", "bool" })
        {
            string value = "1";
            string body = $"%n: ti<27> = const 0 %v: {type} = const {value} %a: buf<{type}> = mem.alloc %n " +
                "%zero: ti<27> = const 0 mem.push.adaptive %a,%v %r: " + type + " = mem.load %a,%zero ret %r";
            var program = TirParser.ParseAndValidate($"func @f() -> {type} {{entry: {body}}}");
            Assert.AreEqual(1L, (long)new TirInterpreter().Run(program).Number);
            StringAssert.Contains(NativeAotBackend.EmitCSharp(program), "memory.PushAdaptive(");
        }
    }
    /// <summary>Verifies first feasible replacement includes original charge behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FirstFeasibleReplacementIncludesOriginalCharge()
    {
        var p = Parse(Setup + Push + Capacity);
        var interpreter = new TirInterpreter();
        foreach (var (budget, expected) in new[] { (20, 15), (19, 10), (15, 10), (14, 8), (13, 8) })
            Assert.AreEqual(new BigInteger(expected), interpreter.Run(p, maxInstructions: 5,
                maxCells: budget, maxAllocations: 1).Number);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => interpreter.Run(p, maxInstructions: 4));
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => interpreter.Run(p, maxInstructions: 2, maxCells: 12));
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => interpreter.Run(p, maxInstructions: 3, maxCells: 12)).Code);
    }
    /// <summary>Verifies failure leaves storage payload and budget intact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailureLeavesStoragePayloadAndBudgetIntact()
    {
        var memory = new MemoryState(12, 2);
        var type = TirType.Ti(27);
        var a = memory.Allocate(TirType.Buffer(type), 5);
        var buffer = a.Buffer!;
        var before = buffer.Cells;
        before[4] = TirValue.Create(type, -7);
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => TirInterpreter.PushAdaptive(memory, a, TirValue.Create(type, 9))).Code);
        Assert.AreSame(before, buffer.Cells);
        Assert.AreEqual(5, buffer.Length);
        Assert.AreEqual(new BigInteger(-7), buffer.Cells[4].Number);
        memory.Allocate(TirType.Buffer(type), 7);
    }
    /// <summary>Verifies empty growth refunds old storage and keeps one identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyGrowthRefundsOldStorageAndKeepsOneIdentity()
    {
        const string start = "%n: ti<27> = const 0 %v: ti<1> = const -1 %a: buf<ti<1>> = mem.alloc %n ";
        const string append = "mem.push.adaptive %a,%v ";
        var interpreter = new TirInterpreter();
        Assert.AreEqual(BigInteger.One, interpreter.Run(Parse(start + append + Capacity), maxCells: 1).Number);
        // 0 -> 1 -> 3 -> 9. The final replacement needs exactly 3 + 9 cells.
        var p = Parse(start + append + append + append + append + Capacity);
        Assert.AreEqual(new BigInteger(9), interpreter.Run(p, maxCells: 12, maxAllocations: 1).Number);
    }
    /// <summary>Verifies fixed spare and self pop succeed but full traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FixedSpareAndSelfPopSucceedButFullTraps()
    {
        const string start = "%z: ti<27> = const 0 %n: ti<27> = const 1 %a: buf<ti<27>> = mem.alloc.fixed %z,%n ";
        var p = Parse(start + Push + "%v: ti<27> = mem.pop %a mem.push.adaptive %a,%v " +
            "%r: ti<27> = mem.load %a,%z ret %r");
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p, maxCells: 1).Number);
        var full = Parse(start + Push + Push + Capacity);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(full, maxCells: 1)).Code);
    }
    /// <summary>Verifies alias sees append and copy remains independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AliasSeesAppendAndCopyRemainsIndependent()
    {
        var p = Parse(Setup + "%b: buf<ti<27>> = mem.copy %a br join(%a,%a) " +
            "join(%x: buf<ti<27>>,%y: buf<ti<27>>): mem.push.adaptive %x,%n " +
            "%v: ti<27> = mem.load %y,%n %old: ti<27> = mem.capacity %b " +
            "%now: ti<27> = mem.capacity %y %s: ti<27> = tadd.checked %old,%now " +
            "%r: ti<27> = tadd.checked %v,%s ret %r");
        Assert.AreEqual(new BigInteger(25), new TirInterpreter().Run(p).Number);
        Assert.IsNull(ProtectedArrayLifetimeAnalysis.Analyze(p)["%a"].ReleaseAfterInstruction);
    }
    /// <summary>Verifies native aot lowers adaptive effects and other native targets reject them behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NativeAotLowersAdaptiveEffectsAndOtherNativeTargetsRejectThem()
    {
        var p = Parse(Setup + "%t: trit = const 0 switch3 %t, cold, done, done cold: " + Push +
            "br done done: ret %n");
        StringAssert.Contains(NativeAotBackend.EmitCSharp(p), "memory.PushAdaptive(");
        foreach (var emit in new Func<string>[] { () => MacOSArm64Backend.EmitC(p), () => R2RBackend.Emit(p),
            () => Rebel6Rv32CompatBackend.Emit(p), () => NativeRebel6Backend.Emit(p) })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => emit()).Message, "mem.push.adaptive");
    }
}
