using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains string array growth behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class StringArrayGrowthTests
{
    private const string Setup = """
        %z: ti<27> = const 0
        %one: ti<27> = const 1
        %s: string = text.const "A😀"
        %a: buf<string> = mem.alloc.capacity %z,%one
        """;
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Parse(string result, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {result} {{entry: {body}}}");
    /// <summary>Verifies typed effects and transferred pop origin behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedEffectsAndTransferredPopOrigin()
    {
        var p = Parse("string", Setup + """
             mem.reserve %a,%one
             mem.push.inplace %a,%s
             mem.push.adaptive %a,%s
             %p: string = mem.pop %a
             ret %p
            """);
        Assert.AreEqual("A😀", new TirInterpreter().Run(p).Text);
        var report = OwnershipAnalysis.Analyze(p);
        Assert.AreEqual(TirType.String, report.Values["%p"].ReferenceType);
        Assert.AreEqual(ReferenceOrigin.TransferredReference, report.Values["%p"].Origin);
        Assert.IsTrue(report.Values["%p"].IsReference);
        Assert.IsFalse(report.AliasInputs.ContainsKey("%p"));
        var pop = p.Program.Blocks.Values.Single().Instructions.OfType<PopOp>().Single();
        CollectionAssert.AreEqual(new[] { "%a" }, OwnershipAnalysis.Uses(pop).ToArray());
        Assert.IsNull(ProtectedArrayLifetimeAnalysis.Analyze(p)["%a"].ReleaseAfterInstruction);
        var scalar = Parse("ti<27>", """
            %one: ti<27> = const 1
            %a: buf<ti<27>> = mem.alloc %one
            %p: ti<27> = mem.pop %a
            ret %p
            """);
        Assert.AreEqual(ReferenceOrigin.Scalar, OwnershipAnalysis.Analyze(scalar).Values["%p"].Origin);
    }
    /// <summary>Verifies wrong types still reject behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WrongTypesStillReject()
    {
        foreach (string effect in new[] { "mem.reserve %a,%s", "mem.push.inplace %a,%one",
            "mem.push.adaptive %a,%one", "%r: char = mem.pop %a",
            "%r: buf<string> = mem.slice %a,%s,%one",
            "%r: buf<string> = mem.concat %a,%s" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse("ti<27>", Setup + " " + effect + " ret %one")).Code);
    }
    /// <summary>Verifies adaptive cell budget selects first feasible candidate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdaptiveCellBudgetSelectsFirstFeasibleCandidate()
    {
        var p = Parse("ti<27>", """
            %n: ti<27> = const 5
            %a: buf<string> = mem.alloc %n
            %s: string = text.const "😀"
            mem.push.adaptive %a,%s
            %capacity: ti<27> = mem.capacity %a
            ret %capacity
            """);
        foreach (var (budget, expected) in new[] { (20, 15), (15, 10), (13, 8) })
            Assert.AreEqual((long)expected, (long)new TirInterpreter().Run(p, maxCells: budget, maxAllocations: 1).Number);
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p, maxCells: 12)).Code);
    }
    /// <summary>Verifies failed growth preserves host storage and payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedGrowthPreservesHostStorageAndPayload()
    {
        var memory = new MemoryState(12, 2);
        var a = memory.Allocate(TirType.Buffer(TirType.String), 5);
        var buffer = a.Buffer!;
        var before = buffer.Cells;
        before[4] = TirValue.FromText(TirType.String, "😀");
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => TirInterpreter.PushAdaptive(memory, a, TirValue.FromText(TirType.String, "new"))).Code);
        Assert.AreSame(before, buffer.Cells);
        Assert.AreEqual(5, buffer.Length);
        Assert.AreEqual("😀", before[4].Text);
        memory.Allocate(TirType.Buffer(TirType.String), 7);
    }
    /// <summary>Verifies pop clears inactive host string cell without changing capacity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopClearsInactiveHostStringCellWithoutChangingCapacity()
    {
        var buffer = new RuntimeBuffer(TirType.String, 0, 2, true);
        buffer.PushInPlace(TirValue.FromText(TirType.String, "😀"));
        Assert.AreEqual("😀", buffer.Pop().Text);
        Assert.AreEqual(0, buffer.Length);
        Assert.HasCount(2, buffer.Cells);
        Assert.AreEqual(string.Empty, buffer.Cells[0].Text);
        Assert.IsTrue(buffer.FixedCapacity);
        buffer.PushInPlace(TirValue.FromText(TirType.String, ""));
        Assert.AreEqual(string.Empty, buffer.Pop().Text);
    }
    /// <summary>Verifies native aot lowers newly admitted mutations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NativeAotLowersNewlyAdmittedMutations()
    {
        foreach (string effect in new[] { "mem.reserve %a,%one", "mem.push.inplace %a,%s",
            "mem.push.adaptive %a,%s", "mem.push.inplace %a,%s %p: string = mem.pop %a" })
        {
            var p = Parse("ti<27>", Setup + " " + effect + " ret %one");
            _ = NativeAotBackend.EmitCSharp(p);
            foreach (var emit in new Func<string>[] { () => MacOSArm64Backend.EmitC(p), () => R2RBackend.Emit(p),
                () => Rebel6Rv32CompatBackend.Emit(p), () => NativeRebel6Backend.Emit(p) })
                Assert.ThrowsExactly<NotSupportedException>(() => emit());
        }
    }
}
